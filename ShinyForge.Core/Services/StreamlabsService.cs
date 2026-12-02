using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Sets up Streamlabs Desktop for ShinyForge while it is open: one scene per console (Game Boy, Game Boy Color, Game Boy
/// Advance, Nintendo DS, 3DS, Switch 1, Switch 2) with the game capture fitted exactly into the console frame's screen hole(s)
/// and the frame picture on top. Talks to Streamlabs' own API (JSON-RPC over the "slobs" named pipe, Windows only).
/// Existing scenes with a console's name are updated instead of duplicated; existing capture sources are reused.
/// </summary>
public sealed class StreamlabsService : IDisposable
{
    public const string PipeName = "slobs";
    private const int CanvasFallbackW = 1920, CanvasFallbackH = 1080;

    private readonly NamedPipeClientStream _pipe;
    private readonly StreamReader _reader;
    private int _id;

    private StreamlabsService(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        _reader = new StreamReader(pipe, new UTF8Encoding(false));
    }

    /// <summary>Is Streamlabs Desktop open (its API pipe exists)?</summary>
    public static bool IsOpen => OsInfo.IsWindows && File.Exists(@"\\.\pipe\" + PipeName);

    public static StreamlabsService Connect()
    {
        if (!IsOpen) throw new InvalidOperationException("Streamlabs Desktop isn't open.");
        var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
        pipe.Connect(5000);
        return new StreamlabsService(pipe);
    }

    public void Dispose() { _reader.Dispose(); _pipe.Dispose(); }

    /// <summary>One API call: <c>resource.method(args)</c>.</summary>
    public JsonNode? Call(string resource, string method, params object?[] args)
    {
        int id = ++_id;
        var req = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method,
            ["params"] = new JsonObject { ["resource"] = resource, ["args"] = JsonSerializer.SerializeToNode(args) },
        };
        var bytes = Encoding.UTF8.GetBytes(req.ToJsonString() + "\n");
        _pipe.Write(bytes, 0, bytes.Length);
        _pipe.Flush();
        while (true)
        {
            var line = _reader.ReadLine() ?? throw new IOException("Streamlabs closed the connection.");
            if (line.Length == 0) continue;
            var msg = JsonNode.Parse(line);
            if (msg?["id"]?.GetValueKind() != JsonValueKind.Number || (int)msg["id"]! != id) continue; // events
            if (msg["error"] is { } err) throw new InvalidOperationException($"Streamlabs {resource}.{method}: {err["message"] ?? err}");
            return msg["result"];
        }
    }

    // ------------------------------------------------------------------ console scenes
    private sealed record Screen(string Kind, (int L, int T, int R, int B) Border);   // Kind: top | bottom | switch1 | switch2
    private sealed record ConsoleScene(string Name, string[] Aliases, string FrameKey, Screen[] Screens);

    private static readonly ConsoleScene[] Scenes =
    {
        new("Game Boy", Array.Empty<string>(), "gb", new[] { new Screen("top", RecordingService.TopScreenBorder(Platform.GB)) }),
        new("Game Boy Color", Array.Empty<string>(), "gbc", new[] { new Screen("top", RecordingService.TopScreenBorder(Platform.GBC)) }),
        new("Game Boy Advance", Array.Empty<string>(), "gba", new[] { new Screen("top", RecordingService.TopScreenBorder(Platform.GBA)) }),
        new("Nintendo DS", new[] { "DS" }, "nds", new[] { new Screen("top", RecordingService.TopScreenBorder(Platform.NDS)), new Screen("bottom", default) }),
        new("3DS", new[] { "Nintendo 3DS" }, "3ds", new[] { new Screen("top", default), new Screen("bottom", default) }),
        new("Switch 1", new[] { "Switch", "Nintendo Switch", "Switch One" }, "switch1", new[] { new Screen("switch1", default) }),
        new("Switch 2", new[] { "Nintendo Switch 2" }, "switch2", new[] { new Screen("switch2", default) }),
    };

    /// <summary>
    /// Shows the console scene for a frame key ("switch1", "gba", ...) in Streamlabs. Returns the scene's name, or null when
    /// that scene doesn't exist yet ("Streamlabs scenes" button makes it).
    /// </summary>
    public string? ShowConsoleScene(string frameKey)
    {
        if (Scenes.FirstOrDefault(c => c.FrameKey == frameKey) is not { } c) return null;
        var names = new[] { c.Name }.Concat(c.Aliases).ToArray();
        var scene = Call("ScenesService", "getScenes")!.AsArray().Select(n => n!)
            .FirstOrDefault(s => names.Any(n => string.Equals(((string?)s["name"])?.Trim(), n, StringComparison.OrdinalIgnoreCase)));
        if (scene == null) return null;
        Call("ScenesService", "makeSceneActive", (string)scene["id"]!);
        return (string?)scene["name"];
    }

    /// <summary>
    /// Creates / updates the console scenes. <paramref name="switch1Device"/> / <paramref name="switch2Device"/>: the capture
    /// device (DirectShow name) for each Switch, or null to skip that scene when it doesn't exist yet. Returns a report.
    /// </summary>
    public List<string> SetUpConsoleScenes(string? switch1Device, string? switch2Device)
    {
        var report = new List<string>();
        // canvases: horizontal (the normal one) and vertical (Streamlabs Dual Output keeps a copy of every item for it)
        var canvases = new List<(string Display, int W, int H)>();
        JsonNode? both = null;
        try { both = Call("VideoSettingsService", "baseResolutions"); } catch { /* older Streamlabs */ }
        foreach (var d in new[] { "horizontal", "vertical" })
            if (both?[d] is { } r) canvases.Add((d, (int?)r["baseWidth"] ?? CanvasFallbackW, (int?)r["baseHeight"] ?? CanvasFallbackH));
        if (canvases.Count == 0)
        {
            var res = Call("VideoSettingsService", "baseResolution");
            canvases.Add(("horizontal", (int?)res?["baseWidth"] ?? CanvasFallbackW, (int?)res?["baseHeight"] ?? CanvasFallbackH));
        }
        var sources = Call("SourcesService", "getSources")!.AsArray().Select(n => n!).ToList();
        var scenes = Call("ScenesService", "getScenes")!.AsArray().Select(n => n!).ToList();

        // ---- capture sources (found or made once, shared by all scenes)
        var top = WindowSource(sources, "3DS Capture - Top", "3DS Top", report);
        var bottom = WindowSource(sources, "3DS Capture - Bottom", "3DS Bottom", report);

        foreach (var c in Scenes)
        {
            var frame = ConsoleFrames.Get(c.FrameKey)!;
            if (!ConsoleFrames.Exists(frame)) { report.Add($"{c.Name}: skipped - {ConsoleFrames.PathOf(frame)} is missing"); continue; }
            var scene = scenes.FirstOrDefault(s => new[] { c.Name }.Concat(c.Aliases).Any(n => string.Equals(((string?)s["name"])?.Trim(), n, StringComparison.OrdinalIgnoreCase)));

            // what goes into each hole
            var holes = new List<(JsonNode Source, int W, int H, (int L, int T, int R, int B) Crop, FrameScreen Hole)>();
            bool missing = false;
            for (int k = 0; k < c.Screens.Length; k++)
            {
                var sc = c.Screens[k];
                JsonNode? src;
                switch (sc.Kind)
                {
                    case "top": src = top; break;
                    case "bottom": src = bottom; break;
                    default:
                        var device = sc.Kind == "switch1" ? switch1Device : switch2Device;
                        // a scene that already shows a capture card keeps it; otherwise the chosen device
                        src = SceneDeviceSource(scene, sources) ?? DeviceSource(sources, device, sc.Kind == "switch1" ? "Switch 1 Capture" : "Switch 2 Capture", report);
                        break;
                }
                if (src == null) { missing = true; break; }
                var (w, h) = SourceSize(src, sc.Kind);
                // the border is measured on a 400x240 screen: scale it to the window's real size
                var crop = (sc.Border.L * w / 400, sc.Border.T * h / 240, sc.Border.R * w / 400, sc.Border.B * h / 240);
                holes.Add((src, w, h, crop, frame.Screens[k]));
            }
            if (missing) { report.Add($"{c.Name}: skipped - choose its capture device first"); continue; }

            if (scene == null)
            {
                scene = Call("ScenesService", "createScene", c.Name)!;
                scenes.Add(scene);
                report.Add($"{c.Name}: scene created");
            }
            else report.Add($"{(string?)scene["name"]}: scene updated");
            var sceneId = (string)scene["id"]!;
            var sceneRes = $"Scene[\"{sceneId}\"]";

            // the frame picture: an image source showing this PNG (any name), or a new "<scene> Frame"
            var framePath = ConsoleFrames.PathOf(frame);
            var frameSrc = FrameSource(sources, framePath) ?? sources.FirstOrDefault(x => (string?)x["name"] == c.Name + " Frame" && (string?)x["type"] == "image_source");
            if (frameSrc == null)
            {
                frameSrc = Call("SourcesService", "createSource", c.Name + " Frame", "image_source", new { file = framePath }, new { })!;
                sources.Add(frameSrc);
            }
            else Call($"Source[\"{(string)frameSrc["sourceId"]!}\"]", "updateSettings", new { file = framePath });
            var frameId = (string)frameSrc["sourceId"]!;

            // make sure every source is in the scene (Streamlabs adds the vertical-canvas copy itself)
            foreach (var id in holes.Select(hl => (string)hl.Source["sourceId"]!).Append(frameId).Distinct())
                if (!Items(sceneRes).Any(i => (string?)i["sourceId"] == id && Display(i) == "horizontal"))
                    Call(sceneRes, "addSource", id);

            // lay out each canvas: the normal (horizontal) one and, with Dual Output, the vertical one
            foreach (var (display, cw, ch) in canvases)
            {
                var items = Items(sceneRes).Where(i => Display(i) == display).ToList();
                if (items.Count == 0) continue;
                // fit the console into the canvas, centred
                double s = Math.Min((double)cw / frame.Width, (double)ch / frame.Height);
                double fx = (cw - frame.Width * s) / 2, fy = (ch - frame.Height * s) / 2;
                var screenItems = new List<string>();
                foreach (var (src, w, h, crop, hole) in holes)
                {
                    int vw = w - crop.Item1 - crop.Item3, vh = h - crop.Item2 - crop.Item4;
                    // 1 canvas pixel bigger on every side so no gap shows; the frame's edge covers the extra
                    double x = fx + hole.X * s - 1, y = fy + hole.Y * s - 1, ww = hole.Width * s + 2, hh = hole.Height * s + 2;
                    var transform = new
                    {
                        position = new { x, y },
                        scale = new { x = ww / vw, y = hh / vh },
                        crop = new { left = crop.Item1, top = crop.Item2, right = crop.Item3, bottom = crop.Item4 },
                        rotation = 0,
                    };
                    foreach (var it in items.Where(i => (string?)i["sourceId"] == (string)src["sourceId"]!))
                    {
                        Call(ItemRes(sceneId, it), "setTransform", transform);
                        Call(ItemRes(sceneId, it), "setVisibility", true);
                        screenItems.Add((string)it["sceneItemId"]!);
                    }
                }
                var frameItems = items.Where(i => (string?)i["sourceId"] == frameId).ToList();
                foreach (var fi in frameItems)
                    Call(ItemRes(sceneId, fi), "setTransform", new { position = new { x = fx, y = fy }, scale = new { x = s, y = s }, crop = new { left = 0, top = 0, right = 0, bottom = 0 }, rotation = 0 });
                if (frameItems.Count == 0 || screenItems.Count == 0) continue;
                // the frame directly above the highest screen (a webcam etc. above it stays above); nodes are top layer first
                var ids = items.Select(i => (string)i["sceneItemId"]!).ToHashSet();
                var order = Call(sceneRes, "getNodes")!.AsArray().Select(n => (string)n!["id"]!).Where(ids.Contains).ToList();
                var highest = order.First(screenItems.Contains);
                var mainFrame = (string)frameItems[0]["sceneItemId"]!;
                if (order.IndexOf(mainFrame) != order.IndexOf(highest) - 1)
                    Call(ItemRes(sceneId, frameItems[0]), "placeBefore", highest);
            }
        }
        return report;
    }

    // ------------------------------------------------------------------ achievement pop-ups
    public const string AchievementSourceName = "ShinyForge Achievements";
    public const int AchievementW = 560, AchievementH = 150;

    /// <summary>
    /// Puts ShinyForge's achievement pop-ups on stream: one Browser source (the overlay page of ShinyForge's web server) in
    /// every scene, in the bottom-right corner of each canvas, above everything else. Existing ones are kept (and moved back
    /// to the corner only when they were never placed). Returns a report.
    /// </summary>
    public List<string> AddAchievementOverlay(string url)
    {
        var report = new List<string>();
        var canvases = new List<(string Display, int W, int H)>();
        JsonNode? both = null;
        try { both = Call("VideoSettingsService", "baseResolutions"); } catch { /* older Streamlabs */ }
        foreach (var d in new[] { "horizontal", "vertical" })
            if (both?[d] is { } r) canvases.Add((d, (int?)r["baseWidth"] ?? CanvasFallbackW, (int?)r["baseHeight"] ?? CanvasFallbackH));
        if (canvases.Count == 0)
        {
            var res = Call("VideoSettingsService", "baseResolution");
            canvases.Add(("horizontal", (int?)res?["baseWidth"] ?? CanvasFallbackW, (int?)res?["baseHeight"] ?? CanvasFallbackH));
        }
        var settings = new
        {
            url, width = AchievementW, height = AchievementH, fps = 30, shutdown = false, restart_when_active = false,
            css = "body { background-color: rgba(0, 0, 0, 0); margin: 0px auto; overflow: hidden; }",
        };
        var sources = Call("SourcesService", "getSources")!.AsArray().Select(n => n!).ToList();
        var src = sources.FirstOrDefault(x => (string?)x["name"] == AchievementSourceName && (string?)x["type"] == "browser_source");
        if (src == null)
        {
            src = Call("SourcesService", "createSource", AchievementSourceName, "browser_source", settings, new { })!;
            report.Add($"\"{AchievementSourceName}\" browser source created ({url})");
        }
        else
        {
            Call($"Source[\"{(string)src["sourceId"]!}\"]", "updateSettings", settings);
            report.Add($"\"{AchievementSourceName}\" browser source updated ({url})");
        }
        var srcId = (string)src["sourceId"]!;
        foreach (var scene in Call("ScenesService", "getScenes")!.AsArray().Select(n => n!))
        {
            var sceneId = (string)scene["id"]!;
            var sceneRes = $"Scene[\"{sceneId}\"]";
            var had = Items(sceneRes).Any(i => (string?)i["sourceId"] == srcId);
            if (!had) Call(sceneRes, "addSource", srcId);
            foreach (var (display, cw, ch) in canvases)
                foreach (var it in Items(sceneRes).Where(i => (string?)i["sourceId"] == srcId && Display(i) == display))
                {
                    if (!had)
                    {
                        // the vertical canvas is narrow: the pop-up shrinks to fit its width
                        var scale = Math.Min(1.0, (cw - 32.0) / AchievementW);
                        Call(ItemRes(sceneId, it), "setTransform", new
                        {
                            position = new { x = cw - AchievementW * scale - 16, y = ch - AchievementH * scale - 16 },
                            scale = new { x = scale, y = scale }, crop = new { left = 0, top = 0, right = 0, bottom = 0 }, rotation = 0,
                        });
                    }
                    Call(ItemRes(sceneId, it), "setVisibility", true);
                    // on top of the scene (nodes are top layer first)
                    var first = Call(sceneRes, "getNodes")!.AsArray().Select(n => (string)n!["id"]!).FirstOrDefault();
                    if (first != null && first != (string)it["sceneItemId"]!) Call(ItemRes(sceneId, it), "placeBefore", first);
                }
            report.Add($"{(string?)scene["name"]}: {(had ? "already had the pop-ups" : "pop-ups added (bottom-right)")}");
        }
        return report;
    }

    /// <summary>
    /// The picture size of a capture source: what Streamlabs captures right now, else the 3DS Capture window's size,
    /// else the console's normal size (3DS top 400x240, bottom 320x240, capture card 1920x1080).
    /// </summary>
    private static (int W, int H) SourceSize(JsonNode src, string kind)
    {
        if ((int?)src["width"] is int sw and > 0 && (int?)src["height"] is int sh and > 0) return (sw, sh);
        return kind switch
        {
            "top" => RecordingService.FindWindow("3DS Capture - Top") is { Width: > 0 } t ? (t.Width, t.Height) : (400, 240),
            "bottom" => RecordingService.FindWindow("3DS Capture - Bottom") is { Width: > 0 } b ? (b.Width, b.Height) : (320, 240),
            _ => (1920, 1080),
        };
    }

    /// <summary>The Switch capture devices ShinyForge picks by itself: Elgato / Game Capture for Switch 1, "USB Video" (MS2109) for Switch 2.</summary>
    public static (string? Switch1, string? Switch2) GuessDevices(IEnumerable<string> videoDevices)
    {
        var list = videoDevices.ToList();
        return (list.FirstOrDefault(d => d.Contains("Game Capture", StringComparison.OrdinalIgnoreCase) || d.Contains("Elgato", StringComparison.OrdinalIgnoreCase)),
                list.FirstOrDefault(d => d.Contains("USB Video", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Creates / updates the console scenes, then checks every game window fits its console frame; a scene that doesn't
    /// fit is laid out once more and checked again. Returns the report (setup lines, then one fit line per scene).
    /// </summary>
    public List<string> SetUpAndVerify(string? switch1Device, string? switch2Device)
    {
        var report = SetUpConsoleScenes(switch1Device, switch2Device);
        var check = VerifyConsoleScenes();
        if (check.Any(r => r.Fits == false))
        {
            report.Add("Some windows didn't fit - laying them out again...");
            SetUpConsoleScenes(switch1Device, switch2Device);
            check = VerifyConsoleScenes();
        }
        report.AddRange(check.Select(r => r.Message));
        return report;
    }

    /// <summary>One console scene's fit check. Fits: true = every screen fills its hole, false = something is off, null = not checked.</summary>
    public sealed record FitResult(string Scene, bool? Fits, string Message);

    /// <summary>
    /// Checks each console scene in Streamlabs: the frame is centred on the canvas at the right size, and every game window
    /// (crop and scale included) covers exactly its screen hole in the frame, visible and below the frame.
    /// </summary>
    public List<FitResult> VerifyConsoleScenes()
    {
        var results = new List<FitResult>();
        int cw = CanvasFallbackW, ch = CanvasFallbackH;
        try
        {
            if (Call("VideoSettingsService", "baseResolutions")?["horizontal"] is { } r) (cw, ch) = ((int?)r["baseWidth"] ?? cw, (int?)r["baseHeight"] ?? ch);
        }
        catch
        {
            var res = Call("VideoSettingsService", "baseResolution");
            (cw, ch) = ((int?)res?["baseWidth"] ?? cw, (int?)res?["baseHeight"] ?? ch);
        }
        var sources = Call("SourcesService", "getSources")!.AsArray().Select(n => n!).ToList();
        var scenes = Call("ScenesService", "getScenes")!.AsArray().Select(n => n!).ToList();
        var top = FindWindowSource(sources, "3DS Capture - Top");
        var bottom = FindWindowSource(sources, "3DS Capture - Bottom");

        foreach (var c in Scenes)
        {
            var frame = ConsoleFrames.Get(c.FrameKey)!;
            var scene = scenes.FirstOrDefault(s => new[] { c.Name }.Concat(c.Aliases).Any(n => string.Equals(((string?)s["name"])?.Trim(), n, StringComparison.OrdinalIgnoreCase)));
            if (scene == null) { results.Add(new(c.Name, null, $"{c.Name}: no scene in Streamlabs - not checked")); continue; }
            var name = (string?)scene["name"] ?? c.Name;
            var sceneRes = $"Scene[\"{(string)scene["id"]!}\"]";
            var items = Items(sceneRes).Where(i => Display(i) == "horizontal").ToList();
            var problems = new List<string>();

            double s = Math.Min((double)cw / frame.Width, (double)ch / frame.Height);
            double fx = (cw - frame.Width * s) / 2, fy = (ch - frame.Height * s) / 2;
            var frameSrc = FrameSource(sources, ConsoleFrames.PathOf(frame));
            var frameItem = frameSrc == null ? null : items.FirstOrDefault(i => (string?)i["sourceId"] == (string)frameSrc["sourceId"]!);
            if (frameItem == null) problems.Add("the frame picture isn't in the scene");
            else
            {
                var t = frameItem["transform"]!;
                if (Math.Abs((double)t["position"]!["x"]! - fx) > 2 || Math.Abs((double)t["position"]!["y"]! - fy) > 2
                    || Math.Abs((double)t["scale"]!["x"]! - s) > 0.002 || Math.Abs((double)t["scale"]!["y"]! - s) > 0.002)
                    problems.Add("the frame isn't centred at the right size");
                if (frameItem["visible"]?.GetValue<bool>() == false) problems.Add("the frame is hidden");
            }

            var order = Call(sceneRes, "getNodes")!.AsArray().Select(n => (string)n!["id"]!).ToList();
            for (int k = 0; k < c.Screens.Length; k++)
            {
                var kind = c.Screens[k].Kind;
                var label = kind switch { "top" => c.Screens.Length > 1 ? "top screen" : "screen", "bottom" => "bottom screen", _ => "capture card" };
                var src = kind switch { "top" => top, "bottom" => bottom, _ => SceneDeviceSource(scene, sources) };
                var item = src == null ? null : items.FirstOrDefault(i => (string?)i["sourceId"] == (string)src["sourceId"]!);
                if (item == null) { problems.Add($"the {label} isn't in the scene"); continue; }
                var (w, h) = SourceSize(src!, kind);
                var t = item["transform"]!;
                double x = (double)t["position"]!["x"]!, y = (double)t["position"]!["y"]!;
                double vw = (w - (double)t["crop"]!["left"]! - (double)t["crop"]!["right"]!) * (double)t["scale"]!["x"]!;
                double vh = (h - (double)t["crop"]!["top"]! - (double)t["crop"]!["bottom"]!) * (double)t["scale"]!["y"]!;
                var hole = frame.Screens[k];
                double hx = fx + hole.X * s - 1, hy = fy + hole.Y * s - 1, hw = hole.Width * s + 2, hh = hole.Height * s + 2;
                if (Math.Abs(x - hx) > 2 || Math.Abs(y - hy) > 2 || Math.Abs(vw - hw) > 3 || Math.Abs(vh - hh) > 3)
                    problems.Add($"the {label} is {vw:0}x{vh:0} at ({x:0},{y:0}) - the frame's hole is {hw:0}x{hh:0} at ({hx:0},{hy:0})");
                if (item["visible"]?.GetValue<bool>() == false) problems.Add($"the {label} is hidden");
                if (frameItem != null && order.IndexOf((string)item["sceneItemId"]!) < order.IndexOf((string)frameItem["sceneItemId"]!))
                    problems.Add($"the {label} is above the frame");
            }
            results.Add(problems.Count == 0
                ? new(name, true, $"✓ {name}: every window fits the {frame.Label} frame")
                : new(name, false, $"✗ {name}: " + string.Join("; ", problems)));
        }
        return results;
    }

    private static string Display(JsonNode item) => (string?)item["display"] ?? "horizontal";

    /// <summary>An image source that already shows <paramref name="path"/>.</summary>
    private JsonNode? FrameSource(List<JsonNode> sources, string path)
    {
        foreach (var src in sources.Where(x => (string?)x["type"] == "image_source"))
        {
            var file = (string?)Call($"Source[\"{(string)src["sourceId"]!}\"]", "getSettings")?["file"];
            if (file != null && string.Equals(Path.GetFullPath(file), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) return src;
        }
        return null;
    }

    private IEnumerable<JsonNode> Items(string sceneRes) => Call(sceneRes, "getItems")!.AsArray().Select(n => n!);

    private static string ItemRes(string sceneId, JsonNode item) => $"SceneItem[\"{sceneId}\",\"{(string)item["sceneItemId"]!}\",\"{(string)item["sourceId"]!}\"]";

    /// <summary>A Window Capture of a 3DS Capture window: an existing one, or a new one for the window as it is now.</summary>
    private JsonNode? WindowSource(List<JsonNode> sources, string window, string name, List<string> report)
    {
        if (FindWindowSource(sources, window) is { } found) return found;
        // the title as 3DS Capture shows it right now (with a 3DS plugged in it ends with the board id); ':' is written #3A
        var title = RecordingService.WindowTitle(window).Replace(":", "#3A");
        var made = Call("SourcesService", "createSource", name, "window_capture",
            new { window = $"{title}:Capture DisplayWindow:3ds_capture.exe", cursor = false }, new { })!;
        sources.Add(made);
        report.Add($"Window Capture \"{name}\" created");
        return made;
    }

    /// <summary>An existing Window Capture of a 3DS Capture window (null = none yet).</summary>
    private JsonNode? FindWindowSource(List<JsonNode> sources, string window)
    {
        foreach (var src in sources.Where(x => (string?)x["type"] == "window_capture"))
        {
            var settings = Call($"Source[\"{(string)src["sourceId"]!}\"]", "getSettings");
            var w = Regex.Replace((string?)settings?["window"] ?? "", "#3A", ":");
            if (w.StartsWith(window + ":") || w.StartsWith(window + " ")) return src;
        }
        return null;
    }

    /// <summary>The capture-card source already in a scene (when updating a scene that has one).</summary>
    private JsonNode? SceneDeviceSource(JsonNode? scene, List<JsonNode> sources)
    {
        if (scene == null) return null;
        // the lowest capture-card layer of the scene's own items (webcams are left alone)
        var ids = Items($"Scene[\"{(string)scene["id"]!}\"]").Where(i => Display(i) == "horizontal").Select(i => (string?)i["sourceId"]).Reverse().ToList();
        foreach (var id in ids)
            if (sources.FirstOrDefault(s => (string?)s["sourceId"] == id) is { } s && (string?)s["type"] == "dshow_input"
                && !((string?)s["name"] ?? "").Contains("cam", StringComparison.OrdinalIgnoreCase))
                return s;
        return null;
    }

    /// <summary>A Video Capture Device source for <paramref name="device"/>: an existing one, or a new one.</summary>
    private JsonNode? DeviceSource(List<JsonNode> sources, string? device, string name, List<string> report)
    {
        if (string.IsNullOrWhiteSpace(device)) return null;
        foreach (var src in sources.Where(x => (string?)x["type"] == "dshow_input"))
        {
            var settings = Call($"Source[\"{(string)src["sourceId"]!}\"]", "getSettings");
            if (((string?)settings?["video_device_id"] ?? "").StartsWith(device + ":")) return src;
        }
        var made = Call("SourcesService", "createSource", name, "dshow_input",
            new { video_device_id = DeviceId(device), res_type = 0, audio_output_mode = 1 }, new { })!;
        sources.Add(made);
        report.Add($"Video Capture Device \"{name}\" ({device}) created");
        return made;
    }

    /// <summary>Streamlabs/OBS device id: "name:path", with the path from FFmpeg's "Alternative name" ('#' written #22, ':' #3A).</summary>
    private static string DeviceId(string device)
    {
        var path = RecordingService.DevicePath(device);
        return path == null ? device + ":" : device.Replace(":", "#3A") + ":" + path.Replace("#", "#22").Replace(":", "#3A");
    }
}

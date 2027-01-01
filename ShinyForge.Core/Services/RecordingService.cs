using System.Diagnostics;
using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Continuous gameplay recording with ffmpeg, split into back-to-back segments (5/10/15/20/30 minutes) with no gap
/// between files. Files are numbered automatically: Recording_0001.mp4, Recording_0002.mp4, ... (continuing after
/// any recordings already in the folder).
/// </summary>
public sealed class RecordingService
{
    public const string WindowPrefix = "Window: ";
    public const string DevicePrefix = "Capture device: ";
    public const string NoAudio = "No audio";

    private Process? _ffmpeg;
    public bool IsRecording => _ffmpeg is { HasExited: false };
    public event Action<string>? Status;

    /// <summary>What is being recorded (the game's name) - shown when closing ShinyForge would stop it.</summary>
    public string Name { get; set; } = "";

    /// <summary>One recording from Start to Stop (automatic restarts after FFmpeg died stay in the same session).</summary>
    public sealed class Session(string folder, int firstNumber, DateTime started, int segmentSeconds)
    {
        public string Folder { get; } = folder;
        public int FirstNumber { get; } = firstNumber;
        public DateTime Started { get; } = started;
        public int SegmentSeconds { get; } = segmentSeconds;
        /// <summary>Things that happened while recording (shiny / stop target found): time, species, shiny.</summary>
        public List<(DateTime Time, string Species, bool Shiny)> Moments { get; } = new();
    }

    private Session? _session;

    /// <summary>Raised (on the thread that called Stop) when a recording has been stopped: the session and when it ended.</summary>
    public event Action<Session, DateTime>? Finished;

    /// <summary>Notes a find in the running recording (used for the YouTube title written when it stops).</summary>
    public void AddMoment(string species, bool shiny)
    {
        if (_session is { } s) lock (s.Moments) s.Moments.Add((DateTime.Now, species, shiny));
    }

    /// <summary>
    /// "-thread_queue_size N " for an input (a bigger queue, so a window / pipe input never waits on the encoder) - but only
    /// for FFmpeg 8 and older: FFmpeg 9 made it an output-only option and refuses the whole command ("cannot be applied to
    /// input url"), which broke every 3DS Capture recording.
    /// </summary>
    public static string InputQueue(int packets) => FfmpegMajor() is > 0 and < 9 ? $"-thread_queue_size {packets} " : "";

    private static (string? Path, int Major)? _ffVersion;

    private static int FfmpegMajor()
    {
        var ff = FindFfmpeg();
        if (_ffVersion is { } c && c.Path == ff) return c.Major;
        var major = 0;
        try
        {
            if (ff != null)
            {
                using var p = Process.Start(new ProcessStartInfo(ff, "-hide_banner -version") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
                var first = p.StandardOutput.ReadLine() ?? "";
                p.WaitForExit(5000);
                // "ffmpeg version 9.1-full_build-www.gyan.dev", "ffmpeg version n7.1", "ffmpeg version 6.1.1-3ubuntu5"
                var m = Regex.Match(first, @"version n?(\d+)\.");
                if (m.Success) major = int.Parse(m.Groups[1].Value);
            }
        }
        catch (Exception e) { AppPaths.Log("Reading the FFmpeg version: " + e.Message); }
        _ffVersion = (ff, major);
        return major;
    }

    public static string? FindFfmpeg()
    {
        var configured = AppSettings.Current.FfmpegPath;
        if (File.Exists(configured))
            return configured;
        if (OsInfo.Which("ffmpeg") is { } onPath)
            return onPath;
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
        if (OsInfo.IsWindows && Directory.Exists(winget))
        {
            var hit = Directory.EnumerateDirectories(winget, "Gyan.FFmpeg*")
                .SelectMany(d => Directory.EnumerateFiles(d, "ffmpeg.exe", SearchOption.AllDirectories)).FirstOrDefault();
            if (hit != null) return hit;
        }
        var local = Path.Combine(AppPaths.ToolsDir, "ffmpeg", OsInfo.Exe("ffmpeg"));
        return File.Exists(local) ? local : AppPaths.FindInBackupTools(OsInfo.Exe("ffmpeg"));
    }

    /// <summary>
    /// Video and audio capture devices reported by ffmpeg: DirectShow on Windows, AVFoundation on macOS (capture cards,
    /// cameras and "Capture screen N"), V4L2 devices + the X11 screen and PulseAudio sources on Linux.
    /// </summary>
    public static (List<string> Video, List<string> Audio) ListDevices()
    {
        var video = new List<string>();
        var audio = new List<string>();
        var ff = FindFfmpeg();
        if (OsInfo.IsLinux)
        {
            try { video.AddRange(Directory.EnumerateFiles("/dev", "video*").Order().Select(d => $"{d} ({V4lName(d)})")); } catch { }
            if (Environment.GetEnvironmentVariable("DISPLAY") is { Length: > 0 } display) video.Add($"{LinuxScreen} {display}");
            audio.Add("default");
            try
            {
                foreach (var line in ProcessRunner.Run("pactl", new[] { "list", "short", "sources" }, 5000).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    if (line.Split('\t') is { Length: > 1 } cols) audio.Add(cols[1]);
            }
            catch { /* no PulseAudio / PipeWire tools */ }
            return (video, audio);
        }
        if (ff == null)
            return (video, audio);
        var text = DeviceListing(ff);
        if (OsInfo.IsMac)
        {
            // [AVFoundation indev @ 0x...] AVFoundation video devices:  /  [0] FaceTime HD Camera  /  ... audio devices:
            var list = video;
            foreach (var line in text.Split('\n'))
            {
                if (line.Contains("video devices")) list = video;
                else if (line.Contains("audio devices")) list = audio;
                else if (Regex.Match(line, @"\]\s\[(\d+)\]\s(.+)$") is { Success: true } m) list.Add(m.Groups[2].Value.Trim());
            }
            return (video, audio);
        }
        foreach (Match m in Regex.Matches(text, "\"([^\"]+)\" \\((video|audio)\\)"))
            (m.Groups[2].Value == "video" ? video : audio).Add(m.Groups[1].Value);
        return (video, audio);
    }

    /// <summary>Windows: the system path of a DirectShow video device (FFmpeg's "Alternative name" without "@device_pnp_").</summary>
    public static string? DevicePath(string device)
    {
        var ff = FindFfmpeg();
        if (ff == null || !OsInfo.IsWindows) return null;
        var text = DeviceListing(ff);
        var m = Regex.Match(text, "\"" + Regex.Escape(device) + "\" \\(video\\)\\s*\\r?\\n[^\\n]*Alternative name \"@device_pnp_([^\"]+)\"");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// FFmpeg's list of capture devices (what it prints on standard error), at most 15 s: listing hangs now and then when a card
    /// misbehaves, and that must never freeze ShinyForge.
    /// </summary>
    private static string DeviceListing(string ff) =>
        ProcessRunner.Run(ff, OsInfo.IsMac
            ? new[] { "-hide_banner", "-f", "avfoundation", "-list_devices", "true", "-i", "" }
            : new[] { "-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy" }, 15000).Errors;

    // ------------------------------------------------------------------ what a capture card is asked for
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> DshowChecked = new();

    /// <summary>
    /// The picture format a capture card was found to give (see <see cref="CheckCard"/>): "-pixel_format nv12 -framerate 30 " or
    /// "" when it wasn't checked or gives none of them. Without it the card sends its default - often 60 pictures a second in RGB,
    /// which FFmpeg then halves and converts: about twice the processor time of asking for 30 in the card's own video format.
    /// </summary>
    public static string DshowOptions(string source, int fps) =>
        DshowChecked.TryGetValue(CardKey(source, fps), out var o) ? o : "";

    private static string CardKey(string source, int fps) => (source.StartsWith(DevicePrefix) ? source[DevicePrefix.Length..] : source) + "|" + fps;

    /// <summary>
    /// Asks a capture card (once a session, before the clip buffer or a recording opens it) which cheap picture format it gives at
    /// this frame rate. A card that's busy is asked again next time; one that gives none of them is used as before.
    /// </summary>
    public static void CheckCard(string source, int fps)
    {
        if (!OsInfo.IsWindows || source.StartsWith(WindowPrefix) || string.IsNullOrWhiteSpace(source) || source.StartsWith("(")) return;
        var key = CardKey(source, fps);
        if (DshowChecked.ContainsKey(key) || FindFfmpeg() is not { } ff) return;
        var dev = key[..key.LastIndexOf('|')];
        // what the card sends by default: a video format (YUY2, NV12...) is already cheap - only an RGB default is worth changing
        // (measured on an Elgato 4K60 Pro MK.2: its default YUY2 at 60 costs the same as anything it can be asked for)
        try
        {
            var probe = ProcessRunner.Run(ff, new[] { "-hide_banner", "-f", "dshow", "-i", "video=" + dev, "-frames:v", "1", "-f", "null", "-" }, 10000);
            var m = System.Text.RegularExpressions.Regex.Match(probe.Errors, @"Video: rawvideo[^,]*, (\w+)");
            if (probe.ExitCode != 0 || !m.Success) return;   // busy or gone: ask again next time
            var pix = m.Groups[1].Value;
            if (!pix.Contains("rgb") && !pix.Contains("bgr"))
            {
                DshowChecked[key] = "";
                AppPaths.Log($"Capture card \"{dev}\": sends {pix} - used as it is");
                return;
            }
        }
        catch { return; }
        foreach (var fmt in new[] { "nv12", "yuv420p", "yuyv422", "" })
        {
            var opts = (fmt.Length > 0 ? $"-pixel_format {fmt} " : "") + $"-framerate {fps} ";
            var args = new List<string> { "-hide_banner", "-loglevel", "error", "-f", "dshow" };
            if (fmt.Length > 0) args.AddRange(new[] { "-pixel_format", fmt });
            args.AddRange(new[] { "-framerate", fps.ToString(), "-i", "video=" + dev, "-frames:v", "2", "-f", "null", "-" });
            try
            {
                var r = ProcessRunner.Run(ff, args.ToArray(), 10000);
                if (r.ExitCode == 0)
                {
                    DshowChecked[key] = opts;
                    AppPaths.Log($"Capture card \"{dev}\": {(fmt.Length > 0 ? fmt : "its own format")} at {fps} pictures a second");
                    return;
                }
                if (!r.Errors.Contains("Could not set video options", StringComparison.OrdinalIgnoreCase) &&
                    !r.Errors.Contains("Could not find", StringComparison.OrdinalIgnoreCase)) return;   // busy or gone: ask again next time
            }
            catch { return; }
        }
        DshowChecked[key] = "";
        AppPaths.Log($"Capture card \"{dev}\": its default picture format is used");
    }

    /// <summary>Linux: the X11 screen as a "device" (ffmpeg x11grab).</summary>
    public const string LinuxScreen = "Screen (X11)";

    private static string V4lName(string dev)
    {
        try { return File.ReadAllText($"/sys/class/video4linux/{Path.GetFileName(dev)}/name").Trim(); } catch { return "video device"; }
    }

    /// <summary>
    /// ffmpeg input arguments for a capture source and audio device on this OS, and the -map options that go with them.
    /// <paramref name="bigBuffers"/>: the longer DirectShow buffers used for full recordings on Windows.
    /// </summary>
    public static (string Input, string Maps, bool HasAudio) BuildInput(string source, string audio, bool bigBuffers)
    {
        var hasAudio = !string.IsNullOrWhiteSpace(audio) && audio != NoAudio;
        var dev = source.StartsWith(DevicePrefix) ? source[DevicePrefix.Length..] : source;
        if (OsInfo.IsMac)
        {
            // AVFoundation takes video and audio as one input: "video name:audio name".
            var input = $"-f avfoundation -framerate 30 -capture_cursor 0 -i \"{dev}:{(hasAudio ? audio : "none")}\"";
            return (input, hasAudio ? "-map 0:v -map 0:a" : "-map 0:v", hasAudio);
        }
        if (OsInfo.IsLinux)
        {
            var video = dev.StartsWith(LinuxScreen)
                ? $"-f x11grab -framerate 30 -draw_mouse 0 -i {dev[LinuxScreen.Length..].Trim()}"
                : $"-f v4l2 -framerate 30 -i {dev.Split(' ')[0]}";
            return (video + (hasAudio ? $" -f pulse -i \"{audio}\"" : ""), hasAudio ? "-map 0:v -map 1:a" : "-map 0:v", hasAudio);
        }
        string win = source.StartsWith(WindowPrefix)
            ? $"-f gdigrab -framerate 30 -draw_mouse 0 -i title=\"{source[WindowPrefix.Length..]}\""
            : $"-f dshow -rtbufsize {(bigBuffers ? "512M" : "256M")} -i video=\"{dev}\"";
        if (hasAudio) win += $" -f dshow -rtbufsize {(bigBuffers ? "256M" : "128M")} -i audio=\"{audio}\"";
        return (win, hasAudio ? "-map 0:v -map 1:a" : "-map 0:v", hasAudio);
    }

    // ------------------------------------------------------------------ screens, sound and console frames
    public const string Top3DS = WindowPrefix + "3DS Capture - Top";
    public const string Bottom3DS = WindowPrefix + "3DS Capture - Bottom";
    /// <summary>Both 3DS Capture windows, stacked like a real DS / 3DS (games from Gen 4 to 7 on DS and 3DS).</summary>
    public const string Both3DS = WindowPrefix + "3DS Capture - Top + Bottom (stacked)";
    /// <summary>The sound 3DS Capture plays (it receives the 3DS audio over the USB cable and plays it on the speakers).</summary>
    public const string AppAudio3DS = "3DS Capture sound (from the USB cable)";
    public const string Capture3DSProcess = "3ds_capture";
    /// <summary>Recording Streamlabs Desktop's window (Switch games): Streamlabs shows the console scene with its own frame.</summary>
    public const string StreamlabsWindow = WindowPrefix + "Streamlabs Desktop";
    public static bool IsStreamlabs(string source) => source.StartsWith(StreamlabsWindow);

    /// <summary>Everything that decides what a recording looks and sounds like.</summary>
    public sealed record CaptureSpec(string Source, string Audio, Platform Platform = Platform.Switch, string Overlay = "", bool CropToGame = true);

    /// <summary>The FFmpeg inputs + filter graph for a capture, and the 3DS Capture sound grabber when that is used (start it before FFmpeg).</summary>
    public sealed record CaptureCommand(string Args, bool HasAudio, ProcessAudioCapture? AppAudio, string Description, WindowGrabbers? Grabbers = null);

    /// <summary>Games on DS and 3DS (Gen 4-7) have two screens; Game Boy games and Switch games one.</summary>
    public static bool HasTwoScreens(Platform p) => p is Platform.NDS or Platform.N3DS;

    /// <summary>
    /// The black border around older games inside the 3DS top screen, in pixels of the 400x240 screen (left, top, right, bottom).
    /// Used by recordings (FFmpeg crop) and by the Streamlabs scenes (source crop).
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom) TopScreenBorder(Platform p) => p switch
    {
        Platform.NDS => (40, 0, 40, 0),                    // DS mode: 320x240 in the middle (measured on Pokémon Pearl: x 40-359; bottom fills 320x240)
        Platform.GB or Platform.GBC => (67, 0, 66, 0),     // Virtual Console: 160x144 scaled to 267x240 (measured on Pokémon Red: x 67-333)
        Platform.GBA => (20, 0, 20, 0),                    // 240x160 enlarged 1.5x to 360x240 (measured on Pokémon Ruby: x 20-379)
        _ => (0, 0, 0, 0),
    };

    /// <summary>FFmpeg crop for <see cref="TopScreenBorder"/> (works at any 3DS Capture window size).</summary>
    private static string? TopCrop(Platform p)
    {
        var (l, t, r, b) = TopScreenBorder(p);
        if (l + t + r + b == 0) return null;
        return $"crop=trunc(iw*{400 - l - r}/800)*2:trunc(ih*{240 - t - b}/480)*2:iw*{l}/400:ih*{t}/240";
    }

    /// <summary>
    /// <paramref name="bigBuffers"/> = a full recording. Otherwise (a shiny-clip buffer, which runs for hours) the picture is
    /// made the cheap way: 30 pictures a second and bilinear scaling (full recordings keep 60 and lanczos).
    /// </summary>
    public static CaptureCommand BuildCapture(CaptureSpec s, bool bigBuffers)
    {
        bool light = !bigBuffers;
        var inputs = new List<string>();   // ffmpeg input arguments, in order
        int count = 0;                      // number of ffmpeg inputs so far (one string can hold two on macOS/Linux)
        var videos = new List<(int Index, string Source)>();
        string audioMap = "";
        ProcessAudioCapture? appAudio = null;
        WindowGrabbers? grabbers = null;
        bool hasAudio = !string.IsNullOrWhiteSpace(s.Audio) && s.Audio != NoAudio;
        bool isDevice = !s.Source.StartsWith(WindowPrefix);
        if (OsInfo.IsWindows)
        {
            var sources = s.Source == Both3DS ? new[] { Top3DS, Bottom3DS } : new[] { s.Source };
            // two windows: each grabbed by an FFmpeg of its own (two gdigrab inputs in one FFmpeg get ~3 pictures a second)
            if (sources.Length > 1) grabbers = new WindowGrabbers();
            foreach (var v in sources)
            {
                inputs.Add(grabbers != null && v.StartsWith(WindowPrefix)
                    ? grabbers.Add(WindowTitle(v[WindowPrefix.Length..]))
                    : v.StartsWith(WindowPrefix)
                    ? $"-f gdigrab -framerate 30 -draw_mouse 0 {InputQueue(512)}-i title=\"{WindowTitle(v[WindowPrefix.Length..])}\""
                    : $"-f dshow -rtbufsize {(bigBuffers ? "512M" : "256M")} {DshowOptions(v, bigBuffers ? 60 : 30)}-i video=\"{(v.StartsWith(DevicePrefix) ? v[DevicePrefix.Length..] : v)}\"");
                videos.Add((count++, v));
            }
            if (s.Audio == AppAudio3DS)
            {
                appAudio = new ProcessAudioCapture(Capture3DSProcess);
                inputs.Add(appAudio.FfmpegInput);
            }
            else if (hasAudio)
                inputs.Add($"-f dshow -rtbufsize {(bigBuffers ? "256M" : "128M")} -i audio=\"{s.Audio}\"");
            if (hasAudio) audioMap = $"-map {count++}:a";
        }
        else
        {
            // macOS: one AVFoundation input with picture + sound; Linux: the video input, then PulseAudio
            var (input, _, a) = BuildInput(s.Source, s.Audio, bigBuffers);
            inputs.Add(input);
            videos.Add((0, s.Source));
            hasAudio = a;
            count = OsInfo.IsLinux && a ? 2 : 1;
            if (a) audioMap = OsInfo.IsMac ? "-map 0:a" : "-map 1:a";
        }
        int nextIndex = count;

        // per-screen picture: crop the black border of 3DS Capture's top window for DS / Game Boy games
        string Prep(int k)
        {
            var (idx, src) = videos[k];
            var crop = s.CropToGame && src == Top3DS ? TopCrop(s.Platform) : null;
            return $"[{idx}:v]" + (crop != null ? crop + "," : "");
        }

        // the console the game belongs to; Streamlabs' window already shows its own console scene, so no second frame
        var frame = IsStreamlabs(s.Source) ? null : ConsoleFrames.Pick(s.Overlay, s.Platform, s.Source);
        string graph, what;
        if (frame != null && ConsoleFrames.Exists(frame))
        {
            // the frame picture is read ONCE and repeated by the overlay (eof_action=repeat); "-loop 1" re-read and decoded the
            // PNG 30 times a second, which used most of the processor time of a clip buffer
            inputs.Add($"-i \"{ConsoleFrames.PathOf(frame)}\"");
            int frameIdx = nextIndex;
            // fit the console into 1920x1080 (even size for H.264), then put each screen exactly into its hole, frame on top
            double scale = Math.Min(1.0, Math.Min(1920.0 / frame.Width, 1080.0 / frame.Height));
            int cw = Even(frame.Width * scale), ch = Even(frame.Height * scale);
            double sx = (double)cw / frame.Width, sy = (double)ch / frame.Height;
            var parts = new List<string> { $"color=c=black:s={cw}x{ch}:r={(isDevice && !light ? 60 : 30)}[bg]" };
            string last = "bg";
            for (int k = 0; k < videos.Count && k < frame.Screens.Length; k++)
            {
                var r = frame.Screens[k];
                // cover the hole completely: round outwards (the frame's opaque edge hides the extra pixel)
                int x0 = (int)Math.Floor(r.X * sx), y0 = (int)Math.Floor(r.Y * sy);
                int x1 = (int)Math.Ceiling((r.X + r.Width) * sx), y1 = (int)Math.Ceiling((r.Y + r.Height) * sy);
                parts.Add($"{Prep(k)}{(light && isDevice ? "fps=30," : "")}scale={x1 - x0}:{y1 - y0}:flags={(light ? "bilinear" : "lanczos")},setsar=1[s{k}]");
                parts.Add($"[{last}][s{k}]overlay={x0}:{y0}:shortest=1[c{k}]");
                last = $"c{k}";
            }
            parts.Add($"[{frameIdx}:v]scale={cw}:{ch},format=rgba[fr]");
            parts.Add($"[{last}][fr]overlay=0:0:eof_action=repeat,format=yuv420p[v]");
            graph = string.Join(";", parts);
            what = $"{frame.Label} frame, {cw}x{ch}";
        }
        else if (videos.Count == 2)
        {
            // top above bottom like a real console; the narrower bottom screen is centred (2x, sharp pixels)
            bool ds = s.Platform == Platform.NDS && s.CropToGame;
            int tw = ds ? 320 : 400;
            graph = $"{Prep(0)}scale={tw}:240:flags=neighbor,setsar=1[t];" +
                    $"{Prep(1)}scale=320:240:flags=neighbor,pad={tw}:240:(ow-iw)/2:0,setsar=1[b];" +
                    $"[t][b]vstack=inputs=2,scale=iw*2:ih*2:flags=neighbor,format=yuv420p[v]";
            what = $"top + bottom screen, {tw * 2}x960";
        }
        else
        {
            graph = $"{Prep(0)}{(light && isDevice ? "fps=30," : "")}scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p[v]";
            what = "one screen";
        }
        if (frame != null && !ConsoleFrames.Exists(frame))
        {
            AppPaths.Log($"Console frame {ConsoleFrames.PathOf(frame)} not found - recording without it");
            what += $", NO {frame.Label} frame ({frame.File} missing in {ConsoleFrames.Folder})";
        }
        var args = $"{string.Join(" ", inputs)} -filter_complex \"{graph}\" -map \"[v]\" {audioMap}".Trim();
        return new CaptureCommand(args, hasAudio, appAudio, what + (hasAudio ? $", sound: {s.Audio}" : ", no sound"), grabbers);
    }

    /// <summary>
    /// The full title of the window that starts with <paramref name="start"/>: with a 3DS plugged in, 3DS Capture adds the
    /// board's id ("3DS Capture - Top  ::  [abc123]"), and FFmpeg needs the exact title. Unchanged if no such window is open.
    /// </summary>
    public static string WindowTitle(string start) => FindWindow(start)?.Title ?? start;

    /// <summary>The window whose title is (or starts with) <paramref name="start"/>: its full title and inside size.</summary>
    public static (string Title, int Width, int Height)? FindWindow(string start)
    {
        if (!OsInfo.IsWindows) return null;
        (string, int, int)? found = null;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var sb = new System.Text.StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            var t = sb.ToString();
            if (t != start && !(found == null && t.StartsWith(start + " "))) return true;
            // a minimized window can't be captured (it records nothing): bring it back without taking the focus
            if (IsIconic(h)) ShowWindow(h, 4 /* SW_SHOWNOACTIVATE */);
            GetClientRect(h, out var rc);
            found = (t, rc.Right - rc.Left, rc.Bottom - rc.Top);
            return t != start;
        }, IntPtr.Zero);
        return found;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    private struct Rect { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);

    private delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr param);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int max);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);

    private static int Even(double v) => Math.Max(2, (int)Math.Round(v / 2) * 2);

    /// <summary>
    /// The audio that belongs to a capture source: 3DS Capture's own sound for the 3DS windows, otherwise the capture card's
    /// audio device (same name as the video device, e.g. "Game Capture 4K60 Pro MK.2 Audio"), or any "Capture" device.
    /// </summary>
    public static string DefaultAudio(string source, IReadOnlyList<string> audios)
    {
        if (source.StartsWith(WindowPrefix + "3DS Capture") && OsInfo.IsWindows) return AppAudio3DS;
        var dev = source.StartsWith(DevicePrefix) ? source[DevicePrefix.Length..] : source;
        return audios.FirstOrDefault(a => a == dev + " Audio")
            ?? audios.FirstOrDefault(a => dev.Length > 0 && a.StartsWith(dev, StringComparison.OrdinalIgnoreCase))
            ?? (dev.Contains("USB Video") ? audios.FirstOrDefault(a => a.Contains("USB Digital Audio")) : null)   // Switch 2 card (MS2109)
            ?? audios.FirstOrDefault(a => a.Contains("Capture", StringComparison.OrdinalIgnoreCase) && a.EndsWith("Audio"))
            ?? NoAudio;
    }

    public static int NextNumber(string folder)
    {
        if (!Directory.Exists(folder))
            return 1;
        int max = 0;
        foreach (var f in Directory.EnumerateFiles(folder, "Recording_*.mp4"))
        {
            var m = Regex.Match(Path.GetFileNameWithoutExtension(f), @"Recording_(\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out var n)) max = Math.Max(max, n);
        }
        return max + 1;
    }

    public void Start(string source, string audio, string folder, int minutes) => Start(new CaptureSpec(source, audio), folder, minutes, minutes * 60);

    public void Start(string source, string audio, string folder, int minutes, int segmentSeconds) => Start(new CaptureSpec(source, audio), folder, minutes, segmentSeconds);

    public void Start(CaptureSpec spec, string folder, int minutes) => Start(spec, folder, minutes, minutes * 60);

    public void Start(CaptureSpec spec, string folder, int minutes, int segmentSeconds)
    {
        if (IsRecording)
            throw new InvalidOperationException("Already recording.");
        var ff = FindFfmpeg() ?? throw new FileNotFoundException("ffmpeg is not installed.");
        Directory.CreateDirectory(folder);
        int start = NextNumber(folder);

        var cmd = BuildCapture(spec, bigBuffers: true);
        LastError = null;
        if (_session == null) _restarts = 0;   // a new recording (not an automatic restart) gets its own 5 restarts
        CloseInputs();
        _appAudio = cmd.AppAudio;
        _appAudio?.Start();
        _grabbers = cmd.Grabbers;
        _grabbers?.Start(ff);
        var output = Path.Combine(folder, "Recording_%04d.mp4");
        var args = $"-hide_banner -y {cmd.Args} " +
                   VideoEncoder.Args(21) + " " +
                   (cmd.HasAudio ? "-c:a aac -b:a 192k " : "") +
                   $"-f segment -segment_time {segmentSeconds} -reset_timestamps 1 -segment_start_number {start} " +
                   $"-segment_format mp4 -strftime 0 \"{output}\"";

        AppPaths.Log("ffmpeg " + args);
        var psi = new ProcessStartInfo(ff, args)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        _ffmpeg = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg didn't start.");
        _ffmpeg.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Data)) return;
            if (VideoEncoder.IsEncoderError(e.Data)) VideoEncoder.Broken(e.Data);   // the next restart uses x264
            if (e.Data.Contains("Opening '"))
                Status?.Invoke("Writing " + Path.GetFileName(Regex.Match(e.Data, "'([^']+)'").Groups[1].Value));
            else if (e.Data.Contains("Error", StringComparison.OrdinalIgnoreCase) || e.Data.Contains("Could not", StringComparison.OrdinalIgnoreCase))
            {
                LastError = e.Data.Trim();
                Status?.Invoke(LastError);
            }
            AppPaths.Log("ffmpeg: " + e.Data);
        };
        _ffmpeg.BeginErrorReadLine();
        _session ??= new Session(folder, start, DateTime.Now, segmentSeconds);
        _last = (spec, folder, minutes, segmentSeconds);
        _wanted = true;
        lock (Started) if (!Started.Contains(this)) Started.Add(this);
        _lastSize = -1;
        _lastGrowth = DateTime.Now;
        Status?.Invoke($"Recording ({cmd.Description}) - {minutes}-minute segments starting at Recording_{start:0000}.mp4");
    }

    private ProcessAudioCapture? _appAudio;
    private WindowGrabbers? _grabbers;

    /// <summary>
    /// The recording file FFmpeg writes now, with its REAL size. A folder listing keeps showing the size (0) and time a file
    /// had when FFmpeg opened it until something asks for that file itself, so each file is read again (Refresh) - the
    /// listing alone made a working recording look empty: "The recording didn't start" after 20 s, then it was stopped.
    /// </summary>
    private static FileInfo? NewestRecording(string folder)
    {
        var files = new DirectoryInfo(folder).EnumerateFiles("Recording_*.mp4").ToList();
        foreach (var f in files) f.Refresh();
        return files.OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
    }

    /// <summary>The last error line FFmpeg printed in this recording (null = none).</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// A few seconds after Start: is the recording really being written? (ffmpeg alive and the newest file growing past 0 bytes.)
    /// Returns that file, or null with <see cref="LastError"/> telling why.
    /// </summary>
    public FileInfo? WrittenFile()
    {
        if (_last is not { } l || !Directory.Exists(l.Folder)) return null;
        var newest = NewestRecording(l.Folder);
        return IsRecording && newest is { Length: > 0 } && (DateTime.Now - newest.LastWriteTime).TotalSeconds < 30 ? newest : null;
    }

    // ------------------------------------------------------------------ health check (used by HealthMonitor)
    private (CaptureSpec Spec, string Folder, int Minutes, int Seconds)? _last;
    private bool _wanted;          // the user wants a recording running (Start called, Stop not)
    public bool Wanted => _wanted;
    private int _restarts;
    private long _lastSize = -1;
    private DateTime _lastGrowth = DateTime.Now;
    /// <summary>The recorders that were started and not stopped (one per game page at most).</summary>
    private static readonly List<RecordingService> Started = new();

    /// <summary>The recordings running now (or wanted and about to be restarted after FFmpeg died).</summary>
    public static List<RecordingService> Running()
    {
        lock (Started) return Started.Where(r => r.IsRecording || r.Wanted).ToList();
    }

    /// <summary>
    /// Checks a running recording: ffmpeg must still be alive and the current file must keep growing.
    /// If ffmpeg died unexpectedly it is restarted automatically (numbering continues). Null = nothing to report.
    /// </summary>
    public (bool Error, string Message)? CheckHealth()
    {
        if (!_wanted || _last is not { } l) return null;
        if (!IsRecording)
        {
            if (_restarts >= 5) return (true, "Recording stopped unexpectedly and couldn't be restarted - check the capture device / disk.");
            _restarts++;
            try
            {
                _wanted = false;
                Start(l.Spec, l.Folder, l.Minutes, l.Seconds);
                return (true, $"Recording had stopped unexpectedly (ffmpeg exited) - restarted automatically (attempt {_restarts}).");
            }
            catch (Exception e)
            {
                _wanted = true;   // tried again at the next check (the capture card may be back by then)
                return (true, "Recording stopped unexpectedly and restarting failed: " + e.Message);
            }
        }
        var newest = NewestRecording(l.Folder);
        var size = newest?.Length ?? 0;
        if (size != _lastSize) { _lastSize = size; _lastGrowth = DateTime.Now; return null; }
        if ((DateTime.Now - _lastGrowth).TotalSeconds > 120)
            return (false, $"The recording file {newest?.Name ?? "(none)"} hasn't grown for {(int)(DateTime.Now - _lastGrowth).TotalMinutes} min - is the capture source still sending video?");
        return null;
    }

    /// <summary>Stops gracefully ("q") so the last segment is finalized and playable.</summary>
    public void Stop()
    {
        _wanted = false;
        lock (Started) Started.Remove(this);
        var session = _session;
        _session = null;
        try
        {
            if (IsRecording) StopFfmpeg();
            else CloseInputs();   // FFmpeg had died: what fed it ends too
        }
        finally
        {
            if (session != null)
                try { Finished?.Invoke(session, DateTime.Now); }
                catch (Exception e) { AppPaths.Log("After the recording stopped: " + e.Message); }
        }
    }

    private void StopFfmpeg()
    {
        try
        {
            _ffmpeg!.StandardInput.WriteLine("q");
            if (!_ffmpeg.WaitForExit(15000))
                _ffmpeg.Kill();
        }
        catch { try { _ffmpeg?.Kill(); } catch { } }
        CloseInputs();
        Status?.Invoke("Recording stopped.");
    }

    /// <summary>Lets go of what feeds FFmpeg: the 3DS Capture sound and the window grabbers.</summary>
    private void CloseInputs()
    {
        _appAudio?.Dispose();
        _appAudio = null;
        _grabbers?.Dispose();
        _grabbers = null;
    }
}

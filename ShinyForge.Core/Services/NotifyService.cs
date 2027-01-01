using System.Net.Http.Json;
using System.Text;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Sends alerts to your phone / Discord: a Discord channel webhook and/or ntfy (free push app for Android/iPhone,
/// https://ntfy.sh - subscribe to your topic in the app). Used for shinies and for problems found by the system check.
/// </summary>
public static class NotifyService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly HttpClient UploadHttp = new() { Timeout = TimeSpan.FromMinutes(5) };

    /// <summary>Discord takes files up to 10 MB from a webhook (servers without boosts): a bigger clip is made smaller first.</summary>
    internal const long DiscordFileLimit = 9_500_000;
    private static readonly Dictionary<string, DateTime> Recent = new();

    public static bool Configured
    {
        get
        {
            var s = AppSettings.Current;
            return !string.IsNullOrWhiteSpace(s.DiscordWebhookUrl) || !string.IsNullOrWhiteSpace(s.NtfyTopic);
        }
    }

    /// <summary>Sends to every configured service. Never throws; returns a short result text (for the Test button).</summary>
    /// <param name="videoPath">A clip to upload to Discord (made smaller when it's over Discord's limit); ntfy gets the text.</param>
    public static async Task<string> SendAsync(string title, string message, bool important = false, string? imagePath = null, string? videoPath = null)
    {
        var s = AppSettings.Current;
        if (!Configured) return "No notification service is set up (Settings → Notifications).";
        // don't spam the same message (e.g. a problem that keeps coming back)
        var key = title + "|" + message;
        lock (Recent)
        {
            if (Recent.TryGetValue(key, out var t) && (DateTime.Now - t).TotalMinutes < 5) return "Skipped (sent less than 5 minutes ago).";
            Recent[key] = DateTime.Now;
        }
        var results = new List<string>();
        if (!string.IsNullOrWhiteSpace(s.DiscordWebhookUrl))
        {
            try
            {
                HttpResponseMessage r;
                string? file = imagePath, made = null, note = "";
                if (file == null && videoPath != null && File.Exists(videoPath))
                {
                    (file, note) = await Task.Run(() => DiscordVideo(videoPath));
                    if (file != videoPath) made = file;
                }
                var body = message.Length > 1600 ? message[..1600] + "…" : message;   // Discord refuses a message over 2,000 characters
                var payload = new { username = "ShinyForge", content = (important && s.DiscordMentionEveryone ? "@everyone " : "") + $"**{title}**\n{body}{note}" };
                if (file != null && File.Exists(file))
                {
                    try
                    {
                        using var form = new MultipartFormDataContent();
                        form.Add(new StringContent(System.Text.Json.JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"), "payload_json");
                        form.Add(new ByteArrayContent(await File.ReadAllBytesAsync(file)), "file", Path.GetFileName(videoPath ?? file));
                        r = await UploadHttp.PostAsync(s.DiscordWebhookUrl.Trim(), form);
                    }
                    finally { if (made != null) try { File.Delete(made); } catch { } }
                }
                else
                    r = await Http.PostAsJsonAsync(s.DiscordWebhookUrl.Trim(), payload);
                results.Add(r.IsSuccessStatusCode ? "Discord: sent" : $"Discord: error {(int)r.StatusCode}");
            }
            catch (Exception e) { results.Add("Discord: " + e.Message); }
        }
        if (!string.IsNullOrWhiteSpace(s.NtfyTopic))
        {
            try
            {
                var server = string.IsNullOrWhiteSpace(s.NtfyServer) ? "https://ntfy.sh" : s.NtfyServer.TrimEnd('/');
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{server}/{Uri.EscapeDataString(s.NtfyTopic.Trim())}")
                {
                    Content = new StringContent(message, Encoding.UTF8),
                };
                req.Headers.Add("Title", Ascii(title));
                req.Headers.Add("Priority", important ? "urgent" : "default");
                req.Headers.Add("Tags", important ? "sparkles" : "warning");
                var r = await Http.SendAsync(req);
                results.Add(r.IsSuccessStatusCode ? "ntfy: sent" : $"ntfy: error {(int)r.StatusCode}");
            }
            catch (Exception e) { results.Add("ntfy: " + e.Message); }
        }
        // nothing got through: the same message may be tried again right away
        if (!results.Any(r => r.EndsWith(": sent"))) lock (Recent) Recent.Remove(key);
        var text = string.Join(", ", results);
        AppPaths.Log($"notify '{title}': {text}");
        return text;
    }

    /// <summary>Fire-and-forget version.</summary>
    public static void Send(string title, string message, bool important = false, string? imagePath = null, string? videoPath = null) =>
        _ = Task.Run(() => SendAsync(title, message, important, imagePath, videoPath));

    /// <summary>
    /// The clip to upload to Discord: itself when it fits, else a smaller copy (temp file; 720p or 540p, bit rate set to fit;
    /// a long clip keeps only its end, where the shiny is). Null (and why) when it can't be made to fit.
    /// </summary>
    internal static (string? File, string Note) DiscordVideo(string clip, long limit = DiscordFileLimit)
    {
        try
        {
            if (new FileInfo(clip).Length <= limit) return (clip, "");
            var ff = RecordingService.FindFfmpeg();
            if (ff == null) return (null, "\n(The clip is too big for Discord and FFmpeg wasn't found to make it smaller.)");
            var probe = ProcessRunner.Run(ff, new[] { "-hide_banner", "-i", clip }, 20000);
            var m = System.Text.RegularExpressions.Regex.Match(probe.Errors, @"Duration: (\d+):(\d+):(\d+(?:\.\d+)?)");
            if (!m.Success) return (null, "\n(The clip is too big for Discord and its length couldn't be read.)");
            var seconds = int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60
                          + double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
            const int audioKbps = 96, minKbps = 700;   // 540p at 700k still looks right; an 80 s Max Lair clip fits whole
            var bits = limit * 0.92 * 8;                                       // room for the container
            var kbps = (int)(bits / Math.Max(1, seconds) / 1000) - audioKbps;
            var args = new List<string> { "-hide_banner", "-y" };
            var note = "";
            if (kbps < minKbps)
            {
                var keep = Math.Max(5, (int)(bits / 1000 / (minKbps + audioKbps)));
                args.AddRange(new[] { "-sseof", "-" + keep });
                kbps = minKbps;
                note = $"\n(Last {keep} seconds - the whole clip is too big for Discord.)";
            }
            var height = kbps >= 1100 ? 720 : 540;
            args.AddRange(new[] { "-i", clip, "-vf", $"scale=-2:'min({height},ih)'" });
            args.AddRange((VideoEncoder.Hardware switch
            {
                "h264_nvenc" => $"-c:v h264_nvenc -preset p4 -rc vbr -b:v {kbps}k -maxrate {kbps}k -bufsize {kbps * 2}k",
                "h264_qsv" => $"-c:v h264_qsv -preset veryfast -b:v {kbps}k -maxrate {kbps}k",
                "h264_amf" => $"-c:v h264_amf -rc cbr -b:v {kbps}k",
                _ => $"-c:v libx264 -preset veryfast -b:v {kbps}k -maxrate {kbps}k -bufsize {kbps * 2}k",
            }).Split(' '));
            var output = Path.Combine(Path.GetTempPath(), "ShinyForge-discord-" + Guid.NewGuid().ToString("N")[..8] + ".mp4");
            args.AddRange(new[] { "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", audioKbps + "k", "-movflags", "+faststart", output });
            var run = ProcessRunner.Run(ff, args, 300000);
            if (run.ExitCode != 0 || !File.Exists(output))
            {
                AppPaths.Log("Discord clip: making it smaller failed: " + run.Errors.Split('\n').LastOrDefault(l => l.Trim().Length > 0));
                return (null, "\n(The clip is too big for Discord and couldn't be made smaller - it's saved on the PC.)");
            }
            if (new FileInfo(output).Length > limit)
            {
                File.Delete(output);
                return (null, "\n(The clip is too big for Discord even made smaller - it's saved on the PC.)");
            }
            return (output, note);
        }
        catch (Exception e)
        {
            AppPaths.Log("Discord clip: " + e.Message);
            return (null, "\n(The clip couldn't be prepared for Discord - it's saved on the PC.)");
        }
    }

    private static string Ascii(string s) => new(s.Select(c => c < 128 ? c : c == 'é' ? 'e' : '*').ToArray());

    /// <summary>Hooks the system check: problems are sent too (if enabled in Settings).</summary>
    public static void Attach()
    {
        HealthMonitor.Problem += item =>
        {
            if (!AppSettings.Current.NotifyProblems || item.State == HealthState.Ok) return;
            if (item.State == HealthState.Warning && !AppSettings.Current.NotifyWarnings) return;
            Send($"ShinyForge {(item.State == HealthState.Error ? "problem" : "warning")}: {item.Feature}", item.Message);
        };
    }
}

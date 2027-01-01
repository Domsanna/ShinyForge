using System.Diagnostics;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Rolling "replay buffer" while a hunt runs: FFmpeg records the capture source into a ring of 10-second pieces
/// (only the last ~N seconds are kept). When a shiny appears, the pieces are joined into one video
/// "Shiny_&lt;species&gt;_&lt;time&gt;.mp4" (a stop target / rule that isn't shiny: "Found_&lt;species&gt;_...") (in the game's recording folder, or Data\Shiny Clips).
/// Not used while the normal recording is running (that already has the moment) - one capture device can't be opened twice.
/// </summary>
public sealed class ShinyClipService
{
    private Process? _ff;
    private string _dir = "";
    private string _outFolder = "";
    private bool _wanted;
    public bool Running => _ff is { HasExited: false };
    public string? LastError { get; private set; }

    public static string DefaultFolder => Path.Combine(AppPaths.DataDir, "Shiny Clips");

    /// <summary>
    /// Every folder that holds saved shiny clips (.mp4): each game's "Shiny clips" folder in the games folder (by game title),
    /// then the data folder's "Shiny Clips" that older versions saved into. For Settings → Shiny clips → Open.
    /// </summary>
    public static List<(string Name, string Folder, int Count)> SavedFolders(string? gamesRoot = null, string? oldFolder = null)
    {
        var list = new List<(string, string, int)>();
        static int Clips(string dir) { try { return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.mp4").Count() : 0; } catch { return 0; } }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in GameCatalog.All)
        {
            var dir = Path.Combine(GameFolders.For(g, gamesRoot), GameFolders.ShinyClips);
            if (!seen.Add(dir)) continue;
            if (Clips(dir) is var n and > 0) list.Add((g.Title, dir, n));
        }
        var old = oldFolder ?? DefaultFolder;
        if (Clips(old) is var o and > 0) list.Add(("Older clips (ShinyForge data folder)", old, o));
        return list;
    }

    /// <summary>The buffers that were started and not stopped.</summary>
    private static readonly List<ShinyClipService> Started = new();

    /// <summary>ShinyForge is closing: every clip buffer stops (its FFmpeg would otherwise keep recording on its own).</summary>
    public static void StopAll()
    {
        List<ShinyClipService> all;
        lock (Started) all = Started.ToList();
        foreach (var c in all) c.Stop();
    }

    private ProcessAudioCapture? _appAudio;
    private WindowGrabbers? _grabbers;

    public void Start(string source, string audio, string gameId, string outFolder) => Start(new RecordingService.CaptureSpec(source, audio), gameId, outFolder);

    public void Start(RecordingService.CaptureSpec spec, string gameId, string outFolder)
    {
        var source = spec.Source;
        Stop();
        var ff = RecordingService.FindFfmpeg();
        if (ff == null || string.IsNullOrWhiteSpace(source)) { LastError = "no FFmpeg or capture source"; return; }
        // a window source (3DS Capture) that isn't open: FFmpeg would only fail ("Can't find window") and be restarted every
        // minute. Wait for the window instead - the system check starts the buffer once it's open (GitHub issue #4).
        if (MissingWindow(source) is { } missing)
        {
            if (WaitingForWindow != missing) AppPaths.Log($"Shiny clip buffer waiting: the window \"{missing}\" isn't open.");
            WaitingForWindow = missing;
            LastError = $"the window \"{missing}\" isn't open";
            return;
        }
        WaitingForWindow = null;
        _dir = Path.Combine(AppPaths.DataDir, "ClipBuffer", gameId);
        _outFolder = string.IsNullOrWhiteSpace(outFolder) ? DefaultFolder : outFolder;
        StopLeftover(_dir);
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
        Directory.CreateDirectory(_dir);
        var seconds = Math.Clamp(AppSettings.Current.ShinyClipSeconds, 20, 300);
        var wrap = seconds / 10 + 2;
        var cmd = RecordingService.BuildCapture(spec, bigBuffers: false);
        lock (Started) if (!Started.Contains(this)) Started.Add(this);
        _appAudio = cmd.AppAudio;
        _appAudio?.Start();
        _grabbers = cmd.Grabbers;
        _grabbers?.Start(ff);
        var args = $"-hide_banner -loglevel error -y {cmd.Args} {VideoEncoder.Args(23)} " +
                   "-g 60 " + (cmd.HasAudio ? "-c:a aac -b:a 128k " : "") +
                   $"-f segment -segment_time 10 -segment_wrap {wrap} -reset_timestamps 1 \"{Path.Combine(_dir, "buf%03d.ts")}\"";
        try
        {
            _ff = Process.Start(new ProcessStartInfo(ff, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true })!;
            _ff.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                LastError = e.Data;
                AppPaths.Log("clip buffer ffmpeg: " + e.Data);
                if (VideoEncoder.IsEncoderError(e.Data)) VideoEncoder.Broken(e.Data);   // the system check restarts the buffer with x264
            };
            _ff.BeginErrorReadLine();
            try { File.WriteAllText(Path.Combine(_dir, PidFile), _ff.Id.ToString()); } catch { }
            _wanted = true;
            LastError = null;
            AppPaths.Log($"Shiny clip buffer started ({seconds}s) from {source}, encoded by {VideoEncoder.Describe()}");
        }
        catch (Exception e)
        {
            Stop();   // what feeds FFmpeg (the window grabbers, the app's sound) ends too
            LastError = e.Message;
            AppPaths.Log("Shiny clip buffer: FFmpeg didn't start: " + e.Message);
        }
    }

    private const string PidFile = "ffmpeg.pid";

    /// <summary>The capture window the buffer is waiting for (not open yet), else null.</summary>
    public string? WaitingForWindow { get; private set; }

    /// <summary>The first window of <paramref name="source"/> that isn't open (Windows only; null when all are there).</summary>
    public static string? MissingWindow(string source)
    {
        if (!OsInfo.IsWindows || !source.StartsWith(RecordingService.WindowPrefix)) return null;
        var windows = source == RecordingService.Both3DS ? new[] { RecordingService.Top3DS, RecordingService.Bottom3DS } : new[] { source };
        foreach (var w in windows)
        {
            var title = w[RecordingService.WindowPrefix.Length..];
            if (RecordingService.FindWindow(title) == null) return title;
        }
        return null;
    }

    /// <summary>
    /// The buffer FFmpeg of an earlier ShinyForge that was closed without stopping it (killed, crashed) still writes into
    /// <paramref name="dir"/>: stops exactly that process (its id is in the folder's ffmpeg.pid; checked to be an FFmpeg
    /// started before the file was written, so a reused id is never touched).
    /// </summary>
    private static void StopLeftover(string dir)
    {
        var pidFile = Path.Combine(dir, PidFile);
        try
        {
            if (!File.Exists(pidFile) || !int.TryParse(File.ReadAllText(pidFile).Trim(), out var pid)) return;
            using var p = Process.GetProcessById(pid);
            if (!p.ProcessName.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase) || p.StartTime > File.GetLastWriteTime(pidFile).AddSeconds(5)) return;
            p.Kill();
            p.WaitForExit(5000);
            AppPaths.Log($"Stopped a leftover shiny-clip buffer FFmpeg (pid {pid})");
        }
        catch (ArgumentException) { } // already gone
        catch (Exception e) { AppPaths.Log("Leftover clip buffer: " + e.Message); }
    }

    public void Stop()
    {
        _wanted = false;
        lock (Started) Started.Remove(this);
        WaitingForWindow = null;
        if (_ff is { HasExited: false })
        {
            try { _ff.StandardInput.WriteLine("q"); if (!_ff.WaitForExit(5000)) _ff.Kill(); } catch { try { _ff.Kill(); } catch { } }
        }
        _ff = null;
        _appAudio?.Dispose();
        _appAudio = null;
        _grabbers?.Dispose();
        _grabbers = null;
    }

    /// <summary>For the system check: the buffer should be running while wanted.</summary>
    public string? Problem() => _wanted && !Running ? "The shiny-clip buffer stopped (FFmpeg exited): " + (LastError ?? "unknown error") : null;

    /// <summary>Keeps recording a few more seconds, then joins the buffer into one video. Returns its path (or null).</summary>
    public async Task<string?> SaveClipAsync(string tag)
    {
        if (!Running) return null;
        await Task.Delay(8000); // a little after the moment too
        var pieces = new DirectoryInfo(_dir).EnumerateFiles("buf*.ts").Where(f => f.Length > 0).OrderBy(f => f.LastWriteTimeUtc).ToList();
        if (pieces.Count == 0) return null;
        var copyDir = Path.Combine(_dir, "save_" + DateTime.Now.Ticks);
        Directory.CreateDirectory(copyDir);
        var list = new List<string>();
        foreach (var p in pieces)
        {
            var c = Path.Combine(copyDir, p.Name);
            try { using var src = new FileStream(p.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var dst = File.Create(c); await src.CopyToAsync(dst); list.Add(c); }
            catch { }
        }
        var listFile = Path.Combine(copyDir, "list.txt");
        await File.WriteAllLinesAsync(listFile, list.Select(f => $"file '{f.Replace("'", "'\\''")}'"));
        Directory.CreateDirectory(_outFolder);
        var safe = string.Concat(tag.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        var outFile = Path.Combine(_outFolder, $"{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.mp4"); // tag = "Shiny_<species>" or "Found_<species>"
        var ff = RecordingService.FindFfmpeg()!;
        var psi = new ProcessStartInfo(ff, $"-hide_banner -loglevel error -y -f concat -safe 0 -i \"{listFile}\" -c copy -bsf:a aac_adtstoasc \"{outFile}\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        using var p2 = Process.Start(psi)!;
        var err = await p2.StandardError.ReadToEndAsync();
        await p2.WaitForExitAsync();
        try { Directory.Delete(copyDir, true); } catch { }
        if (p2.ExitCode != 0 || !File.Exists(outFile))
        {
            HealthMonitor.Report("Shiny clips", HealthState.Warning, "Couldn't save the shiny clip: " + err.Trim());
            return null;
        }
        AppPaths.Log("Shiny clip saved: " + outFile);
        return outFile;
    }
}

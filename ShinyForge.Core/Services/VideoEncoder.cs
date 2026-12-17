using System.Diagnostics;

using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// The H.264 encoder for recordings and shiny-clip buffers. The graphics card's encoder (NVIDIA NVENC, Intel Quick Sync,
/// AMD AMF) takes almost no processor time; x264 (the processor) is used when none works or the setting is off. Each is
/// compared once with x264 on 8 s of 1080p test video and used only if it keeps up and saves at least half the processor time; the result is remembered.
/// </summary>
public static class VideoEncoder
{
    private static readonly object Lock = new();
    private static bool _probed;
    private static string? _hardware;
    private static string? _brokenWhy;

    /// <summary>For tests: what to try (default: NVENC, Quick Sync, AMF on Windows; nothing elsewhere).</summary>
    public static Func<string[]> Candidates { get; set; } = () => OsInfo.IsWindows ? new[] { "h264_nvenc", "h264_qsv", "h264_amf" } : Array.Empty<string>();

    /// <summary>The graphics card encoder in use (h264_nvenc...), or null when x264 is used.</summary>
    public static string? Hardware
    {
        get
        {
            if (!AppSettings.Current.GpuEncoding || !PcOptimizer.Allowed) return null;   // tested only after the user said yes
            Probe();
            lock (Lock) return _hardware;
        }
    }

    /// <summary>For Settings / the CPU warning: what encodes the videos.</summary>
    public static string Describe() => Hardware switch
    {
        "h264_nvenc" => "the graphics card (NVIDIA NVENC)",
        "h264_qsv" => "the graphics chip (Intel Quick Sync)",
        "h264_amf" => "the graphics card (AMD AMF)",
        _ => "the processor (x264)" + (_brokenWhy != null ? " - the graphics card's encoder failed: " + _brokenWhy : ""),
    };

    /// <summary>FFmpeg video encoder options, same quality scale as x264's CRF (lower = better, 23 = default).</summary>
    public static string Args(int quality) => Hardware switch
    {
        "h264_nvenc" => $"-c:v h264_nvenc -preset p4 -rc vbr -cq {quality} -b:v 0",
        "h264_qsv" => $"-c:v h264_qsv -preset veryfast -global_quality {quality}",
        "h264_amf" => $"-c:v h264_amf -quality speed -rc cqp -qp_i {quality} -qp_p {quality}",
        _ => $"-c:v libx264 -preset veryfast -crf {quality}",
    };

    /// <summary>Starts the test in the background (at start-up), so the first recording doesn't wait for it.</summary>
    public static void Warm() => _ = Task.Run(() => { try { _ = Hardware; } catch { } });

    /// <summary>An FFmpeg error line that means the graphics card's encoder doesn't work (driver, too many sessions...).</summary>
    public static bool IsEncoderError(string line) =>
        _hardware != null && (line.Contains("nvenc", StringComparison.OrdinalIgnoreCase) || line.Contains("_qsv", StringComparison.OrdinalIgnoreCase)
                              || line.Contains("_amf", StringComparison.OrdinalIgnoreCase) || line.Contains("Error while opening encoder")
                              || line.Contains("OpenEncodeSessionEx") || line.Contains("No capable devices found"));

    /// <summary>The graphics card's encoder failed while recording: use x264 from now on (until ShinyForge restarts).</summary>
    public static void Broken(string why)
    {
        lock (Lock)
        {
            if (_hardware == null) return;
            AppPaths.Log($"Video encoder {_hardware} failed ({why}) - using x264 (the processor) from now on");
            _hardware = null;
            _brokenWhy = why.Trim();
            _probed = true;
        }
    }

    /// <summary>For tests and the optimization check: forget the remembered encoder and test again next time.</summary>
    public static void Reset()
    {
        lock (Lock) { _probed = false; _hardware = null; _brokenWhy = null; }
        AppSettings.Current.GpuEncoderFound = "";
    }

    /// <summary>For the Settings switch: use the remembered encoder again (no new test).</summary>
    public static void Reload() { lock (Lock) { _probed = false; _hardware = null; } }

    private static void Probe()
    {
        lock (Lock)
        {
            if (_probed) return;
            _probed = true;
            // tested before: use what was found (the check runs once; "Check my PC for optimizations" tests again)
            var known = AppSettings.Current.GpuEncoderFound;
            if (known == "none") return;
            if (known != "" && Candidates().Contains(known)) { _hardware = known; return; }
            var ff = RecordingService.FindFfmpeg();
            if (ff == null) return;
            // A real comparison, not just "does it start": the same 8 seconds of moving full-HD video (what a clip buffer
            // encodes) on each graphics card encoder and on the processor. The card is used only if it keeps up with real
            // time and needs at most half the processor time x264 needs - on this PC, not in general.
            var made = Bench(ff, "wrapped_avframe");          // making the test picture alone (taken off both)
            var x264 = Bench(ff, "libx264 -preset veryfast -crf 23");
            if (made == null || x264 == null) { AppPaths.Log("Video encoder test: the processor test failed - using x264"); Remember("none", "The test couldn't run."); return; }
            double Cost((double Cpu, double Wall) r) => Math.Max(1, r.Cpu - made.Value.Cpu);
            var lines = new List<string> { $"processor (x264): {Cost(x264.Value) / 1000:0.0} s of processor time for 8 s of 1080p video" };
            string? best = null;
            double bestCost = double.MaxValue;
            foreach (var enc in Candidates())
            {
                var r = Bench(ff, enc);
                if (r == null) { lines.Add($"{Name(enc)}: not available"); continue; }
                var cost = Cost(r.Value);
                var keepsUp = r.Value.Wall < TestSeconds * 1000 / 1.2;   // at least 1.2x real time, with room for the capture itself
                var saves = cost <= Cost(x264.Value) / 2;
                lines.Add($"{Name(enc)}: {cost / 1000:0.0} s of processor time, {TestSeconds * 1000 / r.Value.Wall:0.0}x real time" +
                          (!keepsUp ? " - too slow" : !saves ? " - doesn't save enough processor time" : ""));
                if (keepsUp && saves && cost < bestCost) { best = enc; bestCost = cost; }
            }
            var result = string.Join("; ", lines);
            AppPaths.Log("Video encoder test: " + result);
            if (best != null)
            {
                _hardware = best;
                Remember(best, result);
                AppPaths.Log($"Video encoder: {best} (graphics card) - recordings and shiny clips use it");
            }
            else
            {
                AppPaths.Log("Video encoder: no graphics card encoder is worth it here - recordings and shiny clips use x264 (the processor)");
                Remember("none", result);
            }
        }
    }

    private const int TestSeconds = 8;

    private static string Name(string enc) => enc switch
    {
        "h264_nvenc" => "NVIDIA NVENC", "h264_qsv" => "Intel Quick Sync", "h264_amf" => "AMD AMF", _ => enc,
    };

    /// <summary>Encodes 8 s of moving 1080p30 video as fast as it can; the processor time and wall time it took (null: failed).</summary>
    private static (double Cpu, double Wall)? Bench(string ff, string encoder)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            using var p = Process.Start(new ProcessStartInfo(ff,
                $"-hide_banner -loglevel error -f lavfi -i testsrc2=s=1920x1080:r=30 -t {TestSeconds} -pix_fmt yuv420p -c:v {encoder} -f null -")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true })!;
            var err = p.StandardError.ReadToEndAsync();
            double cpu = 0;
            while (!p.WaitForExit(100))
            {
                try { p.Refresh(); cpu = p.TotalProcessorTime.TotalMilliseconds; } catch { }
                if (sw.Elapsed.TotalSeconds > 60) { try { p.Kill(); } catch { } return null; }
            }
            try { cpu = Math.Max(cpu, p.TotalProcessorTime.TotalMilliseconds); } catch { }
            sw.Stop();
            return p.ExitCode == 0 ? (cpu, sw.Elapsed.TotalMilliseconds) : null;
        }
        catch { return null; }
    }

    private static void Remember(string found, string result)
    {
        AppSettings.Current.GpuEncoderFound = found;
        AppSettings.Current.GpuTestResult = result;
        try { AppSettings.Current.Save(); } catch { }
    }
}

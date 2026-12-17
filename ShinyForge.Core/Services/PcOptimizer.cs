using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// The optimization check: what this PC can do to keep ShinyForge's processor use low. It runs once and the result is
/// remembered (the encoder it found is used from then on, without testing again). ShinyForge asks before running it - nothing
/// is tested before the user says yes - and asks again only when a release adds a new check (raise <see cref="ChecksVersion"/>)
/// or, after a "no", once with the next version. Today: the graphics card's video encoders compared with the processor (8 s of 1080p test video each, nothing
/// saved) and how busy the processor is.
/// </summary>
public static class PcOptimizer
{
    /// <summary>Raise this in a release that adds a new optimization check: every PC is asked (once) to run it.</summary>
    public const int ChecksVersion = 1;

    /// <summary>There's a check this PC hasn't done, and this version hasn't asked about it yet.</summary>
    public static bool ShouldAsk => AppSettings.Current.OptimizeChecksDone < ChecksVersion
                                    && AppSettings.Current.OptimizeAskedVersion != AppInfo.Display;

    /// <summary>The user allowed the check (the graphics card's encoder is only tested and used then).</summary>
    public static bool Allowed => AppSettings.Current.OptimizeAllowed;

    /// <summary>Stores the answer for this version.</summary>
    public static void Answer(bool allowed)
    {
        AppSettings.Current.OptimizeAskedVersion = AppInfo.Display;
        AppSettings.Current.OptimizeAllowed = allowed;
        AppSettings.Current.Save();
        AppPaths.Log($"Optimization check for {AppInfo.Display}: {(allowed ? "allowed" : "declined")}");
    }

    public const string Question =
        "Can ShinyForge check whether your PC can be optimized?\n\n" +
        "It encodes the same 8 seconds of full-HD test video on your processor and on your graphics card (about half a minute, nothing is saved), " +
        "and uses the graphics card for shiny clips and recordings only if it keeps up and clearly saves processor time on your PC. It also looks at how busy " +
        "your processor is.\n\nNothing is tested unless you say yes. You can run it later from Settings > Performance.";

    /// <summary>For Settings > Performance: what encodes the videos and how busy the processor is (never runs a test).</summary>
    public static string StatusLine()
    {
        var s = AppSettings.Current;
        string video;
        if (!s.GpuEncoding) video = "Videos are encoded by the processor (x264): \"Encode videos on the graphics card\" is off.";
        else if (!Allowed || s.GpuEncoderFound == "") video = "Your PC hasn't been checked yet, so videos are encoded by the processor (x264). Press \"Check my PC for optimizations\".";
        else if (s.GpuEncoderFound == "none") video = "No graphics card encoder works on this PC, so videos are encoded by the processor (x264).";
        else video = $"Videos are encoded by {VideoEncoder.Describe()}.";
        if (s.GpuTestResult.Length > 0) video += " Measured: " + s.GpuTestResult + ".";
        var cpu = CpuMonitor.LastMinute is { } m ? $" Processor over the last minute: {m.Total:0}% busy, {m.Ours:0}% of it ShinyForge." : "";
        return video + cpu;
    }

    /// <summary>Runs every check and returns what it found, one line each (runs FFmpeg: call off the UI thread).</summary>
    public static List<string> Run()
    {
        var found = new List<string>();
        VideoEncoder.Reset();
        if (RecordingService.FindFfmpeg() == null)
            found.Add("FFmpeg isn't installed yet, so the video encoders can't be tested. Install it from Tools & Updates, then run the check again.");
        else if (!AppSettings.Current.GpuEncoding)
            found.Add("\"Encode videos on the graphics card\" is off in Settings > Performance, so the processor (x264) encodes clips and recordings. Turn it on to use less processor.");
        else if (VideoEncoder.Hardware is { } hw)
            found.Add($"Your graphics card is the better choice on this PC: shiny clips and recordings now use {VideoEncoder.Describe()} instead of the processor.");
        else
            found.Add("The processor (x264) stays in charge of clips and recordings: no graphics card encoder on this PC kept up with real time while saving at least half the processor time " +
                      "(or none is there - updating the graphics driver can make one available).");
        if (AppSettings.Current.GpuTestResult.Length > 0)
            found.Add("Measured, 8 seconds of full-HD video each: " + AppSettings.Current.GpuTestResult + ".");

        if (CpuMonitor.LastMinute is { } m)
            found.Add($"Your processor was {m.Total:0}% busy over the last minute; ShinyForge used {m.Ours:0}% of it." +
                      (m.Total >= CpuMonitor.RisingAt ? " That's high - close programs you don't need while hunting." : ""));
        found.Add(AppSettings.Current.WarnHighCpu
            ? "ShinyForge warns you on Home when the processor stays busy (75% or more for a minute)."
            : "The busy-processor warning is off (Settings > Performance).");
        AppSettings.Current.OptimizeChecksDone = ChecksVersion;
        AppSettings.Current.Save();
        found.Add("This is remembered: ShinyForge won't test again unless a new version adds a new check (or you press \"Check my PC for optimizations\" in Settings).");
        AppPaths.Log("Optimization check: " + string.Join(" | ", found));
        return found;
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Watches how busy the PC's processor is (Windows). Every 5 seconds it reads the whole processor's use and ShinyForge's
/// own share (ShinyForge + its FFmpeg encoders); the system check warns when the last minute averaged 75% or more
/// ("getting high") or 90% or more ("high"), naming what uses it. A busy processor makes bots miss timings and clips stutter.
/// </summary>
public static class CpuMonitor
{
    public const string FeatureRising = "CPU";
    public const string FeatureHigh = "CPU usage high";
    public const double RisingAt = 75, HighAt = 90;

    private static readonly object Lock = new();
    private static readonly Queue<(double Total, double Ours)> Samples = new();
    private static System.Threading.Timer? _timer;
    private static (ulong Idle, ulong Kernel, ulong User)? _lastSystem;
    private static readonly Dictionary<int, double> LastOurs = new();
    private static DateTime _lastAt;

    /// <summary>For tests: replaces the samples (whole processor %, ShinyForge's %).</summary>
    public static Func<(double Total, double Ours)?>? Sampler { get; set; }

    public static void Start()
    {
        if (!OsInfo.IsWindows && Sampler == null) return;
        _timer ??= new System.Threading.Timer(_ => Sample(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    /// <summary>The last minute's average: whole processor and ShinyForge's share (null until there are 3 samples).</summary>
    public static (double Total, double Ours)? LastMinute
    {
        get
        {
            lock (Lock)
            {
                if (Samples.Count < 3) return null;
                return (Samples.Average(s => s.Total), Samples.Average(s => s.Ours));
            }
        }
    }

    /// <summary>Takes one sample (the timer does this every 5 s).</summary>
    public static void Sample()
    {
        try
        {
            var s = Sampler != null ? Sampler() : Measure();
            if (s == null) return;
            lock (Lock)
            {
                Samples.Enqueue(s.Value);
                while (Samples.Count > 12) Samples.Dequeue();
            }
        }
        catch { }
    }

    public static void Clear() { lock (Lock) Samples.Clear(); }

    /// <summary>The system check: a warning while the processor is busy (none when the setting is off).</summary>
    public static IEnumerable<HealthItem> Check()
    {
        if (!AppSettings.Current.WarnHighCpu || LastMinute is not { } m || m.Total < RisingAt) yield break;
        var high = m.Total >= HighAt;
        var others = TopOthers();
        var msg = $"Your PC's processor {(high ? "is very busy" : "is getting busy")}: {m.Total:0}% over the last minute. " +
                  $"ShinyForge and its video encoders use {m.Ours:0}% of it" +
                  (others.Count > 0 ? $"; the busiest other programs: {string.Join(", ", others)}" : "") + ". ";
        msg += high ? "Bots can miss button timings and shiny clips can stutter. " : "";
        var tips = new List<string>();
        if (others.Count > 0) tips.Add("close programs you don't need");
        if (m.Ours >= 25)
        {
            tips.Add("run fewer shiny-clip buffers or recordings at once (each game hunting with shiny clips on keeps one running)");
            if (VideoEncoder.Hardware == null) tips.Add("turn on \"Encode videos on the graphics card\" in Settings > Performance");
        }
        if (tips.Count > 0) msg += "To lower it: " + string.Join("; ", tips) + ".";
        yield return new HealthItem(high ? FeatureHigh : FeatureRising, HealthState.Warning, msg.Trim(), DateTime.Now);
    }

    /// <summary>The two busiest programs that aren't ShinyForge or FFmpeg, over one second ("Chrome 23%").</summary>
    private static List<string> TopOthers()
    {
        var result = new List<string>();
        if (!OsInfo.IsWindows) return result;
        try
        {
            var me = Environment.ProcessId;
            double Cpu(Process p) { try { return p.TotalProcessorTime.TotalMilliseconds; } catch { return -1; } }
            var all = Process.GetProcesses();
            var before = all.Where(p => p.Id != me && p.Id != 0 && !p.ProcessName.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase)
                                        && p.ProcessName != "Idle").ToDictionary(p => p.Id, p => (p.ProcessName, Cpu(p)));
            foreach (var p in all) p.Dispose();   // each holds a handle until the garbage collector gets to it
            Thread.Sleep(1000);
            var cores = Environment.ProcessorCount;
            var use = new List<(string Name, double Pct)>();
            foreach (var (id, (name, t0)) in before)
            {
                if (t0 < 0) continue;
                try { using var p = Process.GetProcessById(id); var t1 = Cpu(p); if (t1 >= t0) use.Add((name, (t1 - t0) / 10.0 / cores)); }
                catch { }
            }
            // a program with many processes (browsers) counts once
            foreach (var g in use.GroupBy(u => u.Name).Select(g => (Name: g.Key, Pct: g.Sum(x => x.Pct))).OrderByDescending(g => g.Pct).Take(2))
                if (g.Pct >= 5) result.Add($"{g.Name} {g.Pct:0}%");
        }
        catch { }
        return result;
    }

    // ------------------------------------------------------------------ measuring (Windows)
    [StructLayout(LayoutKind.Sequential)] private struct FileTime { public uint Low, High; public ulong Value => ((ulong)High << 32) | Low; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    private static (double, double)? Measure()
    {
        if (!OsInfo.IsWindows || !GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var now = (idle.Value, kernel.Value, user.Value);
        var at = DateTime.UtcNow;

        // ShinyForge's share: this process + every FFmpeg (they are ShinyForge's recordings, clip buffers and screen grabbers)
        var ours = new Dictionary<int, double>();
        try { using var me = Process.GetCurrentProcess(); ours[me.Id] = me.TotalProcessorTime.TotalMilliseconds; } catch { }
        foreach (var p in Process.GetProcessesByName("ffmpeg"))
        {
            try { ours[p.Id] = p.TotalProcessorTime.TotalMilliseconds; } catch { }
            p.Dispose();
        }

        (double, double)? result = null;
        if (_lastSystem is { } last)
        {
            var idleD = (double)(now.Item1 - last.Idle);
            var total = (double)(now.Item2 - last.Kernel + now.Item3 - last.User);   // kernel time includes idle time
            var busy = total > 0 ? Math.Clamp((total - idleD) / total * 100, 0, 100) : 0;
            var wall = (at - _lastAt).TotalMilliseconds * Environment.ProcessorCount;
            double oursD = 0;
            foreach (var (id, t) in ours) if (LastOurs.TryGetValue(id, out var t0) && t >= t0) oursD += t - t0;
            result = (busy, wall > 0 ? Math.Clamp(oursD / wall * 100, 0, 100) : 0);
        }
        _lastSystem = (now.Item1, now.Item2, now.Item3);
        _lastAt = at;
        LastOurs.Clear();
        foreach (var (id, t) in ours) LastOurs[id] = t;
        return result;
    }
}

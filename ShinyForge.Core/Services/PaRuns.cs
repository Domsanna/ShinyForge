using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>One run of a Pokémon Automation program, from its log: started, stopped (null while it runs), its last numbers.</summary>
public sealed class PaRun
{
    public string Program { get; init; } = "";              // "PokemonBDSP:EggHatcher"
    public DateTime Started { get; init; }
    public DateTime? Ended { get; set; }
    /// <summary>The program's own counters from its last "Current Stats:" line, in its order ("Encounters" → 1234).</summary>
    public List<(string Name, long Value)> Stats { get; set; } = new();
    /// <summary>The Pokémon the program says it's hatching ("Hatched species: Gible"), or "" when it doesn't say.</summary>
    public string Species { get; set; } = "";

    public Game? Game => PokemonAutomation.GameFor(Program);
    /// <summary>"EggHatcher" → "Egg Hatcher".</summary>
    public string Name => Regex.Replace(Program.Split(':').Last(), "(?<=[a-z])(?=[A-Z])", " ");

    /// <summary>The number that counts tries (encounters, resets, eggs...), or 0 when the program reports none.</summary>
    public long Count => PaRuns.CountOf(Stats);
    public string StatsText => (Species.Length > 0 ? Species + ": " : "") + string.Join(", ", Stats.Where(s => s.Value > 0 || s.Name == PaRuns.CountName(Stats)).Select(s => $"{s.Name} {s.Value:N0}"));
}

/// <summary>
/// Follows Pokémon Automation's log (SerialPrograms.log next to the running SerialPrograms.exe) while it runs outside
/// ShinyForge: "&lt;b&gt;Starting Program: PokemonBDSP:EggHatcher&lt;/b&gt;" starts a run, every "Current Stats: Encounters: 12 - Shinies: 0"
/// line updates its numbers, "Program State: STOPPED" ends it. The log is read once from the start, then only what was added
/// (it grows to megabytes). Checked at most every 3 s.
/// </summary>
public static class PaRuns
{
    private static readonly Regex LineTime = new(@"^[A-Z]?(?<t>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)", RegexOptions.Compiled);
    private static readonly Regex StatPair = new(@"(?<n>[^:\-][^:]*?):\s*(?<v>[\d,]+)", RegexOptions.Compiled);

    private sealed class LogState
    {
        public long Position;
        public string Partial = "";
        public readonly List<PaRun> Runs = new();
    }

    private static readonly Dictionary<string, LogState> Logs = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _lastLook;
    private static readonly object Gate = new();

    /// <summary>The counters that count tries, most telling first.</summary>
    private static readonly string[] CountNames =
    [
        "Encounters", "Wild Encounters", "Resets", "Soft Resets", "Attempts", "Eggs Hatched", "Hatched", "Eggs",
        "Searches", "Fetches", "Pokemon", "Pokémon", "Batches", "Raids", "Matches", "Rounds",
    ];

    public static string? CountName(List<(string Name, long Value)> stats) =>
        CountNames.FirstOrDefault(c => stats.Any(s => s.Name.Equals(c, StringComparison.OrdinalIgnoreCase)))
        ?? stats.FirstOrDefault(s => !s.Name.Contains("Shin", StringComparison.OrdinalIgnoreCase) && !s.Name.Contains("Error", StringComparison.OrdinalIgnoreCase)).Name;

    public static long CountOf(List<(string Name, long Value)> stats) =>
        CountName(stats) is { } n ? stats.First(s => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).Value : 0;

    /// <summary>Test hook: the logs to follow (default: next to every running SerialPrograms.exe).</summary>
    public static Func<IEnumerable<string>> LogFiles = RunningLogs;

    private static IEnumerable<string> RunningLogs()
    {
        if (!OsInfo.IsWindows) yield break;
        foreach (var proc in Process.GetProcessesByName("SerialPrograms"))
        {
            using var owned = proc;   // let go of its handle right away
            string? exe;
            try { exe = proc.MainModule?.FileName; } catch { continue; }
            if (exe != null && LogFor(exe) is { } log) yield return log;
        }
    }

    /// <summary>
    /// The log of a running SerialPrograms.exe: PA writes it in its current folder - the release folder when started from there
    /// (its usual shortcut), Binaries64 (next to the exe) when started from that folder. The newer of the two is the live one.
    /// </summary>
    public static string? LogFor(string exe)
    {
        var dir = Path.GetDirectoryName(exe)!;
        return new[] { Path.Combine(dir, "SerialPrograms.log"), Path.Combine(Path.GetDirectoryName(dir) ?? dir, "SerialPrograms.log") }
            .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    /// <summary>Every program run seen in the followed logs (newest last).</summary>
    public static List<PaRun> All()
    {
        lock (Gate)
        {
            if ((DateTime.Now - _lastLook).TotalSeconds >= 3)
            {
                _lastLook = DateTime.Now;
                foreach (var log in LogFiles().Distinct(StringComparer.OrdinalIgnoreCase))
                    try { Follow(log); } catch (Exception e) { AppPaths.Log("Pokémon Automation log: " + e.Message); }
            }
            return Logs.Values.SelectMany(l => l.Runs).OrderBy(r => r.Started).ToList();
        }
    }

    /// <summary>The runs going on now (a program that's running).</summary>
    public static List<PaRun> Running() => All().Where(r => r.Ended == null).ToList();

    /// <summary>Tries counted by Pokémon Automation for a game in a span of time (a hunt profile's own).</summary>
    public static long CountFor(Game game, Func<DateTime, bool> covers) =>
        All().Where(r => r.Game?.Id == game.Id && (covers(r.Started) || r.Ended == null && covers(DateTime.Now))).Sum(r => r.Count);

    /// <summary>Forget what was read (self-test).</summary>
    public static void Reset() { lock (Gate) { Logs.Clear(); _lastLook = DateTime.MinValue; } }

    private static void Follow(string log)
    {
        if (!File.Exists(log)) return;
        if (!Logs.TryGetValue(log, out var st))
        {
            Logs[log] = st = new LogState();
            ReadEarlierLogs(log, st);
        }
        using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length < st.Position)
        {
            // PA starts a new log every ~50 MB and renames the full one SerialPrograms-<date>-<time>.log: the program keeps running,
            // so the rest of the old file is read and the runs are kept. Any other smaller log is PA started again.
            if (RolledOver(log, st.Position) is { } old)
            {
                using (var ofs = new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    ofs.Seek(st.Position, SeekOrigin.Begin);
                    foreach (var raw in (st.Partial + new StreamReader(ofs).ReadToEnd()).Split('\n'))
                        Read(st, raw.TrimEnd('\r'));
                }
                st.Position = 0; st.Partial = "";
            }
            else { st.Position = 0; st.Partial = ""; st.Runs.Clear(); }   // a new log (PA restarted)
        }
        if (fs.Length == st.Position) return;
        fs.Seek(st.Position, SeekOrigin.Begin);
        var text = st.Partial + new StreamReader(fs).ReadToEnd();
        st.Position = fs.Length;
        var lastBreak = text.LastIndexOf('\n');
        st.Partial = lastBreak < 0 ? text : text[(lastBreak + 1)..];
        if (lastBreak < 0) return;
        foreach (var raw in text[..lastBreak].Split('\n'))
            Read(st, raw.TrimEnd('\r'));
    }

    /// <summary>
    /// Started after PA began a new log (it does every ~50 MB): the program running may have started in an earlier, renamed one
    /// (SerialPrograms-&lt;date&gt;-&lt;time&gt;.log). Those are read back to the last "Starting Program" so the run is known.
    /// </summary>
    private static void ReadEarlierLogs(string log, LogState st)
    {
        try
        {
            if (FileHas(log, "Starting Program: ")) return;
            var dir = Path.GetDirectoryName(log)!;
            var chain = new List<string>();
            var after = File.GetCreationTimeUtc(log);
            foreach (var f in Directory.GetFiles(dir, Path.GetFileNameWithoutExtension(log) + "-*.log").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal))
            {
                var info = new FileInfo(f);
                if ((after - info.LastWriteTimeUtc).TotalMinutes > 10 || chain.Count >= 30) break;   // not right before the next one: PA wasn't running across it
                chain.Add(f);
                if (FileHas(f, "Starting Program: ")) break;
                after = info.CreationTimeUtc < info.LastWriteTimeUtc ? info.CreationTimeUtc : info.LastWriteTimeUtc.AddHours(-12);
            }
            if (chain.Count == 0 || !FileHas(chain[^1], "Starting Program: ")) return;
            chain.Reverse();
            foreach (var f in chain)
            {
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(fs);
                while (r.ReadLine() is { } line) Read(st, line);
            }
        }
        catch (Exception e) { AppPaths.Log("Pokémon Automation log (earlier files): " + e.Message); }
    }

    private static bool FileHas(string file, string text)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs);
        while (r.ReadLine() is { } line) if (line.Contains(text, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>The full log PA just renamed when it started a new one (same folder, written lately, at least as long as was read), or null.</summary>
    private static string? RolledOver(string log, long read)
    {
        try
        {
            var dir = Path.GetDirectoryName(log)!;
            return Directory.GetFiles(dir, Path.GetFileNameWithoutExtension(log) + "-*.log")
                .Select(f => new FileInfo(f))
                .Where(f => f.Length >= read && (DateTime.UtcNow - f.LastWriteTimeUtc).TotalMinutes < 30)
                .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
        }
        catch { return null; }
    }

    /// <summary>One log line.</summary>
    private static void Read(LogState st, string line)
    {
        var m = LineTime.Match(line);
        if (!m.Success || !DateTime.TryParse(m.Groups["t"].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return;
        var open = st.Runs.Count > 0 && st.Runs[^1].Ended == null ? st.Runs[^1] : null;
        int i;
        if ((i = line.IndexOf("Starting Program: ", StringComparison.Ordinal)) >= 0)
        {
            if (open != null) open.Ended = at;
            var name = line[(i + 18)..];
            var end = name.IndexOf('<');
            st.Runs.Add(new PaRun { Program = (end < 0 ? name : name[..end]).Trim(), Started = at });
            if (st.Runs.Count > 500) st.Runs.RemoveAt(0);
        }
        else if (open != null && (i = line.IndexOf("Current Stats: ", StringComparison.Ordinal)) >= 0)
        {
            var stats = new List<(string, long)>();
            foreach (var part in line[(i + 15)..].Split(" - "))
                if (StatPair.Match(part) is { Success: true } p && long.TryParse(p.Groups["v"].Value.Replace(",", ""), out var v))
                    stats.Add((p.Groups["n"].Value.Trim(), v));
            if (stats.Count > 0) open.Stats = stats;
        }
        else if (open != null && (i = line.IndexOf("Hatched species: ", StringComparison.Ordinal)) >= 0)
        {
            // ShinyForge's Shiny Egg Loop: "Hatched species: Gible (gible)"
            var name = line[(i + 17)..];
            var paren = name.IndexOf(" (", StringComparison.Ordinal);
            name = (paren < 0 ? name : name[..paren]).Trim();
            if (name.Length > 0) open.Species = name;
        }
        else if (open != null && line.Contains("Program State: STOPPED", StringComparison.Ordinal))
            open.Ended = at;
    }
}

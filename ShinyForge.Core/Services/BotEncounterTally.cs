using System.Globalization;
using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// The Switch encounter bot's encounters for hunt profiles: one line per encounter ("time,game id") in
/// EncounterBot\hunt_encounters.csv. In Max Lair one adventure (talking to the lady, Solo Adventure) is one encounter; in
/// the other modes every Pokémon the bot reads. The first time, the adventures and encounters already in ShinyForge's log
/// are taken over, so hunts from before have their counts too.
/// </summary>
public static class BotEncounterTally
{
    private static readonly object Lock = new();
    private static (long Len, DateTime Write, List<(DateTime Time, string Game)> Rows)? _cache;

    internal static string FilePath => Path.Combine(EncounterBotService.Folder, "hunt_encounters.csv");

    /// <summary>One encounter of <paramref name="game"/> now (or at <paramref name="at"/>).</summary>
    public static void Add(Game game, DateTime? at = null)
    {
        try
        {
            lock (Lock)
            {
                EnsureImported();
                File.AppendAllText(FilePath, $"{(at ?? DateTime.Now):yyyy-MM-dd HH:mm:ss},{game.Id}\n");
            }
        }
        catch (Exception e) { AppPaths.Log("Hunt encounters (encounter bot): " + e.Message); }
    }

    /// <summary>How many encounters of this game fall where <paramref name="covers"/> says.</summary>
    public static int Count(string gameId, Func<DateTime, bool> covers)
    {
        lock (Lock)
        {
            EnsureImported();
            return Rows().Count(r => r.Game == gameId && covers(r.Time));
        }
    }

    private static List<(DateTime Time, string Game)> Rows()
    {
        var info = new FileInfo(FilePath);
        if (!info.Exists) return new();
        if (_cache is { } c && c.Len == info.Length && c.Write == info.LastWriteTimeUtc) return c.Rows;
        var rows = new List<(DateTime, string)>();
        foreach (var line in File.ReadLines(FilePath))
        {
            var comma = line.IndexOf(',');
            if (comma > 0 && DateTime.TryParseExact(line[..comma], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                rows.Add((t, line[(comma + 1)..].Trim()));
        }
        _cache = (info.Length, info.LastWriteTimeUtc, rows);
        return rows;
    }

    private static readonly Regex StartLine = new(@"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  Encounter bot: Starting (.+) for Pokémon (.+)\.$");
    private static readonly Regex AdventureLine = new(@"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  Encounter bot: Select Solo\.\.\.");
    private static readonly Regex EncounterLine = new(@"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  Encounter bot: (?:Battle )?Encounter: ");

    /// <summary>First use: takes the encounters over from ShinyForge's log (as far back as it goes).</summary>
    private static void EnsureImported()
    {
        if (File.Exists(FilePath)) return;
        Directory.CreateDirectory(EncounterBotService.Folder);
        var lines = new List<string>();
        try { if (File.Exists(AppPaths.LogFile)) lines = ImportLog(File.ReadLines(AppPaths.LogFile)); }
        catch (Exception e) { AppPaths.Log("Hunt encounters (encounter bot): reading the log: " + e.Message); }
        SafeFile.WriteAllText(FilePath, string.Concat(lines.Select(l => l + "\n")));
        if (lines.Count > 0) AppPaths.Log($"Hunt encounters (encounter bot): {lines.Count} taken over from the log.");
    }

    /// <summary>"time,game id" for every adventure (Max Lair) or encounter (other modes) a log shows.</summary>
    internal static List<string> ImportLog(IEnumerable<string> log)
    {
        var result = new List<string>();
        string? game = null;
        var lair = false;
        foreach (var line in log)
        {
            if (!line.Contains("  Encounter bot: ", StringComparison.Ordinal)) continue;
            if (StartLine.Match(line) is { Success: true } s)
            {
                var title = s.Groups[3].Value;
                game = GameCatalog.All.FirstOrDefault(g => g.Title == title)?.Id;
                lair = s.Groups[2].Value.StartsWith("Max Lair", StringComparison.Ordinal);
                continue;
            }
            if (game == null) continue;
            var m = lair ? AdventureLine.Match(line) : EncounterLine.Match(line);
            if (m.Success) result.Add($"{m.Groups[1].Value},{game}");
        }
        return result;
    }
}

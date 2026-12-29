using System.Diagnostics;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Pokémon Automation's Computer Control ("SerialPrograms", pokemonautomation.github.io): ready-made, tested programs for
/// every Switch Pokémon game - shiny hunts, egg hatching, raids, auto-saving - that work on an UNMODDED Switch through a
/// microcontroller (ESP32-S3, Pico W, ...) as the controller and a capture card as the eyes, or on a modded one through
/// sys-botbase. ShinyForge doesn't copy or bundle any of it (their programs are for personal, non-profit use; other uses need
/// their Discord admins' OK): the user unzips it, ShinyForge finds it, starts it, and links the right program list per game.
/// </summary>
public static class PokemonAutomation
{
    public const string Site = "https://pokemonautomation.github.io/";
    public const string Releases = "https://github.com/PokemonAutomation/ComputerControl/releases/latest";
    public const string SetupGuide = Site + "SetupGuide/index.html";
    private const string Launcher = "SerialPrograms-Windows.cmd";

    /// <summary>Its program list for this game (or the general Switch programs).</summary>
    public static string ProgramsUrl(Game game) => Site + "Programs/index.html#" + (game.Id switch
    {
        "sw_home" => "pokemon-home",
        "sw_lgp" or "sw_lge" => "pokemon-lets-go-pikachueevee-lgpe",
        "sw_sword" or "sw_shield" => "pokemon-swordshield",
        "sw_bd" or "sw_sp" => "pokemon-brilliant-diamondshining-pearl",
        "sw_pla" => "pokemon-legends-arceus",
        "sw_scarlet" or "sw_violet" => "pokemon-scarlet-and-violet",
        "sw_za" => "pokemon-legends-z-a",
        "sw_frlg_fr" or "sw_frlg_lg" => "pokemon-firered-and-leafgreen-nintendo-switch",
        _ => "general-nintendo-switch-programs",
    });

    /// <summary>What its programs do for this game, for the question before it's started.</summary>
    public static string ProgramsSummary(Game game) =>
        game.AutomationOnly ? "Box Sorter, Box Sorter Living Dex, Page Swap" : "shiny hunts, eggs, raids, saving...";

    /// <summary>
    /// SerialPrograms-Windows.cmd: the path in Settings, the Backup Tools folder, or the NEWEST "PA-SerialPrograms-*" folder in
    /// Downloads, Desktop or Documents (up to two folders deep - an update is unzipped next to the old one). Windows only
    /// (the Mac version is an app the user opens).
    /// </summary>
    public static string? Find()
    {
        if (!OsInfo.IsWindows) return null;
        var set = AppSettings.Current.PokemonAutomationPath;
        if (File.Exists(set)) return set;
        if (AppPaths.FindInBackupTools(Launcher) is { } b) return b;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[] { Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                       Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) }
            .Where(Directory.Exists)
            .SelectMany(SafeDirs).Where(d => Path.GetFileName(d).StartsWith("PA-SerialPrograms", StringComparison.OrdinalIgnoreCase))
            .SelectMany(d => new[] { d }.Concat(SafeDirs(d)))
            .Select(d => Path.Combine(d, Launcher)).Where(File.Exists)
            .OrderByDescending(f => VersionOf(f) ?? new Version(0, 0)).FirstOrDefault();
    }

    /// <summary>Its version, from the unzipped folder's name ("PA-SerialPrograms-Windows-x64-0.71.6-20261029" → 0.71.6).</summary>
    public static Version? VersionOf(string launcher)
    {
        for (var dir = Path.GetDirectoryName(launcher); dir != null; dir = Path.GetDirectoryName(dir))
            if (Path.GetFileName(dir).StartsWith("PA-SerialPrograms", StringComparison.OrdinalIgnoreCase))
                return System.Text.RegularExpressions.Regex.Match(Path.GetFileName(dir), @"\d+\.\d+\.\d+") is { Success: true } m ? Version.Parse(m.Value) : null;
        return null;
    }

    /// <summary>
    /// The newest controller firmware for this chip in Pokémon Automation's own Firmware folder. The number in the file's name
    /// ("PABotBase2-ESP32-S3-2026102500.bin") is the version the board reports.
    /// </summary>
    public static (string Version, string File)? NewestFirmware(string chip, string? launcher)
    {
        if (chip.Length == 0 || launcher == null) return null;
        try
        {
            return Directory.EnumerateFiles(Path.Combine(Path.GetDirectoryName(launcher)!, "Firmware"))
                .Select(f => (File: f, M: System.Text.RegularExpressions.Regex.Match(Path.GetFileName(f), @"^PABotBase2-(.+)-(\d{10})\.(bin|uf2)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                .Where(x => x.M.Success && x.M.Groups[1].Value.Equals(chip, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.M.Groups[2].Value, StringComparer.Ordinal)
                .Select(x => ((string, string)?)(x.M.Groups[2].Value, x.File)).FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// A file next to its launcher that says "keep this copy": a self-built or patched Pokémon Automation that the official
    /// release would undo. Then ShinyForge doesn't offer its update.
    /// </summary>
    public const string KeepFile = "ShinyForge-keep-this-version.txt";

    /// <summary>Does this copy (its launcher) carry <see cref="KeepFile"/>?</summary>
    public static bool IsKept(string launcher) =>
        Path.GetDirectoryName(launcher) is { } dir && File.Exists(Path.Combine(dir, KeepFile));

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.GetDirectories(dir); } catch { return Array.Empty<string>(); }
    }

    // ------------------------------------------------------------------ which game it hunts now (for the Hunts page)

    /// <summary>Its programs' names start with the game ("PokemonBDSP:EggHatcher") - the ShinyForge games each one is for.</summary>
    private static readonly (string Prefix, string[] Games)[] ProgramGames =
    {
        ("PokemonBDSP", new[] { "sw_bd", "sw_sp" }), ("PokemonSwSh", new[] { "sw_sword", "sw_shield" }),
        ("PokemonSV", new[] { "sw_scarlet", "sw_violet" }), ("PokemonLA", new[] { "sw_pla" }), ("PokemonLZA", new[] { "sw_za" }),
        ("PokemonLGPE", new[] { "sw_lgp", "sw_lge" }), ("PokemonFRLG", new[] { "sw_frlg_fr", "sw_frlg_lg" }),
    };

    private static (DateTime At, Game? Game) _hunting;

    /// <summary>
    /// The game a Pokémon Automation program is running for right now, or null: its log (next to the running SerialPrograms.exe)
    /// says "Starting Program: PokemonBDSP:EggHatcher" and "Program State: RUNNING" until the program stops. Of a pair (Brilliant
    /// Diamond / Shining Pearl) it's the one whose page started Pokémon Automation, else the first. Checked at most every 3 s.
    /// </summary>
    public static Game? RunningGame()
    {
        if (!OsInfo.IsWindows) return null;
        if ((DateTime.Now - _hunting.At).TotalSeconds < 3) return _hunting.Game;
        Game? found = null;
        try { found = ReadRunningGame(); } catch { }
        _hunting = (DateTime.Now, found);
        return found;
    }

    private static Game? ReadRunningGame()
    {
        foreach (var proc in Process.GetProcessesByName("SerialPrograms"))
        {
            using var owned = proc;   // let go of its handle right away
            string? exe;
            try { exe = proc.MainModule?.FileName; } catch { continue; }
            if (exe == null) continue;
            if (PaRuns.LogFor(exe) is not { } log) continue;
            if (ProgramRunning(log) is { } program && GameFor(program) is { } g) return g;
        }
        return null;
    }

    /// <summary>The program running per a log's last lines ("PokemonBDSP:EggHatcher"), or null when it's stopped.</summary>
    public static string? ProgramRunning(string log)
    {
        if (!File.Exists(log)) return null;
        string tail;
        using (var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            fs.Seek(Math.Max(0, fs.Length - 512 * 1024), SeekOrigin.Begin);
            tail = new StreamReader(fs).ReadToEnd();
        }
        var state = tail.LastIndexOf("Program State: ", StringComparison.Ordinal);
        // a long run (an egg loop for hours) wrote its state and start far back: the run tracker that follows the whole log knows it
        if (state < 0) return ProgramAt(DateTime.Now);
        if (!tail.AsSpan(state + 15).StartsWith("RUNNING")) return null;
        var start = tail.LastIndexOf("Starting Program: ", StringComparison.Ordinal);
        // a long run (an egg loop for hours) has its start far back: the run tracker that follows the whole log knows it
        if (start < 0) return ProgramAt(DateTime.Now);
        var end = tail.IndexOfAny(new[] { '<', '\r', '\n' }, start + 18);
        return tail[(start + 18)..(end < 0 ? tail.Length : end)].Trim();
    }

    /// <summary>
    /// The newest shiny a running Pokémon Automation program reported, or null: every program logs its notification events
    /// ("EventNotification(Shiny Hatch): ..." / "(Shiny Encounter)" / "(Shiny Found)"...) whether or not notifications are
    /// switched on, so a label with "Shiny" in it (not "Non-Shiny") is a shiny found. The game comes from the "Starting
    /// Program:" line before it. Checked at most every 3 s.
    /// </summary>
    public static (DateTime At, Game Game, string What)? LastShiny()
    {
        if (!OsInfo.IsWindows) return null;
        if ((DateTime.Now - _shiny.At).TotalSeconds < 3) return _shiny.Found;
        (DateTime, Game, string)? found = null;
        try
        {
            foreach (var proc in Process.GetProcessesByName("SerialPrograms"))
            {
                using var owned = proc;   // let go of its handle right away
                string? exe;
                try { exe = proc.MainModule?.FileName; } catch { continue; }
                if (exe == null) continue;
                if (PaRuns.LogFor(exe) is not { } log) continue;
                string tail;
                using (var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.Seek(Math.Max(0, fs.Length - 512 * 1024), SeekOrigin.Begin);
                    tail = new StreamReader(fs).ReadToEnd();
                }
                if (ShinyIn(tail, ProgramAt) is { } s && GameFor(s.Program) is { } g && (found == null || s.At > found.Value.Item1)) found = (s.At, g, s.What);
            }
        }
        catch { }
        _shiny = (DateTime.Now, found);
        return found;
    }

    private static (DateTime At, (DateTime, Game, string)? Found) _shiny;

    private static readonly System.Text.RegularExpressions.Regex ShinyLine = new(
        @"^[A-Z]?(?<t>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\S* - \[[^\]]*\]: EventNotification\((?<l>[^)]*)\)",   // 0.71.6 lines start with the date, others with a level letter
        System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>The last shiny notification event in a piece of a Pokémon Automation log: when, its label and the program.</summary>
    public static (DateTime At, string What, string Program)? ShinyIn(string log, Func<DateTime, string?>? programAt = null)
    {
        (DateTime, string, string)? last = null;
        foreach (System.Text.RegularExpressions.Match m in ShinyLine.Matches(log))
        {
            var label = m.Groups["l"].Value;
            if (label.IndexOf("shiny", StringComparison.OrdinalIgnoreCase) < 0) continue;
            var flat = label.Replace("-", "").Replace(" ", "");
            if (flat.Contains("nonshiny", StringComparison.OrdinalIgnoreCase) || flat.Contains("notshiny", StringComparison.OrdinalIgnoreCase)) continue;
            if (!DateTime.TryParse(m.Groups["t"].Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at)) continue;
            var start = log.LastIndexOf("Starting Program: ", m.Index, StringComparison.Ordinal);
            if (start < 0)
            {
                // the run started before this piece of the log: the run tracker says which program it was
                if (programAt?.Invoke(at) is { } program) last = (at, label, program);
                continue;
            }
            var end = log.IndexOfAny(new[] { '<', '\r', '\n' }, start + 18);
            last = (at, label, log[(start + 18)..(end < 0 ? log.Length : end)].Trim());
        }
        return last;
    }

    /// <summary>The program Pokémon Automation was running at a time (from the run tracker, which reads the whole log), or null.</summary>
    public static string? ProgramAt(DateTime at) =>
        PaRuns.All().LastOrDefault(r => r.Started <= at && (r.Ended == null || r.Ended >= at))?.Program;

    /// <summary>The ShinyForge game a program is for ("PokemonSV:..." → Scarlet or Violet), or null (HOME, Switch system programs...).</summary>
    public static Game? GameFor(string program)
    {
        var prefix = program.Split(':')[0];
        var ids = ProgramGames.FirstOrDefault(x => x.Prefix.Equals(prefix, StringComparison.OrdinalIgnoreCase)).Games;
        if (ids == null) return null;
        var last = AppSettings.Current.LastHuntGames.TryGetValue("pa", out var l) ? l : null;
        var id = ids.Contains(last) ? last! : ids[0];
        return GameCatalog.All.FirstOrDefault(g => g.Id == id);
    }

    /// <summary>Starts Computer Control for a game (remembered: of a pair of games, the Hunts page names this one).</summary>
    public static bool Launch(Game game)
    {
        var s = AppSettings.Current;
        s.LastHuntGames["pa"] = game.Id;
        s.Save();
        return Launch();
    }

    /// <summary>Starts Computer Control (its own launcher, in its own folder). False when it isn't found.</summary>
    public static bool Launch()
    {
        var cmd = Find();
        if (cmd == null) return false;
        Process.Start(new ProcessStartInfo(cmd) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(cmd)! });
        AppPaths.Log("Pokémon Automation started: " + cmd);
        return true;
    }

    /// <summary>
    /// Windows: does its launcher carry the "downloaded from the internet" mark (Mark of the Web, a Zone.Identifier stream)?
    /// Then Windows asks "The publisher could not be verified" every time it's started.
    /// </summary>
    public static bool IsBlocked() => OsInfo.IsWindows && Find() is { } cmd && File.Exists(cmd + ":Zone.Identifier");

    /// <summary>
    /// Removes that mark from every file in Pokémon Automation's folder (what Windows' Properties → Unblock does). Only after
    /// the user agreed. Returns how many files were unblocked.
    /// </summary>
    public static int Unblock()
    {
        if (Find() is not { } cmd) return 0;
        var n = 0;
        foreach (var f in Directory.EnumerateFiles(Path.GetDirectoryName(cmd)!, "*", SearchOption.AllDirectories))
            try
            {
                if (!File.Exists(f + ":Zone.Identifier")) continue;
                File.Delete(f + ":Zone.Identifier");
                n++;
            }
            catch (Exception e) { AppPaths.Log($"Unblock {f}: {e.Message}"); }
        AppPaths.Log($"Pokémon Automation: removed the downloaded-from-the-internet mark from {n} file(s)");
        return n;
    }

    /// <summary>Opens one of its web pages in the default browser (Windows, macOS, Linux).</summary>
    public static void Open(string url) => OsInfo.Open(url);
}

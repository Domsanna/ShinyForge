using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using PKHeX.Core;
using ShinyForge.Core;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace ShinyForge.Services.Emulator;

/// <summary>A ROM the user chose, checked: the game its header says it is.</summary>
public sealed record RomCheck(string Path, string? GameId, string Message)
{
    public bool Ok => GameId != null;
}

/// <summary>A save the user chose, checked: PKHeX reads it, and it belongs to the game (or it's blank: a new game).</summary>
public sealed record SaveCheck(string Path, bool Ok, string Message, SaveFile? Save = null);

/// <summary>What happened to the save when the emulator closed.</summary>
public sealed record PlayResult(bool SaveChanged, string Message);

/// <summary>
/// ShinyForge's emulator for the RetroAchievements games: RetroArch (libretro, GPL-3) - the emulator RetroAchievements itself
/// recommends - with one core per console: Gambatte (Game Boy / Color), mGBA (Game Boy Advance) and melonDS DS (DS, no BIOS
/// needed). ShinyForge downloads them from libretro's own server the first time, keeps them in its Tools folder, and plays
/// the user's ROM with the user's save (every core reads and writes "&lt;ROM name&gt;.srm", the console's bare save memory):
/// <list type="bullet">
/// <item>the save is copied into the emulator's save folder before the game starts (a backup of it is kept first), and the
/// game's progress is copied back into the user's own save file when the emulator closes - in that file's own format
/// (a 3DS Virtual Console sav.dat keeps its last 16 bytes, a DeSmuME .dsv its footer, an mGBA .sav its clock; a .srm is bare);</item>
/// <item>RetroArch signs in to RetroAchievements with the account the user signed in with in ShinyForge (a login token,
/// never the password), so achievements unlock on that account, hardcore or not as chosen.</item>
/// </list>
/// Nothing is ever written to the ROM.
/// </summary>
public static class RetroArchService
{
    /// <summary>The RetroArch release ShinyForge installs (libretro's stable builds).</summary>
    public const string Version = "1.22.2";
    public const string ArchiveUrl = "https://buildbot.libretro.com/stable/" + Version + "/windows/x86_64/RetroArch.7z";
    public const long ArchiveSize = 202_509_078;   // about 200 MB
    private const string CoreBase = "https://buildbot.libretro.com/nightly/windows/x86_64/latest/";

    /// <summary>The Game Boy / Game Boy Color save RAM: 32 KB for Red to Crystal.</summary>
    public const int GbSaveSize = 0x8000;

    /// <summary>What ShinyForge's emulator needs to know about a console.</summary>
    public sealed record Console(string Name, string Core, string CoreTitle, int SaveSize, string[] RomExtensions, long MaxRomSize);

    private static readonly Console Gb = new("Game Boy", "gambatte", "Gambatte", GbSaveSize, new[] { ".gb", ".gbc" }, 8L << 20);
    private static readonly Console Gba = new("Game Boy Advance", "mgba", "mGBA", 0x20000, new[] { ".gba" }, 64L << 20);
    private static readonly Console Nds = new("DS", "melondsds", "melonDS DS", 0x80000, new[] { ".nds" }, 1L << 30);

    /// <summary>The console of a game ShinyForge's emulator plays, else null. The save size is the cartridge's: 32 KB (Gen 1-2), 128 KB (Gen 3), 512 KB (Gen 4-5).</summary>
    public static Console? ConsoleOf(Game game) => game.Platform switch
    {
        Platform.GB or Platform.GBC => Gb,
        Platform.GBA when FullDexService.Supports(game) => Gba,
        Platform.NDS when FullDexService.Supports(game) => Nds,
        _ => null,
    };

    private static Console C(Game game) => ConsoleOf(game) ?? throw new NotSupportedException($"ShinyForge's emulator doesn't play Pokémon {game.Title}.");

    public static string Dir => Path.Combine(AppPaths.ToolsDir, "RetroArch");
    public static string WorkDir => Path.Combine(AppPaths.DataDir, "Emulator");

    /// <summary>The games ShinyForge's emulator plays: Red to Crystal, Ruby to LeafGreen, Diamond to White 2.</summary>
    public static bool Supports(Game game) => OsInfo.IsWindows && ConsoleOf(game) != null;

    /// <summary>The libretro core for a game: Gambatte (Game Boy / Color), mGBA (Game Boy Advance), melonDS DS (DS).</summary>
    public static string CoreName(Game game) => C(game).Core;

    /// <summary>The core's own name, for the user ("mGBA").</summary>
    public static string CoreTitle(Game game) => C(game).CoreTitle;

    public static string? Exe => Directory.Exists(Dir) ? Directory.EnumerateFiles(Dir, "retroarch.exe", SearchOption.AllDirectories).FirstOrDefault() : null;

    public static string? CorePath(Game game) =>
        Exe is { } exe ? Path.Combine(Path.GetDirectoryName(exe)!, "cores", CoreName(game) + "_libretro.dll") : null;

    public static bool Installed(Game game) => Exe != null && CorePath(game) is { } c && File.Exists(c);

    private static readonly HttpClient Http = WebClients.Make(TimeSpan.FromMinutes(30), githubJson: false);

    // ================================================================== installing
    /// <summary>Downloads RetroArch (once) and the game's core (once) from libretro's server into the Tools folder.</summary>
    public static async Task InstallAsync(Game game, Action<string> progress, CancellationToken ct = default)
    {
        if (Exe == null)
        {
            var tmp = Path.Combine(AppPaths.ToolsDir, "RetroArch.7z.part");
            // a download finished before (the unpacking was interrupted) isn't fetched again
            if (!File.Exists(tmp) || new FileInfo(tmp).Length != ArchiveSize) await Download(ArchiveUrl, tmp, "RetroArch " + Version, progress, ct);
            progress("Unpacking RetroArch (a minute or two)...");
            var into = Dir + ".unpacking";
            try { if (Directory.Exists(into)) Directory.Delete(into, true); } catch { }
            Directory.CreateDirectory(into);
            await Task.Run(() => ArchiveFactory.WriteToDirectory(tmp, into, new ExtractionOptions { ExtractFullPath = true, Overwrite = true }), ct);
            if (!Directory.EnumerateFiles(into, "retroarch.exe", SearchOption.AllDirectories).Any())
                throw new IOException("The RetroArch download has no retroarch.exe in it.");
            if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
            Directory.Move(into, Dir);
            try { File.Delete(tmp); } catch { }
            AppPaths.Log($"RetroArch {Version} installed in {Dir}");
        }
        var core = CorePath(game)!;
        if (!File.Exists(core))
        {
            var name = CoreName(game) + "_libretro.dll";
            var zip = core + ".zip.part";
            Directory.CreateDirectory(Path.GetDirectoryName(core)!);
            await Download(CoreBase + name + ".zip", zip, $"the {CoreTitle(game)} core", progress, ct);
            using (var z = ZipFile.OpenRead(zip))
            {
                var entry = z.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                            ?? throw new IOException($"The core download has no {name} in it.");
                entry.ExtractToFile(core, overwrite: true);
            }
            File.Delete(zip);
            AppPaths.Log($"RetroArch core installed: {core}");
        }
    }

    private static async Task Download(string url, string file, string what, Action<string> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? 0;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(file);
        var buf = new byte[1 << 16];
        long done = 0;
        var last = DateTime.MinValue;
        int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            done += n;
            if ((DateTime.Now - last).TotalMilliseconds > 400)
            {
                last = DateTime.Now;
                progress(total > 0 ? $"Downloading {what}: {done / 1048576} of {total / 1048576} MB ({done * 100 / total}%)" : $"Downloading {what}: {done / 1048576} MB");
            }
        }
        if (total > 0 && done != total) throw new IOException($"The download of {what} stopped early ({done} of {total} bytes).");
    }

    // ================================================================== checking the files
    /// <summary>Is <paramref name="path"/> a ROM of <paramref name="game"/>? (Its header says which game it is.)</summary>
    public static RomCheck CheckRom(Game game, string path)
    {
        if (!File.Exists(path)) return new(path, null, "That file isn't there any more.");
        var c = C(game);
        if (!IsRomOf(c, path)) return new(path, null, $"That isn't a {c.Name} ROM ({string.Join(" / ", c.RomExtensions)}).");
        var id = c == Gb ? MgbaService.GameIdOfRom(path) : FullDexService.GameIdOfRom(path);
        if (id == null) return new(path, null, $"That ROM isn't a Pokémon {c.Name} game (its header says something else).");
        if (id != game.Id) return new(path, null, $"That's Pokémon {GameCatalog.Get(id).Title}, not Pokémon {game.Title}.");
        return new(path, id, $"Pokémon {game.Title} ✓");
    }

    private static bool IsRomOf(Console c, string path) => c.RomExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The save kind of a PKHeX version: the versions whose saves look the same (a Red save and a Blue save, a Black and a White).</summary>
    private static GameVersion Kind(GameVersion v) => v switch
    {
        GameVersion.RD or GameVersion.BU or GameVersion.GN or GameVersion.RB or GameVersion.RBY => GameVersion.RB,
        GameVersion.GD or GameVersion.SI or GameVersion.GS or GameVersion.GSC => GameVersion.GS,
        GameVersion.R or GameVersion.S or GameVersion.RS or GameVersion.RSE => GameVersion.RS,
        GameVersion.FR or GameVersion.LG or GameVersion.FRLG => GameVersion.FRLG,
        GameVersion.D or GameVersion.P or GameVersion.DP or GameVersion.DPPt => GameVersion.DP,
        GameVersion.HG or GameVersion.SS or GameVersion.HGSS => GameVersion.HGSS,
        GameVersion.B or GameVersion.W or GameVersion.BW => GameVersion.BW,
        GameVersion.B2 or GameVersion.W2 or GameVersion.B2W2 => GameVersion.B2W2,
        _ => v,
    };

    private static string KindName(GameVersion v) => Kind(v) switch
    {
        GameVersion.RB => "Red / Blue", GameVersion.YW => "Yellow", GameVersion.GS => "Gold / Silver", GameVersion.C => "Crystal",
        GameVersion.RS => "Ruby / Sapphire", GameVersion.E => "Emerald", GameVersion.FRLG => "FireRed / LeafGreen",
        GameVersion.DP => "Diamond / Pearl", GameVersion.Pt => "Platinum", GameVersion.HGSS => "HeartGold / SoulSilver",
        GameVersion.BW => "Black / White", GameVersion.B2W2 => "Black 2 / White 2", var k => k.ToString(),
    };

    /// <summary>Is a save of this PKHeX version one <paramref name="game"/> plays? (A Ruby save goes in Sapphire; a Gold save doesn't go in Crystal.)</summary>
    private static bool SameKind(Game game, SaveFile sav) => Kind(game.Versions[0]) == Kind(sav.Version);

    /// <summary>Is <paramref name="path"/> a save of <paramref name="game"/>? A blank save (never saved in the game) is allowed: a new game.</summary>
    public static SaveCheck CheckSave(Game game, string path)
    {
        if (!File.Exists(path)) return new(path, false, "That file isn't there any more.");
        var c = C(game);
        var len = new FileInfo(path).Length;
        if (!SizeFits(c, len)) return new(path, false, $"That isn't a Pokémon {c.Name} save (it's {len:N0} bytes; a Pokémon {game.Title} save is {c.SaveSize / 1024} KB).");
        var data = File.ReadAllBytes(path);
        // an emulator's own extra bytes PKHeX doesn't know (a clock, a footer): the save memory alone is read
        if ((SaveUtil.TryGetSaveFile(data, out var sav) && sav != null) ||
            (data.Length > c.SaveSize && SaveUtil.TryGetSaveFile(data[..c.SaveSize], out sav) && sav != null))
        {
            if (!SameKind(game, sav)) return new(path, false, $"That's a Pokémon {KindName(sav.Version)} save, not Pokémon {game.Title}.");
            var party = sav.PartyCount;
            return new(path, true, $"{sav.OT}'s save ✓  ({sav.PlayedHours}h {sav.PlayedMinutes:00}m, {party} in the party)", sav);
        }
        // a game started but never saved: all one value (0x00 / 0xFF) - the emulator starts a new game in it
        if (data.Take(c.SaveSize).All(b => b == data[0])) return new(path, true, "An empty save - a new game starts in it.");
        return new(path, false, $"PKHeX can't read that save - it isn't a Pokémon {game.Title} save (or it's damaged).");
    }

    /// <summary>A file the size of the console's save memory, or that plus an emulator's footer (a sav.dat's 16 bytes, DeSmuME's 122, mGBA's clock).</summary>
    private static bool SizeFits(Console c, long len) => len >= c.SaveSize && len <= c.SaveSize + 0x100;

    // ================================================================== finding the files
    /// <summary>The game's own "ROM and save" folder (in its ShinyForge Games folder): looked in first, new games start there.</summary>
    public static string RomAndSaveFolder(Game game) => GameFolders.Sub(game, GameFolders.RomAndSave);

    private static readonly string[] SaveExtensions = { ".sav", ".srm", ".dat", ".sa1", ".sav1", ".dsv", ".bak" };

    /// <summary>Folders worth looking in: remembered ones first, then the ROMs / saves folders ShinyForge knows, then the usual places.</summary>
    private static IEnumerable<string> LookIn(IEnumerable<string> remembered, IEnumerable<string> known)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var usual = new[] { Path.Combine(home, "Downloads"), Path.Combine(home, "Documents"), Path.Combine(home, "Desktop"), Path.Combine(home, "OneDrive", "Documents") };
        return remembered.Concat(known).Concat(usual).Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
            .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Files(string dir, int depth, Func<string, bool> want)
    {
        IEnumerable<string> here;
        try { here = Directory.EnumerateFiles(dir).Where(want).ToList(); } catch { yield break; }
        foreach (var f in here) yield return f;
        if (depth <= 0) yield break;
        List<string> subs;
        try { subs = Directory.EnumerateDirectories(dir).Where(d => !Path.GetFileName(d).StartsWith('.')).ToList(); } catch { yield break; }
        foreach (var s in subs) foreach (var f in Files(s, depth - 1, want)) yield return f;
    }

    /// <summary>Every ROM of <paramref name="game"/> in the remembered folders, ShinyForge's ROMs folders and the usual places.</summary>
    public static List<RomCheck> FindRoms(Game game)
    {
        var s = AppSettings.Current;
        var gs = s.For(game.Id);
        var c = C(game);
        var known = MgbaService.RomFolders().Concat(FullDexService.RomFolders()).Append(Path.GetDirectoryName(gs.EmuRomPath) ?? "");
        return LookIn(s.EmuRomFolders.Prepend(RomAndSaveFolder(game)), known)
            .SelectMany(d => Files(d, 3, f => IsRomOf(c, f) && new FileInfo(f).Length <= c.MaxRomSize))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(f => CheckRom(game, f)).Where(r => r.Ok).ToList();
    }

    /// <summary>Every save of <paramref name="game"/>: beside its ROMs, in its game / save folders, the remembered folders and the usual places. Newest first.</summary>
    public static List<SaveCheck> FindSaves(Game game, string? rom)
    {
        var s = AppSettings.Current;
        var gs = s.For(game.Id);
        var known = new[] { GameSaveFolders.For(game), gs.GameFolder, Path.GetDirectoryName(gs.SaveFilePath) ?? "", Path.GetDirectoryName(gs.EmuSavePath) ?? "",
                            Path.GetDirectoryName(rom ?? "") ?? "", Path.Combine(WorkDir, game.Id) }
            .Concat(MgbaService.RomFolders()).Concat(FullDexService.RomFolders()).Append(Path.Combine(FullDexService.SwitchRomSavesDir, game.Id));
        var c = C(game);
        return LookIn(s.EmuSaveFolders.Prepend(RomAndSaveFolder(game)), known)
            .SelectMany(d => Files(d, 3, f => SaveExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()) && !f.Contains(Path.DirectorySeparatorChar + "Backups" + Path.DirectorySeparatorChar)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(f => { try { return SizeFits(c, new FileInfo(f).Length); } catch { return false; } })
            .Select(f => CheckSave(game, f)).Where(c => c.Ok && c.Save != null)
            .OrderByDescending(c => File.GetLastWriteTimeUtc(c.Path)).ToList();
    }

    /// <summary>Remembers the folder a file was found in (most recent first, ten at most).</summary>
    public static void RememberFolder(List<string> list, string file)
    {
        if (Path.GetDirectoryName(file) is not { } dir) return;
        list.RemoveAll(d => d.Equals(dir, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, dir);
        if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
    }

    /// <summary>Where a new game's save goes: "Pokemon &lt;game&gt;.sav" in the game's "ROM and save" folder.</summary>
    public static string NewSaveFile(Game game) => Path.Combine(RomAndSaveFolder(game), $"Pokemon {game.Title}.sav");

    /// <summary>The save file for a new game (no save chosen), made empty when it isn't there yet.</summary>
    public static string NewSavePath(Game game)
    {
        var path = NewSaveFile(game);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) File.WriteAllBytes(path, Enumerable.Repeat((byte)0xFF, C(game).SaveSize).ToArray());
        return path;
    }

    // ================================================================== playing
    /// <summary>The emulator's copy of the save (&lt;ROM name&gt;.srm in the emulator's save folder for this game).</summary>
    private static string SrmFor(Game game, string rom) => Path.Combine(WorkDir, game.Id, "saves", Path.GetFileNameWithoutExtension(rom) + ".srm");

    /// <summary>Keeps a copy of <paramref name="save"/> in the game's emulator Backups folder (the newest 30).</summary>
    public static string Backup(Game game, string save, string why)
    {
        var dir = Path.Combine(WorkDir, game.Id, "Backups");
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{why}_{Path.GetFileName(save)}");
        File.Copy(save, copy, true);
        foreach (var old in new DirectoryInfo(dir).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).Skip(30)) { try { old.Delete(); } catch { } }
        return copy;
    }

    /// <summary>
    /// The settings ShinyForge gives RetroArch on top of its own (--appendconfig): where the save is, and the RetroAchievements
    /// sign-in. Public for the self-test.
    /// </summary>
    public static string AppendConfig(string savesDir, string statesDir, string? raUser, string? raToken, bool hardcore)
    {
        static string Q(string v) => "\"" + v.Replace("\"", "") + "\"";
        var lines = new List<string>
        {
            "savefile_directory = " + Q(savesDir),
            "system_directory = " + Q(Path.Combine(Path.GetDirectoryName(savesDir)!, "system")),   // melonDS DS's firmware settings
            "savestate_directory = " + Q(statesDir),
            "sort_savefiles_enable = \"false\"",
            "sort_savefiles_by_content_enable = \"false\"",
            "savefiles_in_content_dir = \"false\"",
            "autosave_interval = \"10\"",          // the game's save is written to disk every 10 s, not only on exit
            "savestate_auto_load = \"false\"",
            "savestate_auto_save = \"false\"",
            "video_fullscreen = \"false\"",
            "pause_nonactive = \"false\"",
            // controllers: SDL2 knows Xbox, PlayStation, Switch Pro and most other pads; RetroArch's own profiles set them up
            "input_joypad_driver = \"sdl2\"",
            "input_autodetect_enable = \"true\"",
            "input_menu_toggle_gamepad_combo = \"2\"",   // L3 + R3 opens the menu (no keyboard needed to quit)
        };
        if (!string.IsNullOrEmpty(raUser) && !string.IsNullOrEmpty(raToken))
        {
            lines.Add("cheevos_enable = \"true\"");
            lines.Add("cheevos_username = " + Q(raUser));
            lines.Add("cheevos_token = " + Q(raToken));
            lines.Add("cheevos_password = \"\"");
            lines.Add("cheevos_hardcore_mode_enable = " + Q(hardcore ? "true" : "false"));
            lines.Add("cheevos_badges_enable = \"true\"");
            lines.Add("cheevos_richpresence_enable = \"true\"");
            lines.Add("cheevos_unlock_sound_enable = \"true\"");
        }
        else lines.Add("cheevos_enable = \"false\"");
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    /// <summary>
    /// Writes the emulator's save (<paramref name="srm"/>) back into the user's save file in that file's format: the first
    /// save memory (<paramref name="size"/> bytes) replaced, anything after it (a 3DS Virtual Console sav.dat's 16 extra bytes,
    /// a DeSmuME footer) kept. Public for the self-test.
    /// </summary>
    public static void WriteBack(string srm, string userSave, int size = GbSaveSize)
    {
        var fresh = File.ReadAllBytes(srm);
        if (fresh.Length < size) throw new IOException($"The emulator's save is only {fresh.Length} bytes.");
        var old = File.Exists(userSave) ? File.ReadAllBytes(userSave) : Array.Empty<byte>();
        var outBytes = old.Length > size ? old.ToArray() : new byte[size];
        Array.Copy(fresh, outBytes, size);
        var tmp = userSave + ".writing";
        File.WriteAllBytes(tmp, outBytes);
        File.Move(tmp, userSave, overwrite: true);
    }

    /// <summary>Copies the user's save into the emulator's save folder (the bare save memory the core expects). Public for the self-test.</summary>
    public static void PrepareSrm(string userSave, string srm, int size = GbSaveSize)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(srm)!);
        var data = File.ReadAllBytes(userSave);
        File.WriteAllBytes(srm, data.Take(size).ToArray());
    }

    /// <summary>Which save the emulator's copy belongs to, and what both held when they last matched ("&lt;srm&gt;.owner").</summary>
    public static void MarkSynced(string srm, string save) => SafeFile.WriteAllText(srm + ".owner", save + "\n" + Hash(srm) + "\n" + Hash(save));

    /// <summary>The emulator's progress as a file of its own beside a save that something else changed meanwhile.</summary>
    private static string KeepBeside(string srm, string save, int size)
    {
        var other = Path.Combine(Path.GetDirectoryName(save)!, Path.GetFileNameWithoutExtension(save) + $" (emulator {DateTime.Now:yyyy-MM-dd HH-mm-ss})" + Path.GetExtension(save));
        WriteBack(srm, other, size);
        MarkSynced(srm, other);   // it's kept there: the next Play must not copy it over the save
        return other;
    }

    /// <summary>
    /// ShinyForge was closed while the game was still being played: the emulator's copy has progress the user's save hasn't.
    /// Copies it into the save (a backup first) - only for the same save it was made from. Returns what was done, or null.
    /// Public for the self-test.
    /// </summary>
    public static string? RecoverUnsynced(Game game, string srm, string save)
    {
        var owner = srm + ".owner";
        if (!File.Exists(srm) || !File.Exists(owner)) return null;
        var lines = File.ReadAllLines(owner);
        if (lines.Length < 2 || !lines[0].Equals(save, StringComparison.OrdinalIgnoreCase) || lines[1] == Hash(srm)) return null;
        if (CheckSave(game, srm).Save == null) return null;
        // the save went on without the emulator since (played on a console, another emulator): neither progress is overwritten
        if (lines.Length > 2 && File.Exists(save) && lines[2] != Hash(save))
        {
            var beside = KeepBeside(srm, save, C(game).SaveSize);
            AppPaths.Log($"Emulator: {save} changed since a session ShinyForge didn't see end - its progress saved as {beside}");
            return $"Progress from the last time you played is in {Path.GetFileName(beside)} beside your save: your save was changed by something else since, so it was left alone.";
        }
        if (File.Exists(save)) Backup(game, save, "replaced");
        WriteBack(srm, save, C(game).SaveSize);
        MarkSynced(srm, save);
        AppPaths.Log($"Emulator: progress from a session ShinyForge didn't see end was copied into {save}");
        return "Progress from the last time you played (ShinyForge was closed before the emulator) was copied into your save first.";
    }

    private static string Hash(string file) => File.Exists(file) ? Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(file))) : "";

    /// <summary>The emulator running now (one at a time), else null.</summary>
    public static Process? Running { get; private set; }

    /// <summary>The game ShinyForge's emulator plays now and the emulator's copy of its save (written every 10 s), else null.</summary>
    public static (string GameId, string Srm)? Playing => Running is { HasExited: false } ? _session : null;
    private static (string GameId, string Srm)? _session;

    private static (DateTime At, bool Playing) _playing;

    /// <summary>ShinyForge's emulator is open - started from the Play tab now, or still open from before (any RetroArch from
    /// ShinyForge's own folder). Looked up at most every 2 s (the 3DS controller window asks 120 times a second).</summary>
    public static bool IsPlaying()
    {
        if (Running is { HasExited: false }) return true;
        if ((DateTime.Now - _playing.At).TotalSeconds < 2) return _playing.Playing;
        bool found;
        try { found = Process.GetProcessesByName("retroarch").Any(p => { try { return p.MainModule?.FileName.StartsWith(Dir, StringComparison.OrdinalIgnoreCase) == true; } catch { return false; } }); }
        catch { found = false; }
        _playing = (DateTime.Now, found);
        return found;
    }

    /// <summary>Save memory nothing was saved in yet (a game may mark a few bytes of it when it starts).</summary>
    internal static bool IsBlank(string save) => !File.Exists(save) || File.ReadAllBytes(save).Count(b => b is not (0 or 0xFF)) < 16;

    /// <summary>
    /// Plays <paramref name="rom"/> with <paramref name="save"/>: backs the save up, hands it to RetroArch, waits until
    /// RetroArch closes and copies the game's progress back into the save.
    /// </summary>
    public static async Task<PlayResult> PlayAsync(Game game, string rom, string save, Action<string> status, CancellationToken ct = default)
    {
        if (Running is { HasExited: false }) throw new InvalidOperationException("The emulator is already running - close it first.");
        var exe = Exe ?? throw new InvalidOperationException("RetroArch isn't installed yet.");
        var core = CorePath(game)!;
        var s = AppSettings.Current;
        var gameDir = Path.Combine(WorkDir, game.Id);
        var srm = SrmFor(game, rom);
        if (Process.GetProcessesByName("retroarch").Any(p => { try { return p.MainModule?.FileName.StartsWith(Dir, StringComparison.OrdinalIgnoreCase) == true; } catch { return false; } }))
            throw new InvalidOperationException("ShinyForge's emulator is still open (from before) - close it first, then press Play again.");
        if (RecoverUnsynced(game, srm, save) is { } recovered) status(recovered);
        else if (File.Exists(srm) && File.Exists(srm + ".owner") && File.ReadAllLines(srm + ".owner").ElementAtOrDefault(1) != Hash(srm))
            Backup(game, srm, "unsynced-other-save");   // progress of another save that never got back to it: kept, not lost
        Backup(game, save, "before");
        var size = C(game).SaveSize;
        PrepareSrm(save, srm, size);
        var started = Hash(srm);
        MarkSynced(srm, save);
        var saveStamp = File.GetLastWriteTimeUtc(save);
        var cfg = Path.Combine(gameDir, "shinyforge.cfg");
        Directory.CreateDirectory(Path.Combine(gameDir, "states"));   // RetroArch ignores a folder that isn't there
        Directory.CreateDirectory(Path.Combine(gameDir, "system"));
        var signedIn = s.RaEmuToken.Length > 0 && s.RaEmuUser.Length > 0;
        File.WriteAllText(cfg, AppendConfig(Path.GetDirectoryName(srm)!, Path.Combine(gameDir, "states"),
            signedIn ? s.RaEmuUser : null, signedIn ? s.RaEmuToken : null, s.RaHardcore));
        var psi = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false };
        psi.ArgumentList.Add("-L"); psi.ArgumentList.Add(core);
        psi.ArgumentList.Add(rom);
        psi.ArgumentList.Add("--appendconfig"); psi.ArgumentList.Add(cfg);
        AppPaths.Log($"Emulator: Pokémon {game.Title} - RetroArch {Version} + {CoreTitle(game)}, save {save}, RetroAchievements {(signedIn ? $"as {s.RaEmuUser}{(s.RaHardcore ? " (hardcore)" : "")}" : "off")}");
        var p = Process.Start(psi) ?? throw new IOException("RetroArch didn't start.");
        _session = (game.Id, srm);
        Running = p;
        status(signedIn
            ? $"Playing Pokémon {game.Title} - signed in to RetroAchievements as {s.RaEmuUser}{(s.RaHardcore ? " (hardcore)" : "")}. Save in the game as usual; your save file is updated when you close the emulator."
            : $"Playing Pokémon {game.Title} (RetroAchievements is off - sign in to earn achievements). Your save file is updated when you close the emulator.");
        try { await p.WaitForExitAsync(ct); }
        finally { Running = null; }

        if (!File.Exists(srm) || Hash(srm) == started)
            return new(false, "The emulator closed - the game wasn't saved, so your save file is unchanged.");
        var check = CheckSave(game, srm);
        if (!check.Ok || check.Save == null)
        {
            // a new game closed before its first save: the game only marked the empty save memory, nothing is lost or damaged
            if (IsBlank(save) && IsBlank(srm)) return new(false, "The emulator closed - the game wasn't saved yet, so there's no progress to keep.");
            var keep = Backup(game, srm, "unreadable");
            AppPaths.Log($"Emulator: the save after playing isn't readable ({check.Message}) - kept at {keep}, the user's save untouched");
            return new(false, "The game's save after playing isn't one PKHeX can read, so your save file was left as it was. The emulator's copy is kept in: " + keep);
        }
        if (File.Exists(save) && File.GetLastWriteTimeUtc(save) != saveStamp)
        {
            // something else changed the save while the game ran: keep both
            var other = KeepBeside(srm, save, size);
            AppPaths.Log($"Emulator: {save} changed while the game ran - the game's progress saved as {other}");
            return new(true, $"Your save file was changed by something else while you played, so it was left alone - the game's progress is in {Path.GetFileName(other)} beside it.");
        }
        Backup(game, save, "replaced");
        WriteBack(srm, save, size);
        MarkSynced(srm, save);
        AppPaths.Log($"Emulator: progress written back to {save} ({check.Message})");
        return new(true, $"✔ Your save is updated: {Path.GetFileName(save)} - {check.Message.Replace(" ✓", "")}.");
    }
}

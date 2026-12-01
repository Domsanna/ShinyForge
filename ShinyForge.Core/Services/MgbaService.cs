using System.Text;
using System.Text.RegularExpressions;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>A Game Boy / Game Boy Color ROM, the game its header says it is, and the save mGBA keeps beside it.</summary>
public sealed record GbRom(string Rom, string GameId, string SavePath);

/// <summary>
/// mGBA (mgba.io, endrift, MPL-2.0) for the Game Boy and Game Boy Color games - on the Switch as homebrew, on a PC, or
/// anywhere else. mGBA keeps each game's save beside its ROM under the ROM's name ("Pokemon Crystal.gbc" →
/// "Pokemon Crystal.sav"), so ShinyForge finds the ROMs in the ROMs folders, tells the games apart by the ROM header (a
/// Red and a Blue save look the same; their cartridges don't) and reads the save beside each - on this computer, on a
/// Switch SD card in a card reader, or from the Switch over WiFi (FTP, read-only). Nothing is ever written to the ROMs
/// folders or the Switch.
/// </summary>
public static class MgbaService
{
    private static readonly string[] RomExtensions = { ".gb", ".gbc", ".sgb" };
    /// <summary>The biggest Game Boy cartridge is 8 MB; anything larger with a .gb name isn't one.</summary>
    private const long MaxRomSize = 8L * 1024 * 1024;

    /// <summary>Saves read from a Switch over WiFi are copied here, one folder per game ("gbc_crystal").</summary>
    public static string SwitchCopyDir => Path.Combine(AppPaths.DataDir, "mGBA Switch saves");

    private static StringComparer PathComparer => OsInfo.IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The Game Boy and Game Boy Color games (Red to Crystal).</summary>
    public static bool Supports(Game game) => game.Platform is Platform.GB or Platform.GBC;

    public static bool IsRomName(string fileName) => RomExtensions.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    // ------------------------------------------------------------------ which game a ROM is
    /// <summary>
    /// The ShinyForge game a Game Boy ROM header is (0x134: the title, and on Game Boy Color cartridges the game code in
    /// its last 4 letters: AAUE Gold, AAXE Silver, BYTE Crystal), in any language, or null for any other cartridge.
    /// </summary>
    public static string? GameIdOfHeader(ReadOnlySpan<byte> rom)
    {
        if (rom.Length < 0x150) return null;
        var raw = rom.Slice(0x134, 16);
        var sb = new StringBuilder();
        foreach (var b in raw)
        {
            if (b is < 0x20 or > 0x7E) break;
            sb.Append((char)b);
        }
        var title = sb.ToString().ToUpperInvariant();
        if (!title.StartsWith("POKEMON") && !title.StartsWith("PM_")) return null;
        var code = title.Length >= 15 ? title.Substring(11, 4) : "";
        if (title.Contains("CRYSTAL") || code.StartsWith("BYT")) return "gbc_crystal";
        if (title.Contains("_GLD") || title.Contains("GOLD") || code.StartsWith("AAU")) return "gbc_gold";
        if (title.Contains("_SLV") || title.Contains("SILVER") || code.StartsWith("AAX")) return "gbc_silver";
        var word = title.Replace('_', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault() ?? "";
        return word switch
        {
            "RED" or "ROT" or "ROUGE" or "ROJO" or "ROSSO" or "AKA" => "gb_red",
            "GREEN" or "MIDORI" => "gb_green",
            "BLUE" or "BLAU" or "BLEU" or "AZUL" or "BLU" or "AO" => "gb_blue",
            "YELLOW" or "GELB" or "JAUNE" or "AMARILLO" or "GIALLO" or "PIKACHU" => "gb_yellow",
            _ => null,
        };
    }

    /// <summary>The game of a ROM file on disk, from its header; null when it isn't a Pokémon Game Boy game or can't be read.</summary>
    public static string? GameIdOfRom(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < 0x150 || info.Length > MaxRomSize) return null;
            using var s = info.OpenRead();
            var head = new byte[0x150];
            s.ReadExactly(head);
            return GameIdOfHeader(head);
        }
        catch { return null; }
    }

    /// <summary>
    /// The game a save belongs to: the game of the ROM beside it with the same name (mGBA's pairing), or - for a save read
    /// from the Switch - the game folder it was copied into. Null when neither says.
    /// </summary>
    public static string? GameIdOfSave(string savePath)
    {
        var dir = Path.GetDirectoryName(savePath);
        if (dir == null) return null;
        var stem = Path.GetFileNameWithoutExtension(savePath);
        foreach (var ext in RomExtensions)
            foreach (var rom in new[] { Path.Combine(dir, stem + ext), Path.Combine(dir, stem + ext.ToUpperInvariant()) })
                if (File.Exists(rom)) return GameIdOfRom(rom);
        var parent = Path.GetFileName(dir);
        if (Path.GetFullPath(Path.GetDirectoryName(dir) ?? "").Equals(Path.GetFullPath(SwitchCopyDir), OsInfo.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            && GameCatalog.All.Any(g => g.Id == parent && Supports(g)))
            return parent;
        return null;
    }

    // ------------------------------------------------------------------ where the ROMs are
    /// <summary>
    /// The ROMs folders searched on this computer: the one chosen in ShinyForge, FullDex's (one ROMs folder for every
    /// emulator), and on a Switch SD card in a card reader the FullDex ROMs folder, mGBA's own folder and /roms.
    /// </summary>
    public static List<string> RomFolders()
    {
        var list = new List<string>();
        if (AppSettings.Current.MgbaRomsFolder is { Length: > 0 } chosen) list.Add(chosen);
        if (FullDexService.RomsFolder() is { } fd) list.Add(fd);
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); } catch { drives = Array.Empty<DriveInfo>(); }
        foreach (var d in drives)
            try
            {
                if (!d.IsReady || d.DriveType is DriveType.Network or DriveType.CDRom) continue;
                var root = d.RootDirectory.FullName;
                list.Add(Path.Combine(root, "roms"));
                var sw = Path.Combine(root, "switch");
                if (!Directory.Exists(sw)) continue;
                foreach (var app in Directory.EnumerateDirectories(sw))
                {
                    var name = Path.GetFileName(app);
                    if (Regex.IsMatch(name, @"^pokemon-.+-wide$", RegexOptions.IgnoreCase)) list.Add(Path.Combine(app, "roms"));
                    else if (name.StartsWith("mgba", StringComparison.OrdinalIgnoreCase)) { list.Add(app); list.Add(Path.Combine(app, "roms")); }
                }
            }
            catch { }
        return list.Distinct(PathComparer).Where(Directory.Exists).ToList();
    }

    /// <summary>Every Pokémon Game Boy / Game Boy Color ROM in <paramref name="folders"/> (and one folder level below), with its save's path.</summary>
    public static List<GbRom> FindRoms(IEnumerable<string>? folders = null)
    {
        var result = new List<GbRom>();
        var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true };
        foreach (var folder in folders ?? RomFolders())
        {
            List<string> files;
            try { files = Directory.EnumerateFiles(folder, "*", opts).Where(f => IsRomName(f)).ToList(); } catch { continue; }
            foreach (var rom in files)
                if (GameIdOfRom(rom) is { } id)
                    result.Add(new GbRom(rom, id, Path.ChangeExtension(rom, ".sav")));
        }
        return result.GroupBy(r => Path.GetFullPath(r.Rom), PathComparer).Select(g => g.First()).ToList();
    }

    /// <summary>This game's ROMs in the ROMs folders.</summary>
    public static List<GbRom> RomsFor(Game game, IEnumerable<string>? folders = null) => FindRoms(folders).Where(r => r.GameId == game.Id).ToList();

    /// <summary>This game's save files: beside its ROMs, and the ones read from the Switch.</summary>
    private static IEnumerable<string> SaveFilesFor(Game game, IEnumerable<string>? folders, string? copyRoot)
    {
        foreach (var r in RomsFor(game, folders))
            if (File.Exists(r.SavePath)) yield return r.SavePath;
        var copies = Path.Combine(copyRoot ?? SwitchCopyDir, game.Id);
        if (Directory.Exists(copies))
            foreach (var f in Directory.EnumerateFiles(copies, "*.sav")) yield return f;
    }

    /// <summary>This game's mGBA saves PKHeX can read, newest first.</summary>
    public static List<FoundSave> FindSaves(Game game, IEnumerable<string>? folders = null, string? copyRoot = null)
    {
        var found = new List<FoundSave>();
        foreach (var f in SaveFilesFor(game, folders, copyRoot).Distinct(PathComparer))
            try
            {
                if (SaveUtil.TryGetSaveFile(f, out var sav) && sav != null) found.Add(new FoundSave(f, sav));
            }
            catch (Exception e) { AppPaths.Log($"mGBA save {f}: {e.Message}"); }
        return found.OrderByDescending(s => File.GetLastWriteTime(s.Path)).ToList();
    }

    /// <summary>This game's save files PKHeX can't read (a game started but never saved, or not a Pokémon save).</summary>
    public static List<string> FindUnreadSaves(Game game, IEnumerable<string>? folders = null, string? copyRoot = null)
    {
        var result = new List<string>();
        foreach (var f in SaveFilesFor(game, folders, copyRoot).Distinct(PathComparer))
            try { if (!(SaveUtil.TryGetSaveFile(f, out var sav) && sav != null)) result.Add(f); }
            catch { result.Add(f); }
        return result;
    }

    // ------------------------------------------------------------------ the Switch over WiFi
    public sealed record SwitchCopy(int Folders, int Roms, int Saves, List<string> Files);

    /// <summary>
    /// Reads the Game Boy / Game Boy Color saves from a Switch's SD card over FTP (ftpd / Checkpoint's server). The ROMs
    /// folders are FullDex's (/switch/pokemon-*-wide/roms), mGBA's own folder (/switch/mGBA*, and its roms folder) and /roms.
    /// Each ROM with a save beside it is read to learn its game (its header); the saves of <paramref name="game"/> (every
    /// Game Boy game when null) are copied into <see cref="SwitchCopyDir"/>\&lt;game&gt;. Nothing is written to the Switch.
    /// </summary>
    public static SwitchCopy CopyFromSwitch(string host, int port, Game? game, Action<string>? progress = null, string? localRoot = null)
    {
        localRoot ??= SwitchCopyDir;
        using var ftp = ConsoleFtp.Connect(host, port);
        var folders = new List<string> { "/roms" };
        try
        {
            foreach (var e in ftp.List("/switch").Where(e => e.IsDir))
                if (Regex.IsMatch(e.Name, @"^pokemon-.+-wide$", RegexOptions.IgnoreCase)) folders.Add($"/switch/{e.Name}/roms");
                else if (e.Name.StartsWith("mgba", StringComparison.OrdinalIgnoreCase)) { folders.Add($"/switch/{e.Name}"); folders.Add($"/switch/{e.Name}/roms"); }
        }
        catch (FtpException) { }
        var tmp = Path.Combine(Path.GetTempPath(), "ShinyForge-mgba-" + Guid.NewGuid().ToString("N"));
        var files = new List<string>();
        int seen = 0, roms = 0;
        try
        {
            foreach (var remote in folders)
            {
                List<FtpEntry> list;
                try { list = ftp.List(remote); } catch (FtpException) { continue; }
                seen++;
                var names = list.Where(f => !f.IsDir).ToDictionary(f => f.Name, f => f, StringComparer.OrdinalIgnoreCase);
                foreach (var rom in names.Values.Where(f => IsRomName(f.Name) && f.Size is > 0 and <= MaxRomSize))
                {
                    if (!names.TryGetValue(Path.GetFileNameWithoutExtension(rom.Name) + ".sav", out var save)) continue;
                    progress?.Invoke($"Reading {remote}/{rom.Name} from the Switch...");
                    var local = Path.Combine(tmp, rom.Name);
                    ftp.Download($"{remote}/{rom.Name}", local);   // a Game Boy ROM is 1-2 MB; its header says which game it is
                    var id = GameIdOfRom(local);
                    File.Delete(local);
                    if (id == null) continue;
                    roms++;
                    if (game != null && id != game.Id) continue;
                    var target = Path.Combine(localRoot, id, save.Name);
                    progress?.Invoke($"Reading {remote}/{save.Name} from the Switch...");
                    ftp.Download($"{remote}/{save.Name}", target);
                    if (save.ModifiedUtc is { } t) try { File.SetLastWriteTimeUtc(target, t); } catch { }
                    files.Add(target);
                }
            }
        }
        finally { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { } }
        if (seen == 0) throw new IOException("No ROMs folder found on the Switch's SD card (/switch/pokemon-ds-wide/roms, /switch/mGBA..., /roms).");
        return new SwitchCopy(seen, roms, files.Count, files);
    }
}

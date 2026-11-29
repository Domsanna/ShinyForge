using System.Diagnostics;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>A FullDex release: tag, this OS's download, its size and the checksums file.</summary>
public sealed record FullDexRelease(string Tag, string? AppUrl, long AppSize, string? SumsUrl, string PageUrl);

/// <summary>
/// FullDex (mamesj/fulldex): the DS games (Diamond..White 2) and GBA games (Ruby..LeafGreen) in widescreen at 60 fps on
/// melonDS / mGBA, plus Omega Ruby / Alpha Sapphire (beta). ShinyForge installs it (the release's own download, checked
/// against its SHA256SUMS), starts a game straight away ("--game IREO", as FullDex's desktop shortcuts do) and finds the
/// saves it writes - <c>black2.sav</c>, <c>heartgold-fr.sav</c>, <c>rubyde.sav</c>... in its <c>saves</c> folder, on a
/// Switch SD card (<c>/switch/pokemon-ds-wide/saves</c>) or read from the Switch over WiFi - so the Collection Tracker,
/// DexTracker and the Pokémon HOME export use them. FullDex itself is never changed: it updates itself, and ShinyForge
/// only reads its saves (never writes them). No ROMs come with either program.
/// </summary>
public static class FullDexService
{
    public const string Repo = "mamesj/fulldex";
    public const string SumsAsset = "SHA256SUMS.txt";
    /// <summary>Where FullDex keeps its files on a Switch SD card (the all-in-one download).</summary>
    public const string SwitchFolder = "/switch/pokemon-ds-wide";

    private static bool Arm => RuntimeInformation.OSArchitecture == Architecture.Arm64;

    /// <summary>The FullDex download for this OS and processor.</summary>
    public static string AppAsset =>
        OsInfo.IsWindows ? "pokemon-ds-wide-pc-windows-x86_64.zip"
        : OsInfo.IsMac ? (Arm ? "pokemon-ds-wide-pc-macos-arm64.zip" : "pokemon-ds-wide-pc-macos-x86_64.zip")
        : Arm ? "pokemon-ds-wide-pc-linux-aarch64.tar.gz" : "pokemon-ds-wide-pc-linux-x86_64.tar.gz";

    /// <summary>The program inside it ("Pokemon Fulldex.exe"; Linux "pokemon-ds-wide"; macOS an .app bundle).</summary>
    private static string AppFile => OsInfo.IsWindows ? "Pokemon Fulldex.exe" : "pokemon-ds-wide";
    private static readonly string[] ProcessNames = { "Pokemon Fulldex", "pokemon-ds-wide" };

    private static readonly HttpClient Http = WebClients.Make(TimeSpan.FromSeconds(20), githubJson: false);

    public static string AppDir => Path.Combine(AppPaths.ToolsDir, "FullDex");
    /// <summary>Saves read from a Switch over WiFi are copied here (one folder per FullDex folder on the SD card).</summary>
    public static string SwitchCopyDir => Path.Combine(AppPaths.DataDir, "FullDex Switch saves");

    // ------------------------------------------------------------------ games
    /// <summary>ShinyForge game → the game code FullDex's "--game" takes (the English cartridge's, as its list goes by).</summary>
    private static readonly Dictionary<string, string> Codes = new()
    {
        ["nds_black"] = "IRBO", ["nds_white"] = "IRAO", ["nds_black2"] = "IREO", ["nds_white2"] = "IRDO",
        ["nds_heartgold"] = "IPKE", ["nds_soulsilver"] = "IPGE", ["nds_platinum"] = "CPUE",
        ["nds_diamond"] = "ADAE", ["nds_pearl"] = "APAE",
        ["gba_emerald"] = "BPEE", ["gba_firered"] = "BPRE", ["gba_leafgreen"] = "BPGE", ["gba_ruby"] = "AXVE", ["gba_sapphire"] = "AXPE",
    };

    /// <summary>The save name's stem → ShinyForge game (FullDex: "black2.sav", "black2-fr.sav"; GBA "ruby.sav", "rubyde.sav").</summary>
    private static readonly Dictionary<string, string> Stems = new()
    {
        ["black"] = "nds_black", ["white"] = "nds_white", ["black2"] = "nds_black2", ["white2"] = "nds_white2",
        ["heartgold"] = "nds_heartgold", ["soulsilver"] = "nds_soulsilver", ["platinum"] = "nds_platinum",
        ["diamond"] = "nds_diamond", ["pearl"] = "nds_pearl",
        ["emerald"] = "gba_emerald", ["firered"] = "gba_firered", ["leafgreen"] = "gba_leafgreen", ["ruby"] = "gba_ruby", ["sapphire"] = "gba_sapphire",
    };

    private static readonly Regex DsSave = new(@"^(?<stem>black2|white2|black|white|heartgold|soulsilver|platinum|diamond|pearl)(?:-(?<lang>[a-z]{2}))?\.sav$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex GbaSave = new(@"^(?:(?<stem>emerald|firered|leafgreen)|(?<stem>ruby|sapphire)(?<lang>de|fr|es|it|jp)?)\.sav$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The games FullDex plays in widescreen and ShinyForge can find the saves of.</summary>
    public static bool Supports(Game game) => Codes.ContainsKey(game.Id);

    /// <summary>The FullDex "--game" code of a game, or null.</summary>
    public static string? CodeOf(Game game) => Codes.GetValueOrDefault(game.Id);

    /// <summary>
    /// The ShinyForge game a FullDex save file name belongs to ("heartgold-fr.sav" → HeartGold), or null for any other
    /// name (a ROM hack's own save, another emulator's, a backup).
    /// </summary>
    public static string? GameIdOfSave(string fileName)
    {
        var m = DsSave.Match(fileName);
        if (!m.Success) m = GbaSave.Match(fileName);
        return m.Success ? Stems[m.Groups["stem"].Value.ToLowerInvariant()] : null;
    }

    /// <summary>The language a FullDex save name says ("FR" for heartgold-fr.sav, "DE" for rubyde.sav), "" for the English one.</summary>
    public static string LanguageOfSave(string fileName)
    {
        var m = DsSave.Match(fileName);
        if (!m.Success) m = GbaSave.Match(fileName);
        return m.Success && m.Groups["lang"].Success ? m.Groups["lang"].Value.ToUpperInvariant() : "";
    }

    // ------------------------------------------------------------------ where things live
    /// <summary>FullDex's program: the one chosen by hand, else the copy in ShinyForge's Tools (or Backup Tools) folder.</summary>
    public static string? FindApp()
    {
        var chosen = AppSettings.Current.FullDexPath;
        if (!string.IsNullOrWhiteSpace(chosen) && (File.Exists(chosen) || (OsInfo.IsMac && Directory.Exists(chosen)))) return chosen;
        if (OsInfo.IsMac)
        {
            foreach (var root in new[] { AppDir, AppPaths.BackupToolsDir, "/Applications" })
                try
                {
                    if (Directory.Exists(root) && Directory.EnumerateDirectories(root, "*.app", new EnumerationOptions { RecurseSubdirectories = root != "/Applications", MaxRecursionDepth = 3, IgnoreInaccessible = true })
                            .FirstOrDefault(a => Path.GetFileName(a).Contains("fulldex", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(a).Contains("ds-wide", StringComparison.OrdinalIgnoreCase)) is { } app)
                        return app;
                }
                catch { }
            return null;
        }
        try
        {
            if (Directory.Exists(AppDir) && Directory.EnumerateFiles(AppDir, AppFile, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault() is { } exe)
                return exe;
        }
        catch { }
        return AppPaths.FindInBackupTools(AppFile);
    }

    /// <summary>
    /// The folders FullDex keeps its ROMs, saves and settings in: beside the program (Windows, the Linux download), in the
    /// user's data folder (macOS; a Linux AppImage), or both when unsure.
    /// </summary>
    public static List<string> DataDirs(string? app = null)
    {
        app ??= FindApp();
        var dirs = new List<string>();
        if (OsInfo.IsMac)
            dirs.Add(Path.Combine(OsInfo.Home, "Library", "Application Support", "Pokemon DS Widescreen"));
        else if (app != null)
            dirs.Add(Path.GetDirectoryName(app)!);
        if (OsInfo.IsLinux)
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            dirs.Add(Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(OsInfo.Home, ".local", "share") : xdg, "pokemon-ds-wide"));
        }
        return dirs.Distinct(PathComparer).Where(Directory.Exists).ToList();
    }

    private static StringComparer PathComparer => OsInfo.IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>A value from FullDex's settings.cfg ("roms_folder", "saves_folder"), or "".</summary>
    public static string ConfigValue(string dataDir, string key)
    {
        try
        {
            var cfg = Path.Combine(dataDir, "settings.cfg");
            if (!File.Exists(cfg)) return "";
            foreach (var line in File.ReadLines(cfg))
            {
                var eq = line.IndexOf('=');
                if (eq > 0 && line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return line[(eq + 1)..].Trim().Trim('"');
            }
        }
        catch { }
        return "";
    }

    /// <summary>FullDex's ROM folder (its settings' ROM FOLDER, else "roms" beside it), or null when FullDex isn't found.</summary>
    public static string? RomsFolder(string? app = null)
    {
        var dir = DataDirs(app).FirstOrDefault();
        if (dir == null) return null;
        var chosen = ConfigValue(dir, "roms_folder");
        return Directory.Exists(chosen) ? chosen : Path.Combine(dir, "roms");
    }

    /// <summary>
    /// Every folder FullDex saves can be in on this PC: its saves folder (or the SAVES FOLDER chosen in its settings), the
    /// GBA folder inside its ROMs, a Switch SD card in a card reader (/switch/pokemon-ds-wide/saves, and the older
    /// one-game downloads' /switch/pokemon-*-wide) and the copies read from a Switch over WiFi.
    /// </summary>
    public static List<string> SaveFolders(string? app = null)
    {
        var list = new List<string>();
        foreach (var dir in DataDirs(app))
        {
            var chosen = ConfigValue(dir, "saves_folder");
            if (chosen.Length > 0) list.Add(chosen);
            list.Add(Path.Combine(dir, "saves"));
            var roms = ConfigValue(dir, "roms_folder") is { Length: > 0 } r && Directory.Exists(r) ? r : Path.Combine(dir, "roms");
            list.Add(Path.Combine(roms, "saves"));
            foreach (var gba in new[] { "gba", "GBA", "Gba" }) list.Add(Path.Combine(roms, gba, "saves"));
        }
        list.AddRange(SdCardFolders());
        if (Directory.Exists(SwitchCopyDir))
            try { list.AddRange(Directory.EnumerateDirectories(SwitchCopyDir)); } catch { }
        return list.Distinct(PathComparer).Where(Directory.Exists).ToList();
    }

    /// <summary>FullDex folders on a Switch SD card in this PC (any drive): the all-in-one and the older one-game downloads.</summary>
    public static IEnumerable<string> SdCardFolders()
    {
        var result = new List<string>();
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); } catch { return result; }
        foreach (var d in drives)
        {
            try
            {
                if (!d.IsReady || d.DriveType is DriveType.Network or DriveType.CDRom) continue;
                var sw = Path.Combine(d.RootDirectory.FullName, "switch");
                if (!Directory.Exists(sw)) continue;
                foreach (var app in Directory.EnumerateDirectories(sw, "pokemon-*-wide"))
                {
                    result.Add(Path.Combine(app, "saves"));
                    result.Add(app);   // an older download kept the saves beside its ROMs
                }
            }
            catch { }
        }
        return result;
    }

    /// <summary>This game's FullDex saves PKHeX can read, newest first (every language, every place FullDex keeps them).</summary>
    public static List<FoundSave> FindSaves(Game game, IEnumerable<string>? folders = null)
    {
        var found = new List<FoundSave>();
        foreach (var folder in folders ?? SaveFolders())
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(folder, "*.sav").ToList(); } catch { continue; }
            foreach (var f in files)
            {
                if (GameIdOfSave(Path.GetFileName(f)) != game.Id) continue;
                try
                {
                    if (SaveUtil.TryGetSaveFile(f, out var sav) && sav != null) found.Add(new FoundSave(f, sav));
                }
                catch (Exception e) { AppPaths.Log($"FullDex save {f}: {e.Message}"); }
            }
        }
        return found.GroupBy(s => Path.GetFullPath(s.Path), PathComparer).Select(g => g.First())
            .OrderByDescending(s => File.GetLastWriteTime(s.Path)).ToList();
    }

    /// <summary>
    /// This game's FullDex save files that PKHeX can't read - usually a game that was started but never saved in the game
    /// yet (FullDex makes the file at once; the game fills it on its first in-game Save).
    /// </summary>
    public static List<string> FindUnreadSaves(Game game, IEnumerable<string>? folders = null)
    {
        var result = new List<string>();
        foreach (var folder in folders ?? SaveFolders())
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(folder, "*.sav").ToList(); } catch { continue; }
            foreach (var f in files)
                try
                {
                    if (GameIdOfSave(Path.GetFileName(f)) == game.Id && !(SaveUtil.TryGetSaveFile(f, out var sav) && sav != null)) result.Add(f);
                }
                catch { result.Add(f); }
        }
        return result;
    }

    /// <summary>The FullDex version that last ran here, from its game.log ("[launcher] FullDex 1.8.0"), or null.</summary>
    public static string? InstalledVersion(string? app = null)
    {
        foreach (var dir in DataDirs(app))
            foreach (var log in new[] { "game.log", "game-previous.log" })
                try
                {
                    var p = Path.Combine(dir, log);
                    if (!File.Exists(p)) continue;
                    using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs);
                    for (var i = 0; i < 20 && sr.ReadLine() is { } line; i++)
                        if (Regex.Match(line, @"\[launcher\] FullDex (\S+)") is { Success: true } m) return m.Groups[1].Value;
                }
                catch { }
        return null;
    }

    public static bool IsRunning() => ProcessNames.Any(n => { try { return Process.GetProcessesByName(n).Length > 0; } catch { return false; } });

    // ------------------------------------------------------------------ install / start
    public static async Task<FullDexRelease> LatestAsync()
    {
        var j = await Http.GetFromJsonAsync<JsonObject>($"https://api.github.com/repos/{Repo}/releases/latest")
                ?? throw new IOException("GitHub didn't return the FullDex release.");
        JsonObject? Asset(string name) => (j["assets"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(a => a["name"]?.ToString() == name);
        var app = Asset(AppAsset);
        return new FullDexRelease(j["tag_name"]?.ToString() ?? "", app?["browser_download_url"]?.ToString(), app?["size"]?.GetValue<long>() ?? 0,
            Asset(SumsAsset)?["browser_download_url"]?.ToString(), j["html_url"]?.ToString() ?? $"https://github.com/{Repo}/releases/latest");
    }

    /// <summary>
    /// Downloads FullDex's own release for this PC, checks it against the release's SHA256SUMS and unpacks it into
    /// ShinyForge's Tools folder. Only for a first install: FullDex updates itself, and a folder that already holds it
    /// (its ROMs and saves) is never replaced.
    /// </summary>
    public static async Task<string> Install(Action<string> progress)
    {
        if (FindApp() is { } have)
            return $"FullDex is already installed ({have}) - it updates itself when it starts.";
        if (IsRunning()) throw new IOException("FullDex is running - close it first, then try again.");
        if (Directory.Exists(AppDir) && Directory.EnumerateFileSystemEntries(AppDir).Any())
            throw new IOException($"{AppDir} isn't empty but has no FullDex program in it - move what's there (ROMs, saves) somewhere safe, empty it and try again.");
        progress("Looking up the latest FullDex release...");
        var rel = await LatestAsync();
        if (rel.AppUrl == null || rel.SumsUrl == null)
            throw new IOException($"FullDex {rel.Tag} has no {OsInfo.Name} download or checksums - get it from {rel.PageUrl}.");
        var sums = PokeldnService.ParseSums(await Http.GetStringAsync(rel.SumsUrl));
        var expected = sums.GetValueOrDefault(AppAsset) ?? throw new IOException($"FullDex {rel.Tag}'s {SumsAsset} has no checksum for {AppAsset} - nothing was installed.");
        var tmp = Path.Combine(Path.GetTempPath(), "ShinyForge-fulldex-" + rel.Tag);
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        try
        {
            var archive = Path.Combine(tmp, AppAsset);
            await PokeldnService.DownloadVerified(rel.AppUrl, archive, expected, progress, $"FullDex {rel.Tag}");
            progress("Unpacking FullDex...");
            var unpack = Path.Combine(tmp, "app");
            await PokeldnService.Unpack(archive, unpack);
            string top;
            if (OsInfo.IsMac)
            {
                var bundle = Directory.EnumerateDirectories(unpack, "*.app", SearchOption.AllDirectories).FirstOrDefault()
                             ?? throw new IOException("The FullDex download doesn't contain an app.");
                top = Path.GetDirectoryName(bundle)!;
            }
            else
            {
                var exe = Directory.EnumerateFiles(unpack, AppFile, SearchOption.AllDirectories).FirstOrDefault()
                          ?? throw new IOException($"The FullDex download doesn't contain {AppFile}.");
                top = Path.GetDirectoryName(exe)!;
            }
            if (Directory.Exists(AppDir)) Directory.Delete(AppDir, false);   // empty (checked above)
            Directory.CreateDirectory(Path.GetDirectoryName(AppDir)!);
            Directory.Move(top, AppDir);
            Directory.CreateDirectory(Path.Combine(AppDir, "roms"));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        AppSettings.Current.FullDexPath = "";
        AppSettings.Current.Save();
        return $"FullDex {rel.Tag} installed to {AppDir}. Put your own ROMs in its roms folder.";
    }

    /// <summary>Starts FullDex - straight into <paramref name="game"/> when given ("--game IREO"; its list when that ROM isn't there).</summary>
    public static void Launch(Game? game = null)
    {
        var app = FindApp() ?? throw new IOException("FullDex isn't installed yet.");
        var code = game != null ? CodeOf(game) : null;
        if (OsInfo.IsMac)
        {
            var mac = new ProcessStartInfo("open") { UseShellExecute = false };
            mac.ArgumentList.Add(app);
            if (code != null) { mac.ArgumentList.Add("--args"); mac.ArgumentList.Add("--game"); mac.ArgumentList.Add(code); }
            Process.Start(mac);
            return;
        }
        var psi = new ProcessStartInfo(app) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(app)! };
        if (code != null) { psi.ArgumentList.Add("--game"); psi.ArgumentList.Add(code); }
        Process.Start(psi);
    }

    /// <summary>
    /// The ROMs in FullDex's ROM folder that look like this game (by the cartridge's game code in the ROM header: DS at
    /// 0x0C, GBA at 0xAC). Lets the window say "no ROM yet" before FullDex opens on its list.
    /// </summary>
    public static List<string> RomsFor(Game game, string? romsFolder = null)
    {
        var result = new List<string>();
        romsFolder ??= RomsFolder();
        var code = CodeOf(game);
        if (code == null || romsFolder == null || !Directory.Exists(romsFolder)) return result;
        var gba = game.Platform == Platform.GBA;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(romsFolder, gba ? "*.gba" : "*.nds", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive }).ToList(); }
        catch { return result; }
        foreach (var f in files)
            try
            {
                using var s = File.OpenRead(f);
                var head = new byte[0xB0];
                if (s.Read(head, 0, head.Length) < head.Length) continue;
                var at = gba ? 0xAC : 0x0C;
                var c = System.Text.Encoding.ASCII.GetString(head, at, 4);
                if (c[..3] == code[..3]) result.Add(f);   // any language (the 4th letter)
            }
            catch { }
        return result;
    }

    // ------------------------------------------------------------------ the Switch (homebrew FullDex) over WiFi
    public sealed record SwitchCopy(int Folders, int Saves, List<string> Files);

    /// <summary>
    /// Reads FullDex's saves from a Switch's SD card over FTP (ftpd / Checkpoint's server): /switch/pokemon-ds-wide/saves
    /// and the older one-game downloads' /switch/pokemon-*-wide folders. Only the saves of <paramref name="game"/> (every
    /// game FullDex plays when null) are copied, into <see cref="SwitchCopyDir"/>; nothing is written to the Switch.
    /// </summary>
    public static SwitchCopy CopyFromSwitch(string host, int port, Game? game, Action<string>? progress = null, string? localRoot = null)
    {
        localRoot ??= SwitchCopyDir;
        using var ftp = ConsoleFtp.Connect(host, port);
        var folders = new List<string>();
        foreach (var e in ftp.List("/switch"))
            if (e.IsDir && Regex.IsMatch(e.Name, @"^pokemon-.+-wide$", RegexOptions.IgnoreCase))
            {
                folders.Add($"/switch/{e.Name}/saves");
                folders.Add($"/switch/{e.Name}");
            }
        var files = new List<string>();
        var seen = 0;
        foreach (var remote in folders)
        {
            List<FtpEntry> list;
            try { list = ftp.List(remote); } catch (FtpException) { continue; }
            seen++;
            foreach (var f in list.Where(f => !f.IsDir))
            {
                var id = GameIdOfSave(f.Name);
                if (id == null || (game != null && id != game.Id)) continue;
                var app = remote.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];   // "pokemon-ds-wide"
                var local = Path.Combine(localRoot, remote.EndsWith("/saves") ? app : app + " (beside its ROMs)", f.Name);
                progress?.Invoke($"Reading {remote}/{f.Name} from the Switch...");
                ftp.Download($"{remote}/{f.Name}", local);
                if (f.ModifiedUtc is { } t) try { File.SetLastWriteTimeUtc(local, t); } catch { }
                files.Add(local);
            }
        }
        if (seen == 0) throw new IOException($"FullDex isn't on this Switch's SD card (no {SwitchFolder} folder).");
        return new SwitchCopy(seen, files.Count, files);
    }
}

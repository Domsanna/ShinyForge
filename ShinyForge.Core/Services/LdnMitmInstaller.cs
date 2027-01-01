using System.IO.Compression;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Puts ldn_mitm (github.com/spacemeowx2/ldn_mitm, GPL-2.0) on the Switch's SD card over WiFi. Sword / Shield and Brilliant
/// Diamond / Shining Pearl switch the Switch to local wireless (the "L" by the WiFi icon) for Y-Comm, raids and the Union Room,
/// and local wireless takes the home WiFi down - and sys-botbase with it, so the bots lose the Switch. ldn_mitm runs local
/// wireless over the home network instead, so WiFi stays up. Sys-EncounterBot requires it for those games too.
///
/// Each ldn_mitm build only works with the Atmosphère it was built for (a wrong one can stop the Switch from booting), so the
/// installer reads the Atmosphère version from the SD card first (the header of /atmosphere/package3) and takes: the official
/// release for that version from GitHub, or ShinyForge's own build (Assets/Switch/ldn_mitm/&lt;version&gt;, made by
/// tools/build-ldn-mitm.sh) for a newer Atmosphère the official builds don't cover yet. Any other version: not installed.
///
/// ldn_mitm works for every game while it runs, so local wireless with a nearby Switch that doesn't run it stops working (in
/// any game) until it's switched off. Its on/off switch is installed with it: ldn_mitm's own overlay (opened over any game)
/// and Homebrew Menu app, from the same build. An overlay needs an overlay loader and menu: when the SD card has none,
/// nx-ovlloader (github.com/ppkantorski/nx-ovlloader, ISC) and Ultrahand Overlay's menu (github.com/ppkantorski/Ultrahand-Overlay,
/// GPL-2.0) are added; a menu that's there already (Tesla Menu, Ultrahand) is left as it is. Off lasts until the Switch restarts.
/// </summary>
public static class LdnMitmInstaller
{
    public const string ModuleDir = "/atmosphere/contents/4200000000000010";
    private const string ZipPrefix = "atmosphere/contents/4200000000000010/";
    // ldn_mitm's on/off switch: the overlay and the Homebrew Menu app
    private const string OverlayFile = "/switch/.overlays/ldnmitm_config.ovl";
    private const string ConfigAppFile = "/switch/ldnmitm_config/ldnmitm_config.nro";
    // the overlay loader and menu, added when the SD card has none (pinned: these are the versions tested with ldn_mitm's overlay)
    private const string LoaderTag = "v2.0.4", MenuTag = "v2.6.5";
    private const string LoaderExefs = "/atmosphere/contents/420000000007E51A/exefs.nsp";
    private const string MenuFile = "/switch/.overlays/ovlmenu.ovl";

    /// <summary>How to open the overlay menu, for dialogs: Ultrahand's button combo (Tesla Menu's own combo works too).</summary>
    public const string MenuCombo = "ZL + ZR + D-Pad Down";

    /// <summary>Official ldn_mitm releases by the Atmosphère version they were built for (its README's table).</summary>
    private static readonly Dictionary<string, string> Official = new()
    {
        ["1.11.1"] = "v1.25.1", ["1.11.0"] = "v1.25.0", ["1.10.2"] = "v1.24.0", ["1.10.1"] = "v1.23.0",
        ["1.9.3"] = "v1.20.0", ["1.9.2"] = "v1.19.0", ["1.9.1"] = "v1.18.0",
    };

    /// <summary>The games that turn on local wireless (and so need ldn_mitm for a WiFi bot): Sword / Shield, BDSP.</summary>
    public static bool Needed(Game game) => game.Id is "sw_sword" or "sw_shield" or "sw_bd" or "sw_sp";

    /// <summary>Why a Sword / Shield / BDSP bot loses the Switch without ldn_mitm, for dialogs and the bot log.</summary>
    public const string WhyNeeded =
        "Sword / Shield and Brilliant Diamond / Shining Pearl switch the Switch to local wireless (the \"L\" next to the WiFi icon), " +
        "and that takes the home WiFi down - sys-botbase with it, so ShinyForge loses the Switch. ldn_mitm keeps WiFi up by running " +
        "local wireless over your home network (the Sys-EncounterBot guide asks for it too). Install it with the WiFi fix button.";

    /// <summary>
    /// The Atmosphère version in a package3 header ("1.12.2"), or null if it isn't one: magic "PK31", then the version at
    /// 0x38 as bytes (0, micro, minor, major) and Atmosphère's git revision after it.
    /// </summary>
    public static string? AtmosphereVersion(ReadOnlySpan<byte> header) =>
        header.Length >= 0x3C && header[..4].SequenceEqual("PK31"u8) ? $"{header[0x3B]}.{header[0x3A]}.{header[0x39]}" : null;

    /// <summary>Where ldn_mitm for this Atmosphère comes from: "ShinyForge build", "official vX", or null = none fits.</summary>
    public static string? SourceFor(string ams) =>
        File.Exists(Path.Combine(BundledDir(ams), "exefs.nsp")) ? "ShinyForge build" : Official.TryGetValue(ams, out var tag) ? "official " + tag : null;

    public sealed record State(string Atmosphere, bool Installed, string? Source);

    /// <summary>The Atmosphère version on the SD card and whether ldn_mitm is there. Starts the FTP app if needed (no game may be open).</summary>
    public static State Check(string host, int botPort, Action<string>? progress = null)
    {
        var port = FtpPort(host, botPort, progress);
        var ams = ReadAtmosphere(host, port);
        using var ftp = ConsoleFtp.Connect(host, port);
        return new(ams, ftp.Size(ModuleDir + "/exefs.nsp") != null, SourceFor(ams));
    }

    /// <summary>What <see cref="Install"/> did: the Atmosphère version, and whether it added the overlay loader and menu.</summary>
    public sealed record Installed(string Atmosphere, bool AddedMenu);

    /// <summary>
    /// Copies the ldn_mitm that fits the Switch's Atmosphère onto the SD card with its on/off switch (the files there now are
    /// backed up first), adds an overlay loader and menu if there's none, and remembers it in the settings. Takes effect after
    /// the Switch restarts.
    /// </summary>
    public static async Task<Installed> Install(string host, int botPort, Action<string>? progress = null)
    {
        var port = await Task.Run(() => FtpPort(host, botPort, progress));
        var ams = ReadAtmosphere(host, port);
        var files = SourceFor(ams) switch
        {
            null => throw new NotSupportedException($"There's no ldn_mitm for Atmosphère {ams} yet, and a mismatched one can stop the Switch " +
                                                    "from booting - not installed. Use sys-botbase over USB instead (sys-botbase button → Use USB)."),
            "ShinyForge build" => Directory.GetFiles(BundledDir(ams)).ToList(),
            _ => await Download(Official[ams], progress),
        };
        var addedMenu = await Task.Run(async () =>
        {
            using var ftp = ConsoleFtp.Connect(host, port);
            var backup = Path.Combine(AppPaths.DataDir, "Backups", $"ldn_mitm {DateTime.Now:yyyy-MM-dd HH-mm-ss}");
            progress?.Invoke("Backing up the ldn_mitm that's on the SD card now...");
            Backup(ftp, backup);
            progress?.Invoke($"Copying ldn_mitm for Atmosphère {ams} and its on/off switch onto the SD card...");
            ftp.MakeDirs(ModuleDir + "/flags");
            foreach (var f in files) Upload(ftp, f, RemotePath(Path.GetFileName(f)));
            var flag = Path.Combine(Path.GetTempPath(), "shinyforge-boot2.flag");
            File.WriteAllBytes(flag, []);
            try { ftp.Upload(flag, ModuleDir + "/flags/boot2.flag"); }
            finally { File.Delete(flag); }
            // an overlay menu that's there already (with its loader) is the user's: it's kept
            if (ftp.Size(MenuFile) != null && ftp.Size(LoaderExefs) != null) return false;
            var loader = await DownloadZip($"https://github.com/ppkantorski/nx-ovlloader/releases/download/{LoaderTag}/nx-ovlloader.zip",
                                           Path.Combine(AppPaths.ToolsDir, "nx-ovlloader", LoaderTag), $"nx-ovlloader {LoaderTag}", progress);
            var menu = await DownloadZip($"https://github.com/ppkantorski/Ultrahand-Overlay/releases/download/{MenuTag}/sdout.zip",
                                         Path.Combine(AppPaths.ToolsDir, "Ultrahand", MenuTag), $"Ultrahand Overlay {MenuTag}", progress);
            // half of an overlay setup (a menu without its loader, or the other way round) is replaced: kept in the backup first
            foreach (var file in new[] { MenuFile, LoaderExefs }.Where(f => ftp.Size(f) != null))
                ftp.Download(file, Path.Combine(backup, "overlay menu", file.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
            progress?.Invoke("Copying the overlay loader (nx-ovlloader) and menu (Ultrahand) onto the SD card...");
            UploadZip(ftp, loader, _ => true);
            // the menu and its language / theme / sound files - not its updater payload or the system audio patches it also carries
            UploadZip(ftp, menu, n => n == MenuFile[1..] || n.StartsWith("config/ultrahand/", StringComparison.Ordinal)
                                      && !n.StartsWith("config/ultrahand/payloads/", StringComparison.Ordinal));
            return true;
        });
        AppSettings.Current.LdnMitmFor = ams;
        AppSettings.Current.Save();
        AppPaths.Log($"ldn_mitm installed for Atmosphère {ams} ({SourceFor(ams)}){(addedMenu ? $", with nx-ovlloader {LoaderTag} and Ultrahand {MenuTag}" : "")}");
        return new(ams, addedMenu);
    }

    /// <summary>Where a file of an ldn_mitm build goes on the SD card: the sys-module, or its on/off overlay and app.</summary>
    private static string RemotePath(string name) => Path.GetExtension(name) switch
    {
        ".ovl" => OverlayFile,
        ".nro" => ConfigAppFile,
        _ => $"{ModuleDir}/{name}",
    };

    private static void Upload(ConsoleFtp ftp, string local, string remote)
    {
        ftp.MakeDirs(remote[..remote.LastIndexOf('/')]);
        ftp.Upload(local, remote);
    }

    /// <summary>Copies the files of a zip laid out like the SD card (those <paramref name="take"/> picks) onto it.</summary>
    private static void UploadZip(ConsoleFtp ftp, string zip, Func<string, bool> take)
    {
        var temp = Path.Combine(Path.GetTempPath(), "shinyforge-sd-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var z = ZipFile.OpenRead(zip);
            if (z.Entries.Any(e => e.FullName.Contains("..") || Path.IsPathRooted(e.FullName)))
                throw new InvalidDataException($"{Path.GetFileName(zip)} holds files outside its own folders - not copied.");
            foreach (var e in z.Entries.Where(e => !e.FullName.EndsWith('/') && take(e.FullName)))
            {
                var local = Path.Combine(temp, e.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(local)!);
                e.ExtractToFile(local, true);
                Upload(ftp, local, "/" + e.FullName);
            }
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    /// <summary>A release zip, downloaded once into <paramref name="dir"/>.</summary>
    private static async Task<string> DownloadZip(string url, string dir, string what, Action<string>? progress)
    {
        var zip = Path.Combine(dir, Path.GetFileName(url));
        if (File.Exists(zip)) return zip;
        progress?.Invoke($"Downloading {what} from GitHub...");
        Directory.CreateDirectory(dir);
        using var http = WebClients.Make(TimeSpan.FromMinutes(5), githubJson: false);
        await using (var s = await http.GetStreamAsync(url))
        await using (var f = File.Create(zip + ".part")) await s.CopyToAsync(f);
        File.Move(zip + ".part", zip, true);
        return zip;
    }

    private static string BundledDir(string ams) => Path.Combine(AppPaths.AssetsDir, "Switch", "ldn_mitm", ams);

    /// <summary>Reads the package3 header on a connection of its own (<see cref="ConsoleFtp.ReadStart"/> leaves it unusable).</summary>
    private static string ReadAtmosphere(string host, int port)
    {
        using var ftp = ConsoleFtp.Connect(host, port);
        return AtmosphereVersion(ftp.ReadStart("/atmosphere/package3", 0x40))
               ?? throw new IOException("Couldn't read the Atmosphère version from the SD card (/atmosphere/package3) - not installed.");
    }

    /// <summary>
    /// The official release's files, downloaded once into Tools: the sys-module (exefs.nsp, toolbox.json) and its on/off
    /// switch (ldnmitm_config .ovl / .nro).
    /// </summary>
    private static async Task<List<string>> Download(string tag, Action<string>? progress)
    {
        var dir = Path.Combine(AppPaths.ToolsDir, "ldn_mitm", tag);
        var zip = await DownloadZip($"https://github.com/spacemeowx2/ldn_mitm/releases/download/{tag}/ldn_mitm_{tag}.zip", dir, $"ldn_mitm {tag}", progress);
        using var z = ZipFile.OpenRead(zip);
        var list = new List<string>();
        foreach (var entry in new[] { ZipPrefix + "exefs.nsp", ZipPrefix + "toolbox.json", OverlayFile[1..], ConfigAppFile[1..] })
        {
            var e = z.GetEntry(entry) ?? throw new InvalidDataException($"The ldn_mitm {tag} download has no {entry} - not installed.");
            var local = Path.Combine(dir, Path.GetFileName(entry));
            e.ExtractToFile(local, true);
            list.Add(local);
        }
        return list;
    }

    /// <summary>Downloads the ldn_mitm files on the SD card now (the sys-module and its on/off switch) into <paramref name="local"/>.</summary>
    private static void Backup(ConsoleFtp ftp, string local)
    {
        List<FtpEntry> entries;
        try { entries = ftp.List(ModuleDir); }
        catch (FtpException) { entries = []; } // not installed yet
        foreach (var e in entries.Where(e => !e.IsDir))
            ftp.Download($"{ModuleDir}/{e.Name}", Path.Combine(local, e.Name));
        foreach (var file in new[] { OverlayFile, ConfigAppFile }.Where(f => ftp.Size(f) != null))
            ftp.Download(file, Path.Combine(local, Path.GetFileName(file)));
    }

    private static int FtpPort(string host, int botPort, Action<string>? progress) =>
        ConsoleSdService.FindPort(host) ?? ConsoleFtpLauncher.StartFtpApp(host, botPort, progress);
}

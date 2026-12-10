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
/// </summary>
public static class LdnMitmInstaller
{
    public const string ModuleDir = "/atmosphere/contents/4200000000000010";
    private const string ZipPrefix = "atmosphere/contents/4200000000000010/";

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
        "local wireless over your home network (the Sys-EncounterBot guide asks for it too). Install it from the sys-botbase button.";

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

    /// <summary>
    /// Copies the ldn_mitm that fits the Switch's Atmosphère onto the SD card (the files there now are backed up first) and
    /// remembers it in the settings. Takes effect after the Switch restarts. Returns the Atmosphère version.
    /// </summary>
    public static async Task<string> Install(string host, int botPort, Action<string>? progress = null)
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
        await Task.Run(() =>
        {
            using var ftp = ConsoleFtp.Connect(host, port);
            progress?.Invoke("Backing up the ldn_mitm that's on the SD card now...");
            Backup(ftp, Path.Combine(AppPaths.DataDir, "Backups", $"ldn_mitm {DateTime.Now:yyyy-MM-dd HH-mm-ss}"));
            progress?.Invoke($"Copying ldn_mitm for Atmosphère {ams} onto the SD card...");
            ftp.MakeDirs(ModuleDir + "/flags");
            foreach (var f in files) ftp.Upload(f, $"{ModuleDir}/{Path.GetFileName(f)}");
            var flag = Path.Combine(Path.GetTempPath(), "shinyforge-boot2.flag");
            File.WriteAllBytes(flag, []);
            try { ftp.Upload(flag, ModuleDir + "/flags/boot2.flag"); }
            finally { File.Delete(flag); }
        });
        AppSettings.Current.LdnMitmFor = ams;
        AppSettings.Current.Save();
        AppPaths.Log($"ldn_mitm installed for Atmosphère {ams} ({SourceFor(ams)})");
        return ams;
    }

    private static string BundledDir(string ams) => Path.Combine(AppPaths.AssetsDir, "Switch", "ldn_mitm", ams);

    /// <summary>Reads the package3 header on a connection of its own (<see cref="ConsoleFtp.ReadStart"/> leaves it unusable).</summary>
    private static string ReadAtmosphere(string host, int port)
    {
        using var ftp = ConsoleFtp.Connect(host, port);
        return AtmosphereVersion(ftp.ReadStart("/atmosphere/package3", 0x40))
               ?? throw new IOException("Couldn't read the Atmosphère version from the SD card (/atmosphere/package3) - not installed.");
    }

    /// <summary>The official release's sys-module files (exefs.nsp, toolbox.json), downloaded once into Tools.</summary>
    private static async Task<List<string>> Download(string tag, Action<string>? progress)
    {
        var dir = Path.Combine(AppPaths.ToolsDir, "ldn_mitm", tag);
        var zip = Path.Combine(dir, "ldn_mitm.zip");
        if (!File.Exists(zip))
        {
            progress?.Invoke($"Downloading ldn_mitm {tag} from GitHub...");
            Directory.CreateDirectory(dir);
            using var http = WebClients.Make(TimeSpan.FromMinutes(5), githubJson: false);
            await using (var s = await http.GetStreamAsync($"https://github.com/spacemeowx2/ldn_mitm/releases/download/{tag}/ldn_mitm_{tag}.zip"))
            await using (var f = File.Create(zip + ".part")) await s.CopyToAsync(f);
            File.Move(zip + ".part", zip, true);
        }
        using var z = ZipFile.OpenRead(zip);
        var list = new List<string>();
        foreach (var name in new[] { "exefs.nsp", "toolbox.json" })
        {
            var e = z.GetEntry(ZipPrefix + name) ?? throw new InvalidDataException($"The ldn_mitm {tag} download has no {name} - not installed.");
            var local = Path.Combine(dir, name);
            e.ExtractToFile(local, true);
            list.Add(local);
        }
        return list;
    }

    private static void Backup(ConsoleFtp ftp, string local)
    {
        List<FtpEntry> entries;
        try { entries = ftp.List(ModuleDir); }
        catch (FtpException) { return; } // not installed yet
        foreach (var e in entries.Where(e => !e.IsDir))
            ftp.Download($"{ModuleDir}/{e.Name}", Path.Combine(local, e.Name));
    }

    private static int FtpPort(string host, int botPort, Action<string>? progress) =>
        ConsoleSdService.FindPort(host) ?? ConsoleFtpLauncher.StartFtpApp(host, botPort, progress);
}

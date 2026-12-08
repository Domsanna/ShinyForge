using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// The parts the outside programs need besides their own program file: the Python hunter's packages and files, the Visual C++
/// runtime (Pokémon Automation), .NET Framework (SysBot), pokeldn's files and firmware, the 3DS capture board's driver, Windows'
/// text recognition (HOME sorter). Checked at every start and with every update check (<see cref="DependencyService.CheckUpdates"/>),
/// also after a tool was updated. What ShinyForge can repair for this user alone (pip packages, missing hunter files, pokeldn's
/// files) is repaired right away, without asking; the rest - things that need Windows' admin prompt or a download page - is listed
/// with the updates, so the banner, Tools &amp; Updates and "Install all updates" offer it.
/// </summary>
public static class SupportFiles
{
    /// <summary>A missing part. <paramref name="Quiet"/> = repaired without asking (only this user's own files).</summary>
    public sealed record Problem(string Item, string Message, Func<Action<string>, Task<string>>? Fix, bool Quiet);

    /// <summary>The item names this class reports (the banner calls them missing parts, not updates).</summary>
    public static readonly string[] Items =
    {
        "Python hunter packages", "Python hunter files", "Visual C++ runtime", "Pokémon Automation files",
        ".NET Framework (SysBot)", "pokeldn files", "3DS capture driver", "Text recognition (HOME sorter)",
    };

    public static bool IsSupportItem(string item) => Items.Contains(item);

    /// <summary>What the last check found missing (after the quiet repairs).</summary>
    public static List<Problem> Last { get; private set; } = new();

    /// <summary>Quiet repairs that failed this session: not retried silently every hour, they wait for a click instead.</summary>
    private static readonly HashSet<string> QuietFailed = new();
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// Finds the missing parts, repairs the quiet ones, checks again, and returns what's still missing as update rows
    /// (Apply = the repair, or null when only the user can do it). Never throws: a check that fails is logged and skipped.
    /// </summary>
    public static async Task<List<DependencyService.UpdateInfo>> CheckAndRepair()
    {
        await Gate.WaitAsync();
        try
        {
            var found = await Find();
            var repaired = false;
            foreach (var p in found.Where(p => p is { Quiet: true, Fix: not null } && !QuietFailed.Contains(p.Item)))
            {
                try
                {
                    AppPaths.Log($"Support files: {p.Item} - {p.Message} Repairing it...");
                    AppPaths.Log("Support files: " + await p.Fix!(s => AppPaths.Log("Support files: " + s)));
                    repaired = true;
                }
                catch (Exception e)
                {
                    QuietFailed.Add(p.Item);
                    AppPaths.Log($"Support files: couldn't repair {p.Item}: {e.GetBaseException().Message}");
                }
            }
            if (repaired) found = await Find();
            foreach (var p in found.Where(p => p.Quiet && p.Fix != null)) QuietFailed.Add(p.Item);   // still missing after its repair
            Last = found;
            if (found.Count > 0) AppPaths.Log("Support files missing: " + string.Join("; ", found.Select(p => $"{p.Item} ({p.Message})")));
            return found.Select(p => new DependencyService.UpdateInfo(p.Item, p.Message, p.Fix)).ToList();
        }
        catch (Exception e) { AppPaths.Log("Support files check: " + e); return new(); }
        finally { Gate.Release(); }
    }

    /// <summary>Every missing part on this computer, for the tools that are installed (nothing is changed).</summary>
    public static async Task<List<Problem>> Find()
    {
        var list = new List<Problem>();
        async Task Try(string item, Func<Task<Problem?>> check)
        {
            try { if (await check() is { } p) list.Add(p); }
            catch (Exception e) { AppPaths.Log($"Support files: checking {item} failed: {e.GetBaseException().Message}"); }
        }

        await Try("Python hunter files", () => Task.FromResult(CheckHunterFiles()));
        await Try("Python hunter packages", CheckPythonPackages);
        if (OsInfo.IsWindows)
        {
            await Try("Visual C++ runtime", () => Task.FromResult(CheckVcRuntime()));
            await Try("Pokémon Automation files", () => Task.FromResult(CheckPokemonAutomation()));
            await Try(".NET Framework (SysBot)", () => Task.FromResult(CheckNetFramework()));
            await Try("3DS capture driver", () => Task.FromResult(Check3DSDriver()));
            await Try("Text recognition (HOME sorter)", () => Task.FromResult(CheckOcr()));
        }
        await Try("pokeldn files", () => Task.FromResult(CheckPokeldn()));
        return list;
    }

    // ------------------------------------------------------------------ Python hunter
    private static async Task<Problem?> CheckPythonPackages()
    {
        var python = DependencyService.PathOf("Python 3");
        var botDir = AppPaths.FindPythonBotFolder(AppSettings.Current.PythonBotFolder);
        if (python == null || botDir == null) return null;
        var missing = await DependencyService.MissingPythonPackages(python);
        if (missing is not { Count: > 0 }) return null;
        return new("Python hunter packages", $"The Python hunter needs {string.Join(", ", missing)}.", async p =>
        {
            p("Installing the Python hunter's packages (pip)...");
            var result = await DependencyService.InstallPythonPackages(python, botDir);
            var still = await DependencyService.MissingPythonPackages(python);
            if (still is { Count: > 0 }) throw new IOException($"pip couldn't install {string.Join(", ", still)}: {result}");
            return "Python hunter packages installed.";
        }, Quiet: true);
    }

    /// <summary>The hunter's files shipped with ShinyForge (AppDir\PythonBot).</summary>
    public static string BundledBotDir => Path.Combine(AppPaths.AppDir, "PythonBot");

    /// <summary>Files of the bundled hunter the user's bot folder doesn't have (relative paths; caches skipped).</summary>
    public static List<string> MissingBotFiles(string bundled, string botDir)
    {
        if (!Directory.Exists(bundled) || !Directory.Exists(botDir) || SamePath(bundled, botDir)) return new();
        return Directory.EnumerateFiles(bundled, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(bundled, f))
            .Where(rel => !rel.Contains("__pycache__") && !rel.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase))
            .Where(rel => !File.Exists(Path.Combine(botDir, rel)))
            .ToList();
    }

    /// <summary>Copies only the missing files in - never overwrites (the user's config.yaml, calibration and edits stay).</summary>
    public static int CopyMissingBotFiles(string bundled, string botDir)
    {
        var n = 0;
        foreach (var rel in MissingBotFiles(bundled, botDir))
        {
            var target = Path.Combine(botDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(bundled, rel), target, overwrite: false);
            n++;
        }
        return n;
    }

    private static Problem? CheckHunterFiles()
    {
        var configured = AppSettings.Current.PythonBotFolder;
        if (string.IsNullOrWhiteSpace(configured) || !Directory.Exists(configured)) return null;   // not set up: the hunt start says so
        var missing = MissingBotFiles(BundledBotDir, configured);
        if (missing.Count == 0) return null;
        return new("Python hunter files", $"{missing.Count} file(s) of the Python hunter are missing in {configured} ({string.Join(", ", missing.Take(3))}{(missing.Count > 3 ? ", ..." : "")}).",
            p =>
            {
                p("Copying the missing Python hunter files...");
                var n = CopyMissingBotFiles(BundledBotDir, configured);
                return Task.FromResult($"{n} missing Python hunter file(s) restored (existing files were kept).");
            }, Quiet: true);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ Windows runtimes and drivers
    private static object? MachineValue(string key, string name)
    {
        using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key);
        return k?.GetValue(name);
    }

    /// <summary>Visual C++ 2015-2022 x64 runtime - Pokémon Automation's program needs it.</summary>
    public static bool VcRuntimeInstalled() =>
        MachineValue(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64", "Installed") is int i && i == 1
        || MachineValue(@"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\x64", "Installed") is int j && j == 1
        || File.Exists(Path.Combine(Environment.SystemDirectory, "msvcp140.dll")) && File.Exists(Path.Combine(Environment.SystemDirectory, "vcruntime140_1.dll"));

    private static Problem? CheckVcRuntime()
    {
        if (PokemonAutomation.Find() == null || VcRuntimeInstalled()) return null;
        return new("Visual C++ runtime", "Pokémon Automation needs Microsoft's Visual C++ runtime (x64).", async p =>
        {
            var o = await DependencyService.RunWinget("install --id Microsoft.VCRedist.2015+.x64 --exact", p);
            return VcRuntimeInstalled() ? "Visual C++ runtime installed." : "Visual C++ runtime: " + o.Trim().Split('\n').Last().Trim();
        }, Quiet: false);   // Windows asks for admin rights
    }

    private static Problem? CheckPokemonAutomation()
    {
        if (PokemonAutomation.Find() is not { } cmd) return null;
        var dir = Path.GetDirectoryName(cmd)!;
        var missing = new List<string>();
        if (!File.Exists(Path.Combine(dir, "Binaries64", "SerialPrograms.exe"))) missing.Add(@"Binaries64\SerialPrograms.exe");
        var res = Path.Combine(dir, "Resources");
        if (!Directory.Exists(res) || !Directory.EnumerateFileSystemEntries(res).Any()) missing.Add("Resources");
        if (missing.Count == 0) return null;
        return new("Pokémon Automation files", $"Pokémon Automation is missing {string.Join(" and ", missing)} (an antivirus may have removed it, or the zip wasn't fully unpacked).", _ =>
        {
            Browser.Open(PokemonAutomation.Releases);
            return Task.FromResult("Pokémon Automation's download page was opened - unzip it again (not into OneDrive); ShinyForge uses the newest copy.");
        }, Quiet: false);
    }

    private static Problem? CheckNetFramework()
    {
        var sysBot = AppSettings.Current.SysBotPath;
        if (string.IsNullOrWhiteSpace(sysBot) || !File.Exists(sysBot)) return null;
        // SysBot is built for .NET Framework 4.7; 460798 = 4.7
        if (MachineValue(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release") is int r && r >= 460798) return null;
        return new(".NET Framework (SysBot)", "SysBot needs .NET Framework 4.7 or newer.", _ =>
        {
            Browser.Open("https://dotnet.microsoft.com/download/dotnet-framework/net48");
            return Task.FromResult(".NET Framework's download page was opened - install the Runtime, then restart the computer.");
        }, Quiet: false);
    }

    private static Problem? Check3DSDriver()
    {
        var exe = AppSettings.Current.Capture3DSPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return null;
        // 3DS Capture's boards (Loopy / Katsukity n3DSXL) use FTDI's D3XX driver
        using var svc = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\FTDIBUS3");
        if (svc != null) return null;
        return new("3DS capture driver", "3DS Capture needs the capture board's FTDI D3XX driver, which isn't installed.", _ =>
        {
            Browser.Open("https://ftdichip.com/drivers/d3xx-drivers/");
            return Task.FromResult("FTDI's D3XX driver page was opened - install the Windows driver, then plug the 3DS in again.");
        }, Quiet: false);
    }

    private static Problem? CheckOcr()
    {
        if (TextRecognition.Languages().Count > 0) return null;
        return new("Text recognition (HOME sorter)", "Windows has no text-recognition language installed, so the HOME box sorter can't read the screen.", _ =>
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true })?.Dispose();
            return Task.FromResult("Language settings were opened - add a language (e.g. English (United States)) with its optional features.");
        }, Quiet: false);
    }

    // ------------------------------------------------------------------ pokeldn
    private static Problem? CheckPokeldn()
    {
        if (PokeldnService.FindApp() is not { } exe) return null;
        var missing = new List<string>();
        // only the copy ShinyForge installed is checked file by file (a copy the user put elsewhere is theirs)
        if (OsInfo.IsWindows && exe.StartsWith(PokeldnService.AppDir, StringComparison.OrdinalIgnoreCase))
        {
            var internalDir = Path.Combine(Path.GetDirectoryName(exe)!, "_internal");
            if (!Directory.Exists(internalDir) || !Directory.EnumerateFileSystemEntries(internalDir).Any()) missing.Add("its _internal folder");
        }
        if (AppSettings.Current.PokeldnSetupDone && PokeldnService.FindFirmware() == null) missing.Add("the ESP32-S3 firmware file");
        if (missing.Count == 0) return null;
        return new("pokeldn files", $"pokeldn is missing {string.Join(" and ", missing)}.", p => PokeldnService.InstallAppAndFirmware(p), Quiet: true);
    }
}

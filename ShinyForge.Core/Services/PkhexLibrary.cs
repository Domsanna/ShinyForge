using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Keeps the PKHeX library built into ShinyForge (PKHeX.Core.dll next to ShinyForge.exe, used to read saves) in step with the
/// PKHeX the user installs. PKHeX.exe is one packed file, so the matching PKHeX.Core comes from NuGet, where PKHeX publishes it.
/// <list type="number">
/// <item><see cref="Install"/> downloads it and lets a second ShinyForge process (<see cref="RunCheckProcess"/>) prove it works:
///   every method of ShinyForge's own code is compiled against it (a removed or renamed PKHeX method fails there), and every
///   save ShinyForge knows is read with the built-in and the new library - they must agree.</item>
/// <item>Only then is it kept in the data folder; <see cref="ApplyAtStart"/> puts it next to ShinyForge.exe at the next start,
///   before anything loads PKHeX (a loaded DLL can't be replaced). The built-in copy is kept as PKHeX.Core.dll.bundled.</item>
/// <item>If it still fails while ShinyForge runs (a missing PKHeX method or type), the built-in copy comes back at the next
///   start and that version isn't tried again with this ShinyForge build.</item>
/// </list>
/// With <see cref="AppSettings.PkhexNightly"/> on, the same steps use a nightly build of PKHeX's source instead of NuGet's release
/// (<see cref="InstallNightly"/>): built from kwsch/PKHeX's master branch on GitHub's machines by this repository's "PKHeX
/// nightly" workflow and published as the pkhex-nightly pre-release. Turning it off goes back to the built-in library.
/// Nothing here may use a PKHeX type outside <see cref="ReadSaves"/>: <see cref="ApplyAtStart"/> runs before PKHeX is loaded.
/// </summary>
public static class PkhexLibrary
{
    private const string Dll = "PKHeX.Core.dll";
    private const string CheckArg = "--pkhex-check";

    /// <summary>DataDir\PKHeX library: the checked download, what it was checked against, rejected versions.</summary>
    public static string Folder => Path.Combine(AppPaths.DataDir, "PKHeX library");
    private static string Staged => Path.Combine(Folder, Dll);
    private static string StagedFor => Path.Combine(Folder, "checked-for.txt");
    private static string RejectedFile => Path.Combine(Folder, "rejected.txt");
    private static string RollbackFlag => Path.Combine(Folder, "rollback.flag");
    /// <summary>The ShinyForge build the downloaded library was switched in for (<see cref="BuildStamp"/>).</summary>
    private static string ActiveFor => Path.Combine(Folder, "active-for.txt");
    /// <summary>"&lt;commit&gt; &lt;date&gt;" of the nightly the staged library is (absent = a NuGet release).</summary>
    private static string StagedNightly => Path.Combine(Folder, "nightly.txt");
    /// <summary>"&lt;commit&gt; &lt;date&gt;" of the nightly in use next to ShinyForge.exe (absent = none).</summary>
    private static string ActiveNightly => Path.Combine(Folder, "active-nightly.txt");
    private static string AppCopy => Path.Combine(AppPaths.AppDir, Dll);

    public const string NightlyTag = "pkhex-nightly";
    internal static string NightlyBase = $"https://github.com/{AppInfo.Repo}/releases/download/{NightlyTag}/";
    private static string BundledBackup => AppCopy + ".bundled";

    private static readonly HttpClient Http = WebClients.Make(TimeSpan.FromMinutes(5), githubJson: false);
    private static readonly SemaphoreSlim InstallGate = new(1, 1);

    private static void Log(string s) => AppPaths.Log("PKHeX library: " + s);

    /// <summary>"26.12.2.0" → 26.12.2 (NuGet versions have three parts, assembly versions four).</summary>
    public static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    private static Version? VersionOf(string path)
    {
        try { return File.Exists(path) ? Norm(AssemblyName.GetAssemblyName(path).Version!) : null; }
        catch { return null; }
    }

    /// <summary>
    /// Which ShinyForge build a library was checked against: a hash of ShinyForge's own DLLs. A ShinyForge update changes it,
    /// so a kept download is checked again before it's used with the new code.
    /// </summary>
    private static string BuildStamp()
    {
        using var sha = SHA256.Create();
        foreach (var name in new[] { "ShinyForge.Core.dll", "ShinyForge.dll" })
        {
            var p = Path.Combine(AppPaths.AppDir, name);
            if (!File.Exists(p)) continue;
            var b = File.ReadAllBytes(p);
            sha.TransformBlock(b, 0, b.Length, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!);
    }

    private static string Read(string path) { try { return File.Exists(path) ? File.ReadAllText(path).Trim() : ""; } catch { return ""; } }

    /// <summary>This version is downloaded, checked against this ShinyForge build, and waits for the next start.</summary>
    public static bool IsReady(Version v) => Read(StagedNightly).Length == 0 && VersionOf(Staged) == Norm(v) && Read(StagedFor) == BuildStamp();

    /// <summary>This version failed the check (or broke while running) with this ShinyForge build.</summary>
    public static bool IsRejected(Version v) =>
        Read(RejectedFile).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains($"{Norm(v)}|{BuildStamp()}");

    private static bool IsRejected(string key) =>
        Read(RejectedFile).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains($"{key}|{BuildStamp()}");

    private static void Reject(Version v, string why) => Reject(Norm(v).ToString(), why);

    private static void Reject(string key, string why)
    {
        Directory.CreateDirectory(Folder);
        File.AppendAllText(RejectedFile, $"{key}|{BuildStamp()}\n");
        Log($"{key} rejected: {why}");
    }

    private static string NightlyKey(string commit) => "nightly-" + commit;

    private static void Discard()
    {
        foreach (var f in new[] { Staged, StagedFor, ActiveFor, BundledBackup, StagedNightly, ActiveNightly })
            try { File.Delete(f); } catch { }
    }

    // ------------------------------------------------------------------ at start (before PKHeX is loaded)

    /// <summary>
    /// Called first thing by ShinyForge.exe (after the one-copy check): switches to a checked newer library, or back to the
    /// built-in one after a failure. Never throws - a problem here only means ShinyForge keeps the library it has.
    /// </summary>
    public static void ApplyAtStart()
    {
        try
        {
            if (File.Exists(RollbackFlag))
            {
                RollBack(Read(RollbackFlag));
                return;
            }
            var staged = VersionOf(Staged);
            var app = VersionOf(AppCopy);
            var stamp = BuildStamp();
            var active = Read(ActiveNightly);
            if (active.Length > 0 && (!AppSettings.Current.PkhexNightly || Read(ActiveFor) != stamp))
            {
                // the nightly was turned off, or a ShinyForge update brought its own library: back to the built-in one
                if (Read(ActiveFor) == stamp && File.Exists(BundledBackup)) File.Copy(BundledBackup, AppCopy, true);
                Discard();
                Log($"no longer using the PKHeX nightly {Short(active)} - the built-in {VersionOf(AppCopy)} is used.");
                return;
            }
            if (AppSettings.Current.PkhexNightly)
            {
                var night = Read(StagedNightly);
                var builtIn = VersionOf(BundledBackup) ?? app;
                if (night.Length > 0 && night != active && staged != null && builtIn != null && staged >= builtIn && Read(StagedFor) == stamp)
                {
                    if (!File.Exists(BundledBackup)) File.Copy(AppCopy, BundledBackup);
                    File.Copy(Staged, AppCopy, true);
                    File.WriteAllText(ActiveFor, stamp);
                    File.WriteAllText(ActiveNightly, night);
                    Log($"switched to the PKHeX nightly {Short(night)} (the built-in library is {builtIn}).");
                }
                if (Read(ActiveNightly).Length > 0) { WatchForBreakage(); return; }
            }
            if (staged == null || app == null || Read(StagedNightly).Length > 0) return;
            if (staged > app)
            {
                if (Read(StagedFor) != stamp)
                {
                    Log($"{staged} hasn't been checked with this ShinyForge build yet - the next update check does that.");
                    return;
                }
                File.Copy(AppCopy, BundledBackup, true);
                File.Copy(Staged, AppCopy, true);
                File.WriteAllText(ActiveFor, stamp);
                Log($"switched from the built-in {app} to {staged}.");
            }
            else if (Read(ActiveFor) != stamp)
            {
                // a ShinyForge update came with this version (or a newer one) built in: the download and backup aren't needed
                Log($"ShinyForge now has {app} built in - the downloaded {staged} isn't needed any more.");
                Discard();
                return;
            }
            WatchForBreakage();
        }
        catch (Exception e) { Log("couldn't switch libraries: " + e.Message); }
    }

    private static int _flagged;

    /// <summary>While a downloaded library is in use: a PKHeX method or type ShinyForge needs and doesn't find → roll back.</summary>
    private static void WatchForBreakage()
    {
        if (!File.Exists(BundledBackup) || Read(ActiveFor) != BuildStamp()) return;
        if (VersionOf(BundledBackup) == VersionOf(AppCopy) && Read(ActiveNightly).Length == 0) return;
        AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
        {
            if (e.Exception is not (MissingMemberException or TypeLoadException) || !e.Exception.Message.Contains("PKHeX")) return;
            if (Interlocked.Exchange(ref _flagged, 1) == 1) return;
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(RollbackFlag, e.Exception.Message);
                // no warning for the user: the built-in library is put back by itself at the next start
                Log("doesn't work with this ShinyForge: " + e.Exception.Message + " - the built-in one is used again from the next start.");
            }
            catch { /* never throw from here */ }
        };
    }

    private static void RollBack(string why)
    {
        var bad = VersionOf(AppCopy);
        var night = Read(ActiveNightly);
        if (File.Exists(BundledBackup))
            File.Copy(BundledBackup, AppCopy, true);
        if (night.Length > 0) Reject(NightlyKey(night.Split(' ')[0]), why);
        else if (bad != null) Reject(bad, why);
        Discard();
        File.Delete(RollbackFlag);
        Log($"went back to the built-in {VersionOf(AppCopy)}.");
    }

    // ------------------------------------------------------------------ download + check

    /// <summary>
    /// Downloads PKHeX.Core <paramref name="version"/>, checks it in a second process and keeps it for the next start.
    /// Returns the message for the user.
    /// </summary>
    public static async Task<string> Install(Version version, Action<string> progress)
    {
        var v = Norm(version);
        await InstallGate.WaitAsync();
        try
        {
            if (IsReady(v)) return ReadyText(v);
            if (IsRejected(v)) return RejectedText(v);
            Directory.CreateDirectory(Folder);
            var work = Path.Combine(Folder, "checking");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            var dll = Path.Combine(work, Dll);

            if (VersionOf(Staged) == v && Read(StagedNightly).Length == 0)
                File.Copy(Staged, dll, true); // downloaded before, only the ShinyForge build changed: check again
            else
            {
                progress($"Downloading PKHeX.Core {v} from NuGet...");
                var bytes = await Http.GetByteArrayAsync($"https://api.nuget.org/v3-flatcontainer/pkhex.core/{v}/pkhex.core.{v}.nupkg");
                using var zip = new ZipArchive(new MemoryStream(bytes));
                // the library built for the newest .NET this ShinyForge runs on
                var entry = zip.Entries
                    .Select(e => (e, m: Regex.Match(e.FullName, @"^lib/net(\d+)\.\d+/PKHeX\.Core\.dll$", RegexOptions.IgnoreCase)))
                    .Where(x => x.m.Success && int.Parse(x.m.Groups[1].Value) <= Environment.Version.Major)
                    .OrderByDescending(x => int.Parse(x.m.Groups[1].Value)).Select(x => x.e).FirstOrDefault()
                    ?? throw new IOException($"PKHeX.Core {v} has no library for .NET {Environment.Version.Major}.");
                entry.ExtractToFile(dll, true);
            }
            var name = AssemblyName.GetAssemblyName(dll);
            if (name.Name != "PKHeX.Core" || Norm(name.Version!) != v)
                throw new IOException($"The download isn't PKHeX.Core {v} ({name.Name} {name.Version}).");

            progress($"Checking that ShinyForge works with PKHeX.Core {v} (about a minute)...");
            var problem = await RunCheck(dll);
            if (problem != null)
            {
                Reject(v, problem);
                Directory.Delete(work, true);
                return RejectedText(v) + Environment.NewLine + problem;
            }
            File.Copy(dll, Staged, true);
            File.WriteAllText(StagedFor, BuildStamp());
            try { File.Delete(StagedNightly); } catch { }
            Directory.Delete(work, true);
            Log($"{v} passed the check and is used from the next start.");
            return ReadyText(v);
        }
        finally { InstallGate.Release(); }
    }

    /// <summary>"86d58ed (12 Dec 2026)" from "&lt;commit&gt; &lt;date&gt;".</summary>
    private static string Short(string night)
    {
        var p = night.Split(' ', 2);
        var c = p[0].Length > 7 ? p[0][..7] : p[0];
        return p.Length > 1 && DateTime.TryParse(p[1], out var d) ? $"{c} ({d.ToLocalTime():d MMM yyyy})" : c;
    }

    /// <summary>For the settings window: which nightly is in use or waiting, empty when none.</summary>
    public static string NightlyStatus()
    {
        var active = Read(ActiveNightly);
        var staged = Read(StagedNightly);
        if (staged.Length > 0 && staged != active && Read(StagedFor) == BuildStamp())
            return $"Nightly {Short(staged)} is downloaded and checked - used from the next start.";
        return active.Length > 0 ? $"In use: PKHeX nightly {Short(active)}." : "";
    }

    /// <summary>
    /// Downloads the newest PKHeX nightly (the pkhex-nightly pre-release of ShinyForge's repository), checks it in a second process
    /// like a release and keeps it for the next start. Returns the message for the user.
    /// </summary>
    public static async Task<string> InstallNightly(Action<string> progress)
    {
        await InstallGate.WaitAsync();
        try
        {
            var info = System.Text.Json.Nodes.JsonNode.Parse(await Http.GetStringAsync(NightlyBase + "nightly.json"))
                       ?? throw new IOException("The nightly's description is empty.");
            var commit = info["commit"]?.GetValue<string>() ?? "";
            var date = info["date"]?.GetValue<string>() ?? "";
            var sha = info["sha256"]?.GetValue<string>() ?? "";
            if (!Regex.IsMatch(commit, "^[0-9a-f]{40}$") || !Regex.IsMatch(sha, "^[0-9a-fA-F]{64}$"))
                throw new IOException("The nightly's description can't be read.");
            var night = $"{commit} {date}";
            var stamp = BuildStamp();
            if (Read(ActiveNightly) == night && Read(ActiveFor) == stamp) return $"PKHeX nightly {Short(night)} is in use (the newest).";
            if (Read(StagedNightly) == night && Read(StagedFor) == stamp) return $"PKHeX nightly {Short(night)} is downloaded and checked - ShinyForge switches to it the next time it starts.";
            if (IsRejected(NightlyKey(commit))) return $"PKHeX nightly {Short(night)} doesn't work with this ShinyForge, so it isn't used. The next nightly is tried by itself.";

            progress($"Downloading the PKHeX nightly {Short(night)}...");
            var bytes = await Http.GetByteArrayAsync(NightlyBase + Dll);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The nightly download is damaged (its checksum doesn't match).");
            Directory.CreateDirectory(Folder);
            var work = Path.Combine(Folder, "checking");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            var dll = Path.Combine(work, Dll);
            await File.WriteAllBytesAsync(dll, bytes);
            var name = AssemblyName.GetAssemblyName(dll);
            var builtIn = VersionOf(BundledBackup) ?? VersionOf(AppCopy);
            if (name.Name != "PKHeX.Core") throw new IOException($"The nightly download isn't PKHeX.Core ({name.Name}).");
            if (builtIn != null && Norm(name.Version!) < builtIn)
            {
                Directory.Delete(work, true);
                return $"The PKHeX nightly ({Norm(name.Version!)}) is older than the library built into ShinyForge ({builtIn}), so the built-in one is kept.";
            }

            progress($"Checking that ShinyForge works with the PKHeX nightly {Short(night)} (about a minute)...");
            var problem = await RunCheck(dll);
            if (problem != null)
            {
                Reject(NightlyKey(commit), problem);
                Directory.Delete(work, true);
                return $"PKHeX nightly {Short(night)} doesn't work with this ShinyForge, so it isn't used: {problem}";
            }
            File.Copy(dll, Staged, true);
            File.WriteAllText(StagedFor, stamp);
            File.WriteAllText(StagedNightly, night);
            Directory.Delete(work, true);
            Log($"nightly {Short(night)} passed the check and is used from the next start.");
            return $"PKHeX nightly {Short(night)} is downloaded and checked - ShinyForge switches to it the next time it starts.";
        }
        finally { InstallGate.Release(); }
    }

    public static string ReadyText(Version v) => $"PKHeX library {Norm(v)} is downloaded and checked - ShinyForge switches to it the next time it starts.";
    public static string RejectedText(Version v) =>
        $"PKHeX library {Norm(v)} doesn't work with this ShinyForge version yet, so the built-in one is kept. A ShinyForge update will bring it.";

    /// <summary>Runs the check in a second ShinyForge process (without precompiled code, so every PKHeX call is looked up). Null = fine.</summary>
    private static async Task<string?> RunCheck(string dll)
    {
        var exe = Path.Combine(AppPaths.AppDir, "ShinyForge.exe");
        if (!File.Exists(exe)) exe = Environment.ProcessPath!;
        var result = Path.Combine(Path.GetDirectoryName(dll)!, "result.txt");
        var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add(CheckArg);
        psi.ArgumentList.Add(dll);
        psi.ArgumentList.Add(result);
        psi.Environment["DOTNET_ReadyToRun"] = "0";
        using var p = System.Diagnostics.Process.Start(psi) ?? throw new IOException("The check couldn't start.");
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } return "the check took longer than 10 minutes"; }
        var text = Read(result);
        return p.ExitCode == 0 && text == "OK" ? null : text.Length > 0 ? text : $"the check stopped (exit code {p.ExitCode})";
    }

    // ------------------------------------------------------------------ the check (second process)

    /// <summary>The process was started to check a library (ShinyForge.exe / SelfTest hand their arguments here first).</summary>
    public static bool IsCheckRun(string[] args) => args.Length >= 3 && args[0] == CheckArg;

    public static int RunCheckProcess(string[] args)
    {
        string? problem;
        try { problem = Check(args[1]); }
        catch (Exception e) { problem = "the check itself failed: " + e.GetBaseException().Message; }
        try { File.WriteAllText(args[2], problem ?? "OK"); } catch { }
        return problem == null ? 0 : 1;
    }

    /// <summary>Loads ShinyForge's own code a second time, bound to the new library, and tries it. Null = fine.</summary>
    private static string? Check(string dll)
    {
        var ctx = new CheckContext(dll);
        var problems = new List<string>();
        Assembly? core = null;
        foreach (var name in new[] { "ShinyForge.Core", "ShinyForge" })
        {
            if (ctx.Own(name) is not { } asm) continue;
            if (name == "ShinyForge.Core") core = asm;
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException e)
            {
                problems.AddRange(e.LoaderExceptions.OfType<Exception>().Select(x => x.Message));
                types = e.Types.OfType<Type>().ToArray();
            }
            const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            foreach (var t in types.Where(t => !t.ContainsGenericParameters))
            {
                IEnumerable<MethodBase> methods;
                try { methods = t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)).ToList(); }
                catch (Exception e) { problems.Add($"{t.FullName}: {e.Message}"); continue; }
                foreach (var m in methods)
                {
                    if (m.IsAbstract || m.ContainsGenericParameters || (m.Attributes & MethodAttributes.PinvokeImpl) != 0
                        || (m.MethodImplementationFlags & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0)
                        continue;
                    try { RuntimeHelpers.PrepareMethod(m.MethodHandle); }
                    catch (Exception e) when (e is MissingMemberException or TypeLoadException or BadImageFormatException or FileLoadException or FileNotFoundException)
                    {
                        problems.Add($"{t.FullName}.{m.Name}: {e.Message}");
                    }
                    catch { /* something else, not about PKHeX */ }
                }
            }
        }
        if (problems.Count > 0)
            return $"{problems.Count} part(s) of ShinyForge don't fit it, e.g. {string.Join("; ", problems.Distinct().Take(3))}";
        if (core == null) return "ShinyForge.Core.dll wasn't found next to the program.";

        // the saves ShinyForge knows must read the same with both libraries
        var saves = KnownSaves();
        var before = ReadSaves(saves);
        var after = (string[])core.GetType(typeof(PkhexLibrary).FullName!)!.GetMethod(nameof(ReadSaves))!.Invoke(null, new object[] { saves })!;
        var differ = saves.Select((f, i) => (f, i)).Where(x => before[x.i].StartsWith("ok") && after[x.i] != before[x.i])
            .Select(x => $"{Path.GetFileName(x.f)}: {before[x.i]} with the built-in library, {after[x.i]} with the new one").ToList();
        if (differ.Count > 0)
            return $"{differ.Count} save(s) read differently, e.g. {string.Join("; ", differ.Take(3))}";
        Log($"check passed: {saves.Length} save(s) read the same.");
        return null;
    }

    /// <summary>The saves chosen for games and the ones in ShinyForge's Saves folder (at most 60).</summary>
    private static string[] KnownSaves()
    {
        var files = AppSettings.Current.Games.Values.Select(g => g.SaveFilePath).Where(File.Exists).ToList();
        try
        {
            foreach (var dir in GameCatalog.All.Select(g => CheckpointService.GameFolder(g)).Append(AppPaths.SavesDir).Where(Directory.Exists))
                files.AddRange(Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                    .Where(f => new FileInfo(f) is { Length: >= 0x2000 and <= 16 * 1024 * 1024 } fi
                                && fi.Extension.ToLowerInvariant() is not (".png" or ".jpg" or ".txt" or ".json" or ".zip" or ".dll" or ".exe")));
        }
        catch { }
        return files.Distinct(StringComparer.OrdinalIgnoreCase).Take(60).ToArray();
    }

    /// <summary>What each save holds, read with whichever PKHeX library this copy of ShinyForge.Core is bound to.</summary>
    public static string[] ReadSaves(string[] files) => files.Select(f =>
    {
        try
        {
            if (!PKHeX.Core.SaveUtil.TryGetSaveFile(f, out var sav) || sav == null) return "not a save";
            return $"ok {sav.Version} {sav.OT} party {SaveService.Party(sav).Count()} boxes {SaveService.Boxes(sav).Count()}";
        }
        catch (Exception e) { return "error " + e.GetType().Name; }
    }).ToArray();

    /// <summary>ShinyForge's own DLLs and the new PKHeX.Core, loaded a second time; everything else is shared.</summary>
    private sealed class CheckContext(string pkhex) : AssemblyLoadContext("PKHeX library check")
    {
        private readonly Dictionary<string, Assembly> _loaded = new();

        public Assembly? Own(string name)
        {
            if (_loaded.TryGetValue(name, out var a)) return a;
            var path = name == "PKHeX.Core" ? pkhex : Path.Combine(AppPaths.AppDir, name + ".dll");
            if (!File.Exists(path)) return null;
            return _loaded[name] = LoadFromAssemblyPath(path);
        }

        protected override Assembly? Load(AssemblyName name) =>
            name.Name is "PKHeX.Core" or "ShinyForge.Core" or "ShinyForge" ? Own(name.Name) : null;
    }
}

using Avalonia;
using Avalonia.Threading;
using ShinyForge.Core;

namespace ShinyForge;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // a second ShinyForge started only to check a newer PKHeX library (no window)
        if (Services.PkhexLibrary.IsCheckRun(args)) return Services.PkhexLibrary.RunCheckProcess(args);

        var i = Array.IndexOf(args, "--screenshot");
        if (i >= 0 && i + 1 < args.Length) UI.App.ScreenshotDir = args[i + 1];

        // One ShinyForge per data folder: starting it again brings the open window forward instead of a second copy (two copies
        // ran two web servers, health monitors and update checks and fought over the console). The installed and a portable
        // copy have different data folders, so they can still run side by side. The screenshot self-test doesn't count.
        var key = "ShinyForge-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(AppPaths.DataDir.ToLowerInvariant())))[..16];
        using var single = UI.App.ScreenshotDir == null ? SingleInstance.TryClaim(key) : null;
        if (UI.App.ScreenshotDir == null && single == null)
        {
            SingleInstance.WakeOther(key);
            return 0;
        }
        // a checked newer PKHeX library is switched on now, before anything loads PKHeX (only the copy that owns the data folder)
        if (single != null) Services.PkhexLibrary.ApplyAtStart();
        single?.OnWake(() => Dispatcher.UIThread.Post(() => UI.App.MainWindow?.BringForward()));

        Services.SwitchGameLauncher.ChooseUser = UI.SwitchUserPrompt.Ask; // "Who is using the software?" -> ask which user
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<UI.App>().UsePlatformDetect().LogToTrace();
}

/// <summary>
/// "Only one ShinyForge": a named mutex + wake-up event on Windows, a lock file + a wake-up file watched by the open copy on
/// macOS / Linux (named kernel objects aren't shared between processes there).
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex? _mutex;
    private readonly EventWaitHandle? _wake;
    private readonly FileStream? _lock;
    private FileSystemWatcher? _watcher;

    private SingleInstance(Mutex? mutex, EventWaitHandle? wake, FileStream? lockFile)
    {
        _mutex = mutex; _wake = wake; _lock = lockFile;
    }

    private static string LockDir => AppPaths.DataDir;

    /// <summary>This copy is the only one (keep the result alive while running), or null when another copy runs.</summary>
    public static SingleInstance? TryClaim(string key)
    {
        if (OperatingSystem.IsWindows())
        {
            var m = new Mutex(true, @"Local\" + key, out var first);
            if (!first) { m.Dispose(); return null; }
            return new SingleInstance(m, new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + key + "-show"), null);
        }
        try
        {
            Directory.CreateDirectory(LockDir);
            var f = new FileStream(Path.Combine(LockDir, ".running.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new SingleInstance(null, null, f);
        }
        catch (IOException) { return null; }
    }

    /// <summary>Asks the running copy to show its window.</summary>
    public static void WakeOther(string key)
    {
        try
        {
            if (OperatingSystem.IsWindows()) { using var e = EventWaitHandle.OpenExisting(@"Local\" + key + "-show"); e.Set(); }
            else File.WriteAllText(Path.Combine(LockDir, ".show"), DateTime.UtcNow.ToString("O"));
        }
        catch { }
    }

    /// <summary>Runs <paramref name="show"/> whenever another start asks this copy to come forward.</summary>
    public void OnWake(Action show)
    {
        if (_wake != null)
            ThreadPool.RegisterWaitForSingleObject(_wake, (_, _) => show(), null, Timeout.Infinite, false);
        else
        {
            _watcher = new FileSystemWatcher(LockDir, ".show") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName, EnableRaisingEvents = true };
            _watcher.Changed += (_, _) => show();
            _watcher.Created += (_, _) => show();
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _wake?.Dispose();
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        _lock?.Dispose();
    }
}

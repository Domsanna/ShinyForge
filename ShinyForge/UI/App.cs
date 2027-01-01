using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Themes.Fluent;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>The Avalonia application: the same background services as the Windows version, then the main window.</summary>
public sealed class App : Application
{
    public static MainWindow? MainWindow { get; private set; }
    public static WindowIcon? Icon { get; private set; }
    /// <summary>--screenshot DIR: draws every page and window to PNG files and exits (used by the self-test).</summary>
    public static string? ScreenshotDir { get; set; }

    public override void Initialize()
    {
        // the standard controls (boxes, lists, check boxes, scroll bars) take ShinyForge's colours and corners
        Styles.Add(new FluentTheme
        {
            Palettes =
            {
                [Avalonia.Styling.ThemeVariant.Dark] = new ColorPaletteResources
                {
                    Accent = Skin.Accent, RegionColor = Skin.Bg, AltHigh = Skin.Bg, BaseHigh = Skin.Text,
                    ChromeMediumLow = Skin.Panel, ChromeMedium = Skin.PanelHi, ChromeHigh = Skin.Border,
                },
            },
        });
        Resources["ControlCornerRadius"] = new CornerRadius(6);
        Resources["OverlayCornerRadius"] = new CornerRadius(8);
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        try { Icon = new WindowIcon(Path.Combine(AppPaths.AssetsDir, "ShinyForge.png")); } catch { }
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            AppPaths.Log("Background error: " + e.Exception);
            HealthMonitor.Report("Program", HealthState.Warning, "A background task failed: " + e.Exception.GetBaseException().Message, e.Exception.ToString());
        };
        // An error in a window's code must not close ShinyForge (a hunt or recording may be running): it's logged, shown in the
        // health panel and in a message, and the window carries on.
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            AppPaths.Log("Unhandled (window): " + e.Exception);
            HealthMonitor.Report("Program", HealthState.Error, "Unexpected error: " + e.Exception.Message, e.Exception.ToString());
            if (ScreenshotDir == null) _ = UI.Dialogs.Info(null, e.Exception.Message, "ShinyForge - unexpected error");
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            AppPaths.Log("Unhandled: " + e.ExceptionObject);
            HealthMonitor.Report("Program", HealthState.Error, "Unexpected error: " + ((e.ExceptionObject as Exception)?.Message ?? "unknown"), e.ExceptionObject?.ToString());
        };
        ErrorDoctor.TrimLogAtStart();
        AppPaths.Log($"ShinyForge {AppInfo.Display} started on {OsInfo.Name} (portable={AppPaths.IsPortable})");
        AppPaths.EnsureBackupToolsDir();
        GameSaveFolders.EnsureAll();
        HealthMonitor.RegisterBuiltIns();
        HealthMonitor.Register("cpu", CpuMonitor.Check);
        CpuMonitor.Start();
        if (PcOptimizer.Allowed && !PcOptimizer.ShouldAsk) VideoEncoder.Warm();   // the remembered result; a new check asks first (MainWindow)
        if (ScreenshotDir == null) HealthMonitor.Start();
        NotifyService.Attach();
        PowerGuard.BusyReason = () =>
            RecordingService.Running().Count > 0 ? "a recording"
            : RunningParts.FindRegistered().FirstOrDefault() is { } part ? part   // 3DS hunts, SOS chains, trades, the HOME sorter...
            : EncounterBotService.IsRunning ? "the encounter bot"
            : HuntService.IsPythonHuntRunning() ? "the Python hunter"
            : HuntService.SysBotProcesses().Count > 0 ? "SysBot.exe"
            : TurboService.Describe();
        PowerGuard.Start();
        if (ScreenshotDir == null)
        {
            WebServer.Apply();                                // stream overlay / phone remote (if turned on)
            Services.HomeSorter.ConsoleKeepAwake.Apply();     // keep the Switch / Switch 2 awake (if turned on)
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            MainWindow = new MainWindow();
            desktop.MainWindow = MainWindow;
            desktop.Exit += (_, _) =>
            {
                WebServer.Stop();
                HealthMonitor.Stop();
            };
            if (ScreenshotDir != null) _ = Screenshots.Run(ScreenshotDir, desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }

    public static Bitmap? LoadBitmap(string path)
    {
        try { return File.Exists(path) ? new Bitmap(path) : null; } catch { return null; }
    }
}

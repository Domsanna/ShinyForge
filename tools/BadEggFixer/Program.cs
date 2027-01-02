using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace BadEggFixer;

internal static class Program
{
    /// <summary>A save file can be dropped on the .exe. "--screenshot picture.png" after it draws the window to a file and closes.</summary>
    [STAThread]
    public static int Main(string[] args) => AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme
        {
            Palettes =
            {
                [ThemeVariant.Dark] = new ColorPaletteResources
                {
                    Accent = Look.Accent, RegionColor = Look.Bg, AltHigh = Look.Bg, BaseHigh = Look.Text,
                    ChromeMediumLow = Look.Panel, ChromeMedium = Look.PanelHi, ChromeHigh = Look.Border,
                },
            },
        });
        Resources["ControlCornerRadius"] = new CornerRadius(6);
        Resources["OverlayCornerRadius"] = new CornerRadius(8);
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            var shot = Array.IndexOf(args, "--screenshot");
            desktop.MainWindow = new MainWindow(args.FirstOrDefault(File.Exists), shot >= 0 && shot + 1 < args.Length ? args[shot + 1] : null);
        }
        base.OnFrameworkInitializationCompleted();
    }
}

/// <summary>ShinyForge's colours.</summary>
internal static class Look
{
    public static readonly Color Bg = Color.FromRgb(15, 15, 21), Panel = Color.FromRgb(23, 23, 32), PanelHi = Color.FromRgb(32, 32, 44),
        Border = Color.FromRgb(44, 44, 60), Accent = Color.FromRgb(124, 82, 245), Text = Color.FromRgb(236, 236, 244), Muted = Color.FromRgb(160, 160, 182),
        Good = Color.FromRgb(46, 184, 128), Warn = Color.FromRgb(234, 170, 46), Bad = Color.FromRgb(232, 96, 96);

    public static TextBlock Label(string text, double size = 13, Color? color = null, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(color ?? Text),
    };

    public static Border Box(Control child, Color? edge = null) => new()
    {
        Background = new SolidColorBrush(Panel), BorderBrush = new SolidColorBrush(edge ?? Border), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12), Child = child,
    };
}

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.UI;

/// <summary>
/// "Set up Streamlabs scenes": makes one Streamlabs scene per console (Game Boy … Switch 2) with the game fitted into the
/// console frame. Streamlabs Desktop has to be open; the Switch capture devices are chosen here. (Streamlabs is Windows-only.)
/// </summary>
public sealed class StreamlabsSetupWindow : Window
{
    private const string Skip = "(skip - no capture device for this Switch)";
    private readonly LogView _log = Skin.LogBox(120);

    public StreamlabsSetupWindow(IReadOnlyList<string> videoDevices)
    {
        Title = "ShinyForge - Streamlabs console scenes";
        Icon = App.Icon;
        Width = 660; SizeToContent = SizeToContent.Height;
        CanResize = false;
        Background = Skin.B(Skin.Panel);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var devices = new List<string> { Skip };
        devices.AddRange(videoDevices);
        var (guess1, guess2) = StreamlabsService.GuessDevices(videoDevices);
        var sw1 = Skin.Combo(devices, guess1 != null && devices.Contains(guess1) ? guess1 : Skip, 600);
        var sw2 = Skin.Combo(devices, guess2 != null && devices.Contains(guess2) ? guess2 : Skip, 600);
        var go = new FancyButton("Create scenes", Skin.GlyphCheck, Skin.Accent);
        var close = new FancyButton("Close", "", Skin.PanelHi);
        close.Click += (_, _) => Close();
        go.Click += async (_, _) =>
        {
            if (!await EnsureStreamlabsOpen()) return;
            var d1 = sw1.SelectedItem as string is { } a && a != Skip ? a : null;
            var d2 = sw2.SelectedItem as string is { } b && b != Skip ? b : null;
            go.IsEnabled = false;
            _log.Clear();
            _log.Append("Working...");
            try
            {
                // the console pictures come from ShinyForge's GitHub page when this computer doesn't have them yet
                var got = await FramesDownloadService.EnsureAsync(s => Dialogs.Ui(() => _log.Append(s)));
                _log.Append("Setting up the scenes and checking every window fits...");
                var report = await Task.Run(() => { using var sl = StreamlabsService.Connect(); return sl.SetUpAndVerify(d1, d2); });
                if (got != null) report.Insert(0, got);
                foreach (var line in report) _log.Append(line);
                _log.Append("Done - the scenes are in Streamlabs now.");
                AppPaths.Log("Streamlabs scenes: " + string.Join(" | ", report));
            }
            catch (Exception ex) { _log.Append("Couldn't set up the scenes: " + ex.Message); AppPaths.Log("Streamlabs scenes failed: " + ex); }
            finally { go.IsEnabled = true; }
        };
        Content = new StackPanel
        {
            Margin = new Thickness(22, 18), Spacing = 6,
            Children =
            {
                Skin.H2("Create the console scenes in Streamlabs"),
                Skin.Small("Game Boy, Game Boy Color, Game Boy Advance, Nintendo DS, 3DS, Switch 1 and Switch 2 - each with the game fitted into the " +
                           "console picture. Scenes that already exist are updated, not duplicated, and the capture sources you already have are reused. " +
                           "Afterwards every window is checked to fit its frame."),
                Skin.T("Switch 1 capture device", 13), sw1,
                Skin.T("Switch 2 capture device", 13), sw2,
                Skin.Small("A Switch scene that already shows a capture card keeps it."),
                _log,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Children = { go, close } },
            },
        };
        if (!ConsoleFrames.AllPresent)
            _log.Append($"Some console pictures aren't in {ConsoleFrames.Folder} yet - \"Create scenes\" downloads them from ShinyForge's GitHub page first.");
    }

    /// <summary>Streamlabs must be running for its API; offers to start it and waits until it answers.</summary>
    private async Task<bool> EnsureStreamlabsOpen()
    {
        if (StreamlabsService.IsOpen) return true;
        var exe = DependencyService.PathOf("Streamlabs Desktop");
        if (exe == null) { _log.Append("Streamlabs Desktop isn't installed (Tools & Updates can install it)."); return false; }
        if (!await Dialogs.YesNo(this, "Streamlabs Desktop isn't open. Start it now?", "Streamlabs")) return false;
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe)! });
        _log.Append("Starting Streamlabs Desktop...");
        for (var i = 0; i < 90 && !StreamlabsService.IsOpen; i++) await Task.Delay(1000);
        if (!StreamlabsService.IsOpen) { _log.Append("Streamlabs didn't start in time - open it and try again."); return false; }
        await Task.Delay(5000); // let it load the scene collection
        return true;
    }
}

/// <summary>
/// Play the 3DS from the computer through Luma3DS's InputRedirection: click the buttons or use the keyboard, click the touch
/// screen area to tap it. Closing the window gives the buttons back to the 3DS.
/// </summary>
public sealed class ThreeDSControllerWindow : Window
{
    private readonly InputRedirection _ctl;
    private readonly TextBlock _status = Skin.Small("");
    private readonly HashSet<Key> _down = new();
    // keyboard -> 3DS button (letters chosen like most emulators: X = A, Z = B, S = X, A = Y)
    private static readonly Dictionary<Key, string> KeyMap = new()
    {
        [Key.X] = "A", [Key.Z] = "B", [Key.S] = "X", [Key.A] = "Y", [Key.Q] = "L", [Key.E] = "R",
        [Key.D1] = "ZL", [Key.D3] = "ZR", [Key.Enter] = "START", [Key.Back] = "SELECT",
        [Key.Up] = "DPADUP", [Key.Down] = "DPADDOWN", [Key.Left] = "DPADLEFT", [Key.Right] = "DPADRIGHT", [Key.H] = "HOME",
    };
    private static readonly Key[] PadKeys = { Key.I, Key.J, Key.K, Key.L };
    private readonly Canvas _canvas = new() { Width = 760, Height = 420 };

    public ThreeDSControllerWindow(string host)
    {
        _ctl = new InputRedirection(host);
        Title = $"ShinyForge - 3DS controller ({host})";
        Icon = App.Icon;
        Width = 780; Height = 480;
        CanResize = false;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var help = Skin.Small("Luma3DS: open Rosalina (L + Down + Select) → InputRedirection. Keyboard: arrows = D-pad, I J K L = circle pad, " +
                              "X = A, Z = B, S = X, A = Y, Q / E = L / R, 1 / 3 = ZL / ZR, Enter = START, Backspace = SELECT, H = HOME. " +
                              "Click the grey screen to tap the touch screen.");
        help.Width = 730;
        Place(help, 14, 6);
        // touch screen (320 x 240, same size as the 3DS bottom screen)
        var touch = new Border
        {
            Width = 320, Height = 240, Background = Skin.B(Skin.PanelHi), Cursor = new Cursor(StandardCursorType.Cross),
            Child = new TextBlock { Text = "Touch screen\n(click to tap)", Foreground = Skin.B(Skin.Muted), TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        touch.PointerPressed += (_, e) => { var p = e.GetPosition(touch); var (x, y) = ((int)p.X, (int)p.Y); _ = Task.Run(() => Do(() => _ctl.Touch(x, y, 0.15), $"touch {x}, {y}")); };
        Place(touch, 220, 56);
        // D-pad (left) and A B X Y (right), L / R / ZL / ZR along the top, START / SELECT / HOME below the screen
        AddButton("▲", "DPADUP", 70, 110); AddButton("◀", "DPADLEFT", 20, 150); AddButton("▶", "DPADRIGHT", 120, 150); AddButton("▼", "DPADDOWN", 70, 190);
        AddButton("X", "X", 630, 110); AddButton("Y", "Y", 580, 150); AddButton("A", "A", 680, 150); AddButton("B", "B", 630, 190);
        AddButton("L", "L", 20, 60, 90); AddButton("ZL", "ZL", 120, 60, 70); AddButton("ZR", "ZR", 570, 60, 70); AddButton("R", "R", 650, 60, 90);
        AddButton("SELECT", "SELECT", 220, 310, 100); AddButton("HOME", "HOME", 330, 310, 100); AddButton("START", "START", 440, 310, 100);
        // circle pad: click where the stick should point (it springs back to the centre)
        var pad = new Grid
        {
            Width = 110, Height = 110, Background = Skin.B(Skin.Panel), Cursor = new Cursor(StandardCursorType.Hand),
            Children =
            {
                new Ellipse { Width = 100, Height = 100, Stroke = Skin.B(Skin.Border), StrokeThickness = 2 },
                new TextBlock { Text = "Circle\npad", Foreground = Skin.B(Skin.Muted), TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        pad.PointerPressed += (_, e) => { var p = e.GetPosition(pad); Do(() => _ctl.CirclePad((p.X - 55) / 50.0, (55 - p.Y) / 50.0), "circle pad"); };
        pad.PointerReleased += (_, _) => Do(() => _ctl.CirclePad(0, 0), "circle pad centre");
        Place(pad, 40, 250);
        var release = new FancyButton("Let go of everything", Skin.GlyphStop, Skin.PanelHi) { Width = 190 };
        release.Click += (_, _) => Do(_ctl.ReleaseAll, "let go");
        Place(release, 560, 250);
        Place(_status, 14, 400);
        Content = _canvas;

        Opened += (_, _) =>
        {
            Do(() => { _ctl.ReleaseAll(); _ctl.StartHeartbeat(); }, "start");
            _status.Text = $"Sending to {host} (InputRedirection, UDP 4950) - turn it on in Rosalina first. The 3DS's own buttons work again when this window closes.";
        };
        Deactivated += (_, _) => ReleaseKeys();
        Closed += (_, _) => _ctl.Dispose();
        // keys: tunnel so arrows / Enter work whatever has the focus
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!KeyMap.ContainsKey(e.Key) && !PadKeys.Contains(e.Key)) return;
            if (_down.Add(e.Key)) Apply(e.Key, true);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => { if (_down.Remove(e.Key)) Apply(e.Key, false); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void Place(Control c, double x, double y)
    {
        Canvas.SetLeft(c, x);
        Canvas.SetTop(c, y);
        _canvas.Children.Add(c);
    }

    private void AddButton(string text, string button, double x, double y, double width = 46)
    {
        var b = new Border
        {
            Width = width, Height = 38, Background = Skin.B(Skin.PanelHi), BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Cursor = new Cursor(StandardCursorType.Hand),
            Child = new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, Foreground = Skin.B(Skin.Text), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        // held while the mouse button is down, like the real button
        b.PointerPressed += (_, _) => Do(() => _ctl.Hold(button), "hold " + button);
        b.PointerReleased += (_, _) => Do(() => _ctl.Release(button), "release " + button);
        Place(b, x, y);
    }

    private void Apply(Key key, bool down)
    {
        if (KeyMap.TryGetValue(key, out var button))
        {
            Do(() => { if (down) _ctl.Hold(button); else _ctl.Release(button); }, (down ? "hold " : "release ") + button);
            return;
        }
        // circle pad from I J K L
        double x = (_down.Contains(Key.L) ? 1 : 0) - (_down.Contains(Key.J) ? 1 : 0);
        double y = (_down.Contains(Key.I) ? 1 : 0) - (_down.Contains(Key.K) ? 1 : 0);
        Do(() => _ctl.CirclePad(x, y), "circle pad");
    }

    private void ReleaseKeys()
    {
        if (_down.Count == 0) return;
        _down.Clear();
        Do(_ctl.ReleaseAll, "let go");
    }

    private void Do(Action a, string what)
    {
        try { a(); }
        catch (Exception ex) { Dialogs.Ui(() => _status.Text = $"{what}: {ex.Message}"); }
    }
}

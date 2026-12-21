using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ShinyForge.Core;
using ShinyForge.Services.Emulator;
using ShinyForge.Services.Input;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.UI;

/// <summary>
/// Play and manage the 3DS from the computer. Left: the controller (buttons, keyboard, circle pad, touch screen, swipes).
/// Right: the Rosalina-style tools of ShinyForge Link - status, memory viewer / editor, frozen values, Action Replay cheats,
/// clock, reboot / power off / restart the game, keep awake, and putting ShinyForge Link on the SD card.
/// Without ShinyForge Link the controller falls back to stock Rosalina InputRedirection (UDP) and the tools are greyed out.
/// Closing the window gives the buttons back to the 3DS.
/// </summary>
public sealed class ThreeDSControllerWindow : Window
{
    private readonly string _host;
    private InputRedirection _ctl;
    private ShinyForgeLink? _link;
    private readonly TextBlock _status = Skin.Small("");
    private readonly TextBlock _linkInfo = Skin.Small("Looking for ShinyForge Link on the 3DS...");
    private readonly StackPanel _tools = Skin.Column(4);
    private readonly LogView _log = Skin.LogBox(170);
    private readonly HashSet<Key> _down = new();
    private CancellationTokenSource? _cheatLoop;
    private Point? _swipeFrom;
    private CancellationTokenSource? _padLoop;
    private readonly TextBlock _padInfo = Skin.Small("");

    // keyboard -> 3DS button (letters chosen like most emulators: X = A, Z = B, S = X, A = Y)
    private static readonly Dictionary<Key, string> KeyMap = new()
    {
        [Key.X] = "A", [Key.Z] = "B", [Key.S] = "X", [Key.A] = "Y", [Key.Q] = "L", [Key.E] = "R",
        [Key.D1] = "ZL", [Key.D3] = "ZR", [Key.Enter] = "START", [Key.Back] = "SELECT",
        [Key.Up] = "DPADUP", [Key.Down] = "DPADDOWN", [Key.Left] = "DPADLEFT", [Key.Right] = "DPADRIGHT", [Key.H] = "HOME",
    };
    private static readonly Key[] PadKeys = { Key.I, Key.J, Key.K, Key.L };
    private readonly Canvas _canvas = new() { Width = 760, Height = 500, VerticalAlignment = VerticalAlignment.Top };

    public ThreeDSControllerWindow(string host)
    {
        _host = host;
        _ctl = new InputRedirection(host);
        Title = $"ShinyForge - 3DS controller and tools ({host})";
        Icon = App.Icon;
        Width = 1300; Height = 660;
        MinWidth = 1240; MinHeight = 580;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        BuildController();
        BuildTools();

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("780,*") };
        grid.Children.Add(_canvas);
        var right = new ScrollViewer
        {
            Content = new Border { Padding = new Thickness(6, 8, 14, 8), Child = _tools },
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        Content = grid;
        Skin.Frame(this, Skin.GlyphGame, "3DS controller and tools", $"Talking to the 3DS at {host}");

        Opened += async (_, _) =>
        {
            Do(() => { _ctl.ReleaseAll(); _ctl.StartHeartbeat(); }, "start");
            _status.Text = $"Sending to {host} with Rosalina InputRedirection (UDP 4950) - turn it on in Rosalina first. The 3DS's own buttons work again when this window closes.";
            StartGamepad();
            await ConnectLink();
        };
        Deactivated += (_, _) => ReleaseKeys();
        Closed += (_, _) =>
        {
            _cheatLoop?.Cancel();
            _padLoop?.Cancel();
            _ctl.Dispose();
            if (_link != null) _link.ConnectionChanged -= OnLinkMessage;
            _link?.Dispose();
        };
        // keys: tunnel so arrows / Enter work whatever has the focus - but not while typing in a text box
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Source is TextBox) return;
            if (!KeyMap.ContainsKey(e.Key) && !PadKeys.Contains(e.Key)) return;
            if (_down.Add(e.Key)) Apply(e.Key, true);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => { if (_down.Remove(e.Key)) Apply(e.Key, false); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    // ---------------------------------------------------------------- controller
    private void BuildController()
    {
        var help = Skin.Small("Keyboard: arrows = D-pad, I J K L = circle pad, X = A, Z = B, S = X, A = Y, Q / E = L / R, 1 / 3 = ZL / ZR, " +
                              "Enter = START, Backspace = SELECT, H = HOME. Click the grey screen to tap it, drag across it to swipe. POWER: click = the 3DS's power screen, hold 2 seconds = turn it off.");
        help.Width = 730;
        Place(help, 14, 6);
        // touch screen (320 x 240, same size as the 3DS bottom screen): click = tap, drag = swipe
        var touch = new Border
        {
            Width = 320, Height = 240, Background = Skin.B(Skin.PanelHi), Cursor = new Cursor(StandardCursorType.Cross),
            Child = new TextBlock { Text = "Touch screen\n(click to tap, drag to swipe)", Foreground = Skin.B(Skin.Muted), TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        touch.PointerPressed += (_, e) => _swipeFrom = e.GetPosition(touch);
        touch.PointerReleased += (_, e) =>
        {
            if (_swipeFrom is not { } from) return;
            _swipeFrom = null;
            var to = e.GetPosition(touch);
            var (x1, y1, x2, y2) = ((int)from.X, (int)from.Y, (int)to.X, (int)to.Y);
            var ctl = _ctl;
            if (Math.Abs(x2 - x1) + Math.Abs(y2 - y1) < 8)
                _ = Task.Run(() => Do(() => ctl.Touch(x1, y1, 0.15), $"touch {x1}, {y1}"));
            else
                _ = Task.Run(() => Do(() => ctl.Swipe(x1, y1, x2, y2, 300), $"swipe {x1},{y1} → {x2},{y2}"));
        };
        Place(touch, 220, 56);
        // D-pad (left) and A B X Y (right), L / R / ZL / ZR along the top, START / SELECT / HOME below the screen, POWER at the right
        AddButton("▲", "DPADUP", 70, 110); AddButton("◀", "DPADLEFT", 20, 150); AddButton("▶", "DPADRIGHT", 120, 150); AddButton("▼", "DPADDOWN", 70, 190);
        AddButton("X", "X", 630, 110); AddButton("Y", "Y", 580, 150); AddButton("A", "A", 680, 150); AddButton("B", "B", 630, 190);
        AddButton("L", "L", 20, 60, 90); AddButton("ZL", "ZL", 120, 60, 70); AddButton("ZR", "ZR", 570, 60, 70); AddButton("R", "R", 650, 60, 90);
        AddButton("SELECT", "SELECT", 220, 310, 100); AddButton("HOME", "HOME", 330, 310, 100); AddButton("START", "START", 440, 310, 100);
        AddPowerButton(650, 310, 90);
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
        _status.Width = 740;
        Place(_status, 14, 380);
        var usePad = _usePad = Skin.Check("Play with my PC controller (works while 3DS Capture is in front)", AppSettings.Current.ThreeDSGamepad);
        usePad.IsCheckedChanged += (_, _) =>
        {
            AppSettings.Current.ThreeDSGamepad = usePad.IsChecked == true;
            AppSettings.Current.Save();
            if (usePad.IsChecked != true) Do(() => _ctl.SetGamepad(N3DSButton.None, false, false, false, 0, 0, 0, 0), "controller off");
        };
        Place(usePad, 14, 425);
        _padInfo.Width = 740;
        Place(_padInfo, 14, 458);
    }

    private CheckBox? _usePad;

    // ---------------------------------------------------------------- PC controller
    /// <summary>
    /// Reads the first PC controller (XInput) about 120 times a second and sends its state to the 3DS whenever it changes -
    /// through ShinyForge Link when it's connected, else Rosalina. Laid out like the 3DS: the bottom face button is B, the
    /// right one A; LB / RB = L / R, the triggers ZL / ZR, Back = SELECT, Guide (or both sticks pressed) = HOME, left stick =
    /// circle pad, right stick = C-stick. Paused while ShinyForge's emulator is playing (it reads the same controller).
    /// </summary>
    private void StartGamepad()
    {
        var cts = _padLoop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            string shown = "";
            void Show(string text, Color color)
            {
                if (text == shown) return;
                shown = text;
                Dialogs.Ui(() => { _padInfo.Text = text; _padInfo.Foreground = Skin.B(color); });
            }
            var wasActive = false;
            bool? boxShows = null;
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(8, cts.Token);
                    var on = AppSettings.Current.ThreeDSGamepad;
                    var pad = on ? XInputPad.First() : null;
                    var emulator = RetroArchService.IsPlaying();
                    if (on != boxShows) { boxShows = on; Dialogs.Ui(() => { if (_usePad is { } box) box.IsChecked = AppSettings.Current.ThreeDSGamepad; }); }   // switched on Home (the box itself belongs to the window's thread)
                    if (!on) { Show("PC controller: off.", Skin.Muted); wasActive = false; continue; }
                    if (pad is not { } p)
                    {
                        Show("PC controller: none connected (an Xbox controller, or any controller that works as one - PlayStation / Switch Pro through Steam or DS4Windows).", Skin.Muted);
                        if (wasActive) { _ctl.SetGamepad(N3DSButton.None, false, false, false, 0, 0, 0, 0); wasActive = false; }
                        await Task.Delay(500, cts.Token);   // looking for a controller is slower than reading one
                        continue;
                    }
                    if (emulator)
                    {
                        Show($"PC controller {p.User + 1}: paused while ShinyForge's emulator is playing.", Skin.Warn);
                        if (wasActive) { _ctl.SetGamepad(N3DSButton.None, false, false, false, 0, 0, 0, 0); wasActive = false; }
                        continue;
                    }
                    Show($"PC controller {p.User + 1} connected: B / A / Y / X as on the 3DS, LB RB = L R, triggers = ZL ZR, Back = SELECT, Guide or both sticks = HOME, " +
                         "left stick = circle pad, right stick = C-stick.", Skin.Good);
                    var s = p.State;
                    var held = N3DSButton.None;
                    void Map(uint xb, N3DSButton b) { if (s.Has(xb)) held |= b; }
                    Map(PadState.A, N3DSButton.B); Map(PadState.B, N3DSButton.A); Map(PadState.X, N3DSButton.Y); Map(PadState.Y, N3DSButton.X);
                    Map(PadState.LB, N3DSButton.L); Map(PadState.RB, N3DSButton.R); Map(PadState.Start, N3DSButton.Start); Map(PadState.Back, N3DSButton.Select);
                    Map(PadState.Up, N3DSButton.Up); Map(PadState.Down, N3DSButton.Down); Map(PadState.Left, N3DSButton.Left); Map(PadState.Right, N3DSButton.Right);
                    var home = s.Has(PadState.Guide) || (s.Has(PadState.LStick) && s.Has(PadState.RStick));
                    _ctl.SetGamepad(held, s.LT > 0.5, s.RT > 0.5, home, s.LX, s.LY, s.RX, s.RY);
                    wasActive = true;
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    // the 3DS went away for a moment: say so, keep reading the controller
                    Show("PC controller: " + ex.Message, Skin.Warn);
                    try { await Task.Delay(1000, cts.Token); } catch { break; }
                }
            }
        });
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

    /// <summary>POWER, like the real one: a click opens the 3DS's own power screen (the game is paused, nothing is lost), holding it
    /// for 2 seconds turns the 3DS off. No keyboard key or PC controller button, so it can't be pressed by accident.</summary>
    private void AddPowerButton(double x, double y, double width)
    {
        const string normal = "POWER";
        var text = new TextBlock { Text = normal, FontWeight = FontWeight.SemiBold, Foreground = Skin.B(Skin.Text), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var b = new Border
        {
            Width = width, Height = 38, Background = Skin.B(Skin.PanelHi), BorderBrush = Skin.B(Skin.Bad), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Cursor = new Cursor(StandardCursorType.Hand), Child = text,
        };
        ToolTip.SetTip(b, "Click: opens the 3DS's power screen (tap Power Off there, or HOME to go back).\nHold for 2 seconds: turns the 3DS off. Save your game first.");
        CancellationTokenSource? holding = null;
        void LetGo()
        {
            if (holding is not { } h) return;
            holding = null;
            h.Cancel();
            text.Text = normal;
            Do(() => _ctl.Release("POWER"), "release POWER");
        }
        b.PointerPressed += async (_, e) =>
        {
            if (holding != null || !e.GetCurrentPoint(b).Properties.IsLeftButtonPressed) return;
            var mine = holding = new CancellationTokenSource();
            Do(() => _ctl.Hold("POWER"), "hold POWER");
            text.Text = "Hold...";
            try { await Task.Delay(2000, mine.Token); } catch (OperationCanceledException) { return; }
            holding = null;   // letting go of the mouse sends nothing more
            text.Text = normal;
            _status.Text = "Turning the 3DS off...";
            Do(() => { _ctl.PowerOff(); Dialogs.Ui(() => { _status.Text = "The 3DS was told to turn off."; if (_link != null) { _linkInfo.Text = "The 3DS is turning off. Turn it on again, run ShinyForge Link and press Connect."; _linkInfo.Foreground = Skin.B(Skin.Warn); } }); }, "turn off");
        };
        b.PointerReleased += (_, _) => LetGo();
        b.PointerCaptureLost += (_, _) => LetGo();
        Deactivated += (_, _) => LetGo();
        Closed += (_, _) => { holding?.Cancel(); holding = null; };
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

    private Task _queue = Task.CompletedTask;
    private readonly object _queueGate = new();

    /// <summary>Runs controller actions one after another off the UI thread (in the order they were clicked), so the window
    /// never freezes - not even while ShinyForge Link is reconnecting.</summary>
    private void Do(Action a, string what)
    {
        lock (_queueGate)
            _queue = _queue.ContinueWith(_ =>
            {
                try { a(); }
                catch (Exception ex) { Dialogs.Ui(() => _status.Text = $"{what}: {ex.Message}"); }
            }, TaskScheduler.Default);
    }

    // ---------------------------------------------------------------- ShinyForge Link
    private async Task ConnectLink()
    {
        _linkInfo.Text = "Looking for ShinyForge Link on the 3DS...";
        var link = await Task.Run(() => ShinyForgeLink.TryConnectShared(_host, 2000));
        if (link == null)
        {
            _linkInfo.Text = "ShinyForge Link isn't running on the 3DS, so only the controller works (through Rosalina). " +
                             "Set it up below, then run \"ShinyForge Link\" from the Homebrew Launcher and press Connect.";
            _linkInfo.Foreground = Skin.B(Skin.Warn);
            _tools.Children.OfType<Control>().Where(c => c.Tag as string == "link").ToList().ForEach(c => c.IsEnabled = false);
            return;
        }
        if (_link != null) _link.ConnectionChanged -= OnLinkMessage;
        _link?.Dispose();
        _link = link;
        link.ConnectionChanged += OnLinkMessage;
        // the controller now goes through the Link: acknowledged, timed on the 3DS, released if the computer goes away
        var old = _ctl;
        _ctl = new InputRedirection(_host, link);
        old.Dispose();
        _status.Text = $"Sending to {_host} through ShinyForge Link (TCP 4960): every press is confirmed and timed on the 3DS.";
        _tools.Children.OfType<Control>().Where(c => c.Tag as string == "link").ToList().ForEach(c => c.IsEnabled = true);
        ShowStatus(link.Hello);
    }

    private void OnLinkMessage(string msg)
    {
        Log(msg);
        Dialogs.Ui(() =>
        {
            _linkInfo.Text = msg;
            _linkInfo.Foreground = Skin.B(msg.StartsWith("Reconnected") ? Skin.Good : Skin.Warn);
        });
    }

    private void ShowStatus(LinkStatus s)
    {
        var game = s.GameRunning ? $"game {s.GameTitleId:X16} (pid {s.GamePid})" : "no game running";
        _linkInfo.Text = $"ShinyForge Link connected - Luma {s.LumaText}, {(s.IsNew3DS ? "New 3DS" : "3DS")}, battery {s.BatteryPercent}%" +
                         $"{(s.Charging ? " (charging)" : "")}, Wi-Fi {s.WifiBars}/3, {game}, clock {s.ConsoleTime:yyyy-MM-dd HH:mm:ss}." +
                         (s.InputRedirectionOn ? "" : "\nRosalina's InputRedirection is OFF - button presses won't arrive. Open Rosalina (L + Down + Select) → InputRedirection.");
        _linkInfo.Foreground = Skin.B(s.InputRedirectionOn ? Skin.Good : Skin.Warn);
    }

    /// <summary>Runs a Link call off the UI thread and writes what happened to the log.</summary>
    private async Task Link(string what, Func<ShinyForgeLink, string?> action)
    {
        if (_link is not { } link) { Log(what + ": ShinyForge Link isn't connected."); return; }
        try
        {
            var result = await Task.Run(() => action(link));
            Log(result ?? what + ": done.");
        }
        catch (Exception ex) { Log($"{what}: {ex.Message}"); }
    }

    private void Log(string line) => Dialogs.Ui(() => Skin.Append(_log, $"{DateTime.Now:HH:mm:ss}  {line}"));

    private static bool TryHex(string? text, out uint value) =>
        uint.TryParse((text ?? "").Trim().Replace("0x", "", StringComparison.OrdinalIgnoreCase), NumberStyles.HexNumber, null, out value);

    private static byte[]? HexBytes(string? text)
    {
        var t = (text ?? "").Replace(" ", "").Replace("0x", "", StringComparison.OrdinalIgnoreCase);
        if (t.Length == 0 || t.Length % 2 != 0) return null;
        try { return Convert.FromHexString(t); } catch { return null; }
    }

    private static string HexDump(uint address, byte[] data)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < data.Length; i += 16)
        {
            var row = data.AsSpan(i, Math.Min(16, data.Length - i));
            sb.Append($"{address + (uint)i:X8}  ").Append(string.Join(" ", row.ToArray().Select(b => b.ToString("X2"))).PadRight(48))
              .Append("  ").Append(new string(row.ToArray().Select(b => b is >= 0x20 and < 0x7F ? (char)b : '.').ToArray())).AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    private Control Section(string title, params Control[] items)
    {
        var col = Skin.Column(4, items);
        col.Children.Insert(0, Skin.H2(title));
        return new Border
        {
            Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8), Margin = new Thickness(0, 0, 0, 8),
            Child = col, Tag = "link",
        };
    }

    private FancyButton Btn(string text, Func<Task> click, string glyph = "")
    {
        var b = new FancyButton(text, glyph, Skin.PanelHi);
        b.Click += async (_, _) => await click();
        return b;
    }

    private void BuildTools()
    {
        _linkInfo.FontSize = 12.5;
        var connect = Btn("Connect", ConnectLink, Skin.GlyphSync);
        var refresh = Btn("Refresh status", () => Link("Status", l => { var s = l.Status(); Dialogs.Ui(() => ShowStatus(s)); return "Status refreshed."; }), Skin.GlyphInfo);
        var setup = Btn("Put ShinyForge Link on the SD card...", SetupSd, Skin.GlyphDownload);
        _tools.Children.Add(Skin.H2("ShinyForge Link (3DS tools)"));
        _tools.Children.Add(_linkInfo);
        _tools.Children.Add(Skin.Wrap(connect, refresh, setup));

        // memory
        var addr = Skin.Input("", 110); addr.PlaceholderText = "address (hex)";
        var len = Skin.Input("100", 60); len.PlaceholderText = "length";
        var value = Skin.Input("", 160); value.PlaceholderText = "bytes (hex)";
        _tools.Children.Add(Section("Memory of the running game",
            Skin.Small("Reads and writes never pause the game. Addresses are the game's own (as in PKHeX / NTR cheat tables)."),
            Skin.Wrap(addr, len,
                Btn("Read", () => { var (at, size) = (addr.Text, len.Text); return Link("Read", l =>
                {
                    if (!TryHex(at, out var a) || !TryHex(size, out var n) || n == 0 || n > 0x1000) return "Read: give a hex address and a hex length up to 1000.";
                    return "\n" + HexDump(a, l.Read(0, a, (int)n));
                }); })),
            Skin.Wrap(value,
                Btn("Write", () => { var (at, bytes) = (addr.Text, value.Text); return Link("Write", l =>
                {
                    if (!TryHex(at, out var a) || HexBytes(bytes) is not { } b) return "Write: give a hex address and hex bytes (e.g. 0F 27).";
                    l.Write(0, a, b);
                    return $"Wrote {b.Length} byte(s) at {a:X8}.";
                }); }),
                Btn("Freeze", () => { var (at, bytes) = (addr.Text, value.Text); return Link("Freeze", l =>
                {
                    if (!TryHex(at, out var a) || HexBytes(bytes) is not { } b || b.Length > 16) return "Freeze: give a hex address and 1-16 hex bytes.";
                    l.Freeze(0, a, b);
                    return $"Keeping {Convert.ToHexString(b)} at {a:X8} (the 3DS re-writes it about every 50 ms).";
                }); }),
                Btn("Unfreeze all", () => Link("Unfreeze", l => { l.Unfreeze(); return "Nothing is frozen now."; }))),
            Skin.Wrap(
                Btn("Memory map", () => Link("Memory map", l =>
                    "\n" + string.Join("\n", l.Regions(0).Select(r => $"{r.Start:X8} - {r.End:X8}  {r.Perm}  {r.State}  ({r.Size / 1024} KB)")))),
                Btn("Processes", () => Link("Processes", l =>
                    "\n" + string.Join("\n", l.Processes().Select(p => $"{p.Pid,4}  {p.Name,-8}  {p.TitleId:X16}")))))));

        // cheats
        var codes = Skin.Input("", double.NaN);
        codes.AcceptsReturn = true; codes.Height = 110; codes.TextWrapping = TextWrapping.NoWrap;
        codes.PlaceholderText = "Action Replay / Gateway codes, one \"XXXXXXXX YYYYYYYY\" per line";
        var keep = Skin.Check("Keep applying (twice a second)", false);
        keep.IsCheckedChanged += (_, _) =>
        {
            _cheatLoop?.Cancel();
            _cheatLoop = null;
            if (keep.IsChecked != true) { Log("Cheats stopped."); return; }
            var list = ActionReplay.Parse(codes.Text ?? "");
            if (list.Count == 0 || _link is not { } l) { keep.IsChecked = false; Log("Cheats: no codes (or ShinyForge Link isn't connected)."); return; }
            var cts = _cheatLoop = new CancellationTokenSource();
            Log($"Applying {list.Count} cheat line(s) twice a second.");
            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    try { ActionReplay.Run(list, (a, n) => l.Read(0, a, n), (a, b) => l.Write(0, a, b)); }
                    catch (Exception ex) { Log("Cheats stopped: " + ex.Message); Dialogs.Ui(() => keep.IsChecked = false); return; }
                    await Task.Delay(500);
                }
            });
        };
        _tools.Children.Add(Section("Cheats (Action Replay codes)",
            codes,
            Skin.Wrap(Btn("Apply once", () => { var list = ActionReplay.Parse(codes.Text ?? ""); return Link("Cheats", l =>
            {
                if (list.Count == 0) return "Cheats: no codes found.";
                var writes = ActionReplay.Run(list, (a, n) => l.Read(0, a, n), (a, b) => l.Write(0, a, b));
                return $"Cheats applied ({list.Count} line(s), {writes} write(s)).";
            }); }), keep)));

        // clock
        var when = Skin.Input(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), 170);
        _tools.Children.Add(Section("Clock",
            Skin.Wrap(
                Btn("Read the 3DS clock", () => Link("Clock", l => $"3DS clock: {l.GetTime():yyyy-MM-dd HH:mm:ss} (this PC: {DateTime.Now:yyyy-MM-dd HH:mm:ss}).")),
                Btn("Set to this PC's time", () => Link("Clock", l => { l.SetTime(DateTime.Now); return $"3DS clock set to {DateTime.Now:yyyy-MM-dd HH:mm:ss}."; }))),
            Skin.Wrap(when, Btn("Set to this time", () => { var text = when.Text; return Link("Clock", l =>
            {
                if (!DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var t)) return "Clock: write the time like 2026-12-02 18:30:00.";
                l.SetTime(t);
                return $"3DS clock set to {t:yyyy-MM-dd HH:mm:ss}.";
            }); }))));

        // power
        var media = Skin.Combo(new[] { "Digital (SD card)", "Game card" }, "Digital (SD card)", 160);
        var awake = Skin.Check("Keep the 3DS awake while connected", true);
        ToolTip.SetTip(awake, "While ShinyForge is connected, closing the lid won't put the 3DS to sleep (a sleeping 3DS would stop a hunt).");
        awake.IsCheckedChanged += async (_, _) =>
        {
            var on = awake.IsChecked == true;   // read on the UI thread: Avalonia controls can't be touched from the Link's thread
            await Link("Keep awake", l => { l.KeepAwake(on); return on ? "The 3DS stays awake while connected." : "The 3DS may sleep again."; });
        };
        _tools.Children.Add(Section("Power",
            Skin.Wrap(
                Btn("Restart the game", async () =>
                {
                    if (!await Dialogs.YesNo(this, "Reboot the 3DS straight back into the game that is running? Unsaved progress is lost.")) return;
                    var m = (byte)(media.SelectedIndex == 1 ? 2 : 1);
                    await Link("Restart the game", l =>
                    {
                        var s = l.Status();
                        if (!s.GameRunning) return "Restart the game: no game is running.";
                        l.RebootToTitle(s.GameTitleId, m);
                        return $"Rebooting into {s.GameTitleId:X16}...";
                    });
                }), media),
            Skin.Wrap(
                Btn("Reboot", async () =>
                {
                    if (await Dialogs.YesNo(this, "Reboot the 3DS? Unsaved progress is lost.")) await Link("Reboot", l => { l.Reboot(); return "The 3DS is rebooting - run ShinyForge Link again after it starts."; });
                }),
                Btn("Power off", async () =>
                {
                    if (await Dialogs.YesNo(this, "Turn the 3DS off (like holding POWER)?")) await Link("Power off", l => { l.PowerOff(); return "The 3DS is turning off."; });
                })),
            awake));

        _tools.Children.Add(_log);
    }

    private const string LinkCxi = "000401300F5F0102.cxi";

    /// <summary>Copies the sysmodule (to luma\sysmodules, where Luma loads it from) and the launcher to an SD card / folder
    /// the user picks. It is not installed with FBI: an installed copy crashed Luma's loader on real hardware.</summary>
    private async Task SetupSd()
    {
        var src = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "ThreeDS");
        var cxi = System.IO.Path.Combine(src, LinkCxi);
        var hb = System.IO.Path.Combine(src, "ShinyForge-Link.3dsx");
        if (!File.Exists(cxi) || !File.Exists(hb)) { Log("ShinyForge Link files are missing from this ShinyForge install (Assets\\ThreeDS)."); return; }
        var sd = await Dialogs.PickFolder(this, "Pick the 3DS's SD card (its top folder)");
        if (sd == null) return;
        try
        {
            var modules = System.IO.Path.Combine(sd, "luma", "sysmodules");
            Directory.CreateDirectory(modules);
            Directory.CreateDirectory(System.IO.Path.Combine(sd, "3ds"));
            File.Copy(cxi, System.IO.Path.Combine(modules, LinkCxi), true);
            File.Copy(hb, System.IO.Path.Combine(sd, "3ds", "ShinyForge-Link.3dsx"), true);
            var oldCia = System.IO.Path.Combine(sd, "cia", "sflink.cia");
            if (File.Exists(oldCia)) File.Delete(oldCia);   // the old route: installing it crashes Luma's loader
            Log($"Copied to {sd}: luma\\sysmodules\\{LinkCxi} and 3ds\\ShinyForge-Link.3dsx.");
            await Dialogs.Info(this,
                "ShinyForge Link is on the SD card. On the 3DS:\n\n" +
                "1. Once: hold SELECT while turning the 3DS on (Luma's settings), tick \"Enable loading external FIRMs and modules\", press START.\n" +
                "2. After every boot: Homebrew Launcher → ShinyForge Link (it starts the Link and you can go back to HOME).\n" +
                "3. Rosalina (L + Down + Select) → InputRedirection, so button presses arrive.\n" +
                "Nothing is installed with FBI. Never delete titles in FBI's title list to clean up: ShinyForge Link has no name there, and nameless system titles look the same (deleting one can stop the 3DS from booting). An older sflink install is harmless if left alone.\n\n" +
                "Then press Connect here. The hunter uses it by itself from then on.", "ShinyForge Link");
        }
        catch (Exception ex) { Log("Couldn't copy to the SD card: " + ex.Message); }
    }
}

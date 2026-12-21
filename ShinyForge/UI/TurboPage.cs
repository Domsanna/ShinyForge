using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.HomeSorter;

namespace ShinyForge.UI;

/// <summary>
/// The Turbo button (a sidebar page): pick how ShinyForge reaches the Switch, pick the buttons, and it presses them over and
/// over until it's stopped. <see cref="TurboService"/> does the pressing, so it carries on while other pages are open.
/// </summary>
public sealed class TurboPage : UserControl, IDisposable
{
    private readonly TurboOptions _o = AppSettings.Current.Turbo;
    private readonly FancyButton _start = new("Start turbo", Skin.GlyphPlay, Skin.Accent);
    private readonly TextBlock _status = Skin.T("", 13, Skin.Muted);
    private readonly FancyButton _esp32 = new("ESP32 board", Skin.GlyphUsb, Skin.PanelHi), _wifi = new("WiFi", Skin.GlyphWifi, Skin.PanelHi);
    private readonly TextBlock _about = Skin.MutedText("");
    private readonly StackPanel _portRow = new() { Spacing = 4 }, _ipRow = new() { Spacing = 4 };
    private readonly TextBlock _ip = Skin.T("", 13);
    private readonly List<(TurboButton Button, FancyButton Chip)> _chips = new();
    private readonly NumericUpDown _speed;
    private readonly TextBlock _speedNote = Skin.Small("");
    private readonly StackPanel _choices = new() { Spacing = 4 };
    private readonly DispatcherTimer _count = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _stopping;

    public TurboPage()
    {
        var root = new StackPanel { Margin = new Thickness(32, 26, 32, 30), Spacing = 4, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(Skin.PageHeader("Turbo button", "Presses the buttons you pick over and over until you stop it."));

        // ---- how it reaches the Switch
        _choices.Children.Add(Skin.Section("Connection", 14));
        _choices.Children.Add(Skin.Wrap(_esp32, _wifi));
        _choices.Children.Add(_about);
        _esp32.Click += (_, _) => SetConnection(TurboService.Esp32);
        _wifi.Click += (_, _) => SetConnection(TurboService.Wifi);
        var ports = new[] { "Find it" }.Concat(PaBotBase2.Ports()).ToList();
        if (_o.ComPort.Length > 0 && !ports.Contains(_o.ComPort)) ports.Add(_o.ComPort);   // the board isn't plugged in right now
        var port = Skin.Combo(ports, _o.ComPort.Length > 0 ? _o.ComPort : ports[0], 160);
        port.SelectionChanged += (_, _) => { _o.ComPort = port.SelectedIndex <= 0 ? "" : ports[port.SelectedIndex]; Save(); };
        _portRow.Children.Add(Skin.Field(Skin.T("Board's port", wrap: false), port));
        var changeIp = new FancyButton("Change", Skin.GlyphEdit, Skin.PanelHi);
        changeIp.Click += async (_, _) => { await IpPrompt.AskSwitch(this); ShowConnection(); };
        _ip.VerticalAlignment = VerticalAlignment.Center;
        _ipRow.Children.Add(Skin.Row(_ip, changeIp));
        _choices.Children.Add(_portRow);
        _choices.Children.Add(_ipRow);

        // ---- which buttons
        _choices.Children.Add(Skin.Section("Buttons"));
        foreach (var row in new[] { new[] { "A", "B", "X", "Y" }, new[] { "DUP", "DDOWN", "DLEFT", "DRIGHT" }, new[] { "L", "R", "ZL", "ZR" },
                                    new[] { "LSTICK", "RSTICK" }, new[] { "PLUS", "MINUS", "HOME", "CAPTURE" } })
        {
            var line = Skin.Wrap();
            line.Margin = new Thickness(0, 2);
            foreach (var b in row.Select(k => TurboButton.All.First(t => t.Key == k)))
            {
                var chip = new FancyButton(b.Label, "", Skin.PanelHi);
                chip.Click += (_, _) =>
                {
                    if (!_o.Buttons.Remove(b.Key)) _o.Buttons.Add(b.Key);
                    Save();
                    ShowButtons();
                };
                _chips.Add((b, chip));
                line.Children.Add(chip);
            }
            _choices.Children.Add(line);
        }

        // ---- how fast
        _choices.Children.Add(Skin.Section("Speed"));
        _speed = Skin.Number(1, TurboService.MaxEsp32, _o.PressesPerSecond);
        _speed.ValueChanged += (_, _) => { if (_speed.Value is { } v) { _o.PressesPerSecond = (int)v; Save(); } };
        _choices.Children.Add(Skin.Field(Skin.T("Presses per second", wrap: false), _speed));
        _choices.Children.Add(_speedNote);
        const string together = "All at the same time", inTurn = "One after another";
        var order = Skin.Combo(new[] { together, inTurn }, _o.InTurn ? inTurn : together, 220);
        order.SelectionChanged += (_, _) => { _o.InTurn = order.SelectedIndex == 1; Save(); };
        _choices.Children.Add(Skin.Field(Skin.T("With several buttons, press them", wrap: false), order));
        root.Children.Add(_choices);

        var go = Skin.Wrap(_start);
        go.Margin = new Thickness(0, 22, 0, 4);
        root.Children.Add(go);
        root.Children.Add(_status);
        var tip = Skin.Small("The Switch sees ShinyForge as one more controller. If the game ignores it, open Controllers → Change Grip/Order on the Switch, " +
                             "pick only L and R here and start turbo until it shows up there. Then pick your own buttons.");
        tip.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(tip);
        Content = new ScrollViewer { Content = root };

        _start.Click += async (_, _) => await Toggle();
        TurboService.Changed += OnChanged;
        _count.Tick += (_, _) => ShowState();
        ShowConnection();
        ShowButtons();
        ShowState();
    }

    public void Dispose()
    {
        _count.Stop();
        TurboService.Changed -= OnChanged;
    }

    private static void Save() => AppSettings.Current.Save();
    private void OnChanged() => Dialogs.Ui(ShowState);

    private void SetConnection(string connection)
    {
        _o.Connection = connection;
        Save();
        ShowConnection();
    }

    private void ShowConnection()
    {
        var wifi = _o.Connection == TurboService.Wifi;
        _esp32.BaseColor = wifi ? Skin.PanelHi : Skin.Accent;
        _wifi.BaseColor = wifi ? Skin.Accent : Skin.PanelHi;
        _about.Text = wifi
            ? "For a modded Switch running sys-botbase. An unmodded Switch or a Switch 2 can't be controlled over WiFi: use the ESP32 board for those."
            : "For any Switch or Switch 2, modded or not. Needs an ESP32-S3 with Pokémon Automation's firmware, plugged into this PC and into the dock or console. " +
              "Close Pokémon Automation first. On an original Switch, turn on Pro Controller Wired Communication in System Settings → Controllers and Sensors.";
        _portRow.IsVisible = !wifi;
        _ipRow.IsVisible = wifi;
        var ip = AppSettings.Current.SwitchIP;
        _ip.Text = "Switch IP address: " + (string.IsNullOrWhiteSpace(ip) ? "not set" : ip);
        var max = TurboService.MaxFor(_o.Connection);
        _speed.Maximum = max;   // a faster choice comes down to it
        _speedNote.Text = wifi ? $"Up to {max} over WiFi. Faster presses can get lost on the way." : $"Up to {max}. Many games miss anything faster.";
    }

    private void ShowButtons()
    {
        foreach (var (b, chip) in _chips)
        {
            var on = _o.Buttons.Contains(b.Key);
            chip.BaseColor = on ? Skin.Accent : Skin.PanelHi;
            chip.Glyph = on ? Skin.GlyphCheck : "";
        }
        ShowState();
    }

    private void ShowState()
    {
        var running = TurboService.Running;
        _choices.IsEnabled = !running;
        foreach (var (_, chip) in _chips) chip.IsEnabled = !running;
        _esp32.IsEnabled = _wifi.IsEnabled = !running;
        _start.Text = _stopping ? "Stopping..." : running ? "Stop turbo" : "Start turbo";
        _start.Glyph = running ? Skin.GlyphStop : Skin.GlyphPlay;
        _start.BaseColor = running ? Skin.StopRed : Skin.Accent;
        _start.IsEnabled = !_stopping && (running || _o.Buttons.Count > 0);
        if (running) _count.Start(); else _count.Stop();
        var n = TurboService.Presses;
        _status.Text = running ? TurboService.Status + (n > 0 ? $"  {n:N0} presses so far." : "")
            : TurboService.Status.Length > 0 ? TurboService.Status
            : _o.Buttons.Count == 0 ? "Pick at least one button." : "";
        _status.Foreground = Skin.B(running ? Skin.Good : TurboService.Failed ? Skin.Bad : Skin.Muted);
    }

    private async Task Toggle()
    {
        if (TurboService.Running)
        {
            _stopping = true;
            ShowState();
            await Task.Run(TurboService.Stop);
            _stopping = false;
            ShowState();
            return;
        }
        if (_o.Connection == TurboService.Wifi && string.IsNullOrWhiteSpace(AppSettings.Current.SwitchIP))
        {
            if (await IpPrompt.AskSwitch(this) == null) return;
            ShowConnection();
        }
        try { TurboService.Start(_o); }
        catch (InvalidOperationException e) { await Dialogs.Info(this, e.Message, "Turbo button"); }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// "Encounter viewer": everything about the wild Pokémon in front of you - species, form (Phony / Antique Sinistea,
/// Counterfeit / Artisan Poltchageist), shiny, IVs, nature, ability, marks, size... read live from the console's memory, the
/// same way the shiny hunts read it. Read only: it never presses a button unless you click "Save &amp; read the map".
/// </summary>
public sealed class EncounterViewerWindow : Window
{
    private readonly Game _game;
    private readonly Func<EncounterReader> _connect;
    private EncounterReader? _reader;
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly TextBlock _source = Skin.Small("Not connected yet.");
    private readonly TextBlock _state = Skin.T("", 13, Skin.Muted);
    private readonly StackPanel _now = new() { Spacing = 8 };
    private readonly StackPanel _history = new() { Spacing = 2 };
    private readonly CheckBox _watch = Skin.Check("Watch live (reads every 2 seconds)", true);
    private readonly CheckBox _alertShiny = Skin.Check("Shiny", true);
    private readonly CheckBox _alertForm = Skin.Check("Rare form (Antique / Artisan / Family of Three / Three-Segment)", true);
    private readonly CheckBox _alertSpecial = Skin.Check("Alpha, mark or Mini / Jumbo size", false);
    private readonly FancyButton _save = new("Save & read the map", Skin.GlyphSave, Skin.PanelHi);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly HashSet<string> _seen = new();
    private string _lastShown = "";
    private int _count;

    public EncounterViewerWindow(Game game, Func<EncounterReader> connect)
    {
        _game = game;
        _connect = connect;
        Title = $"ShinyForge - encounter viewer ({game.Title})";
        Icon = App.Icon;
        Width = 900; Height = 720; MinWidth = 700; MinHeight = 480;
        Background = Skin.B(Skin.Bg);

        var read = new FancyButton("Read now", Skin.GlyphSync, Skin.Accent);
        read.Click += async (_, _) => await ReadOnce(manual: true);
        _save.IsVisible = false;
        _save.Click += async (_, _) => await SaveAndRead();
        _watch.IsCheckedChanged += (_, _) => { if (_watch.IsChecked == true) _timer.Start(); else _timer.Stop(); };
        _timer.Tick += async (_, _) => await ReadOnce(manual: false);

        var top = new Border
        {
            Background = Skin.B(Skin.Panel), Padding = new Thickness(16, 10),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    Skin.H2("What you're encountering - read live from the game"),
                    _source,
                    Skin.Wrap(read, _save),
                    _watch,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { Skin.T("Sound alert on:", 13, Skin.Muted, wrap: false), _alertShiny, _alertForm, _alertSpecial } },
                    _state,
                },
            },
        };
        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("64*,36*"), Margin = new Thickness(14, 10) };
        main.Children.Add(new ScrollViewer { Content = _now });
        var side = new StackPanel { Spacing = 6, Margin = new Thickness(14, 0, 0, 0), Children = { Skin.H2("This session"), _history } };
        main.Children.Add(new ScrollViewer { Content = side, [Grid.ColumnProperty] = 1 });
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(main);
        Content = root;

        Opened += async (_, _) =>
        {
            await ReadOnce(manual: true);
            if (_watch.IsChecked == true) _timer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            var r = _reader;
            _reader = null;
            _ = Task.Run(() => r?.Dispose());
        };
    }

    private void SetState(string text, Color? color = null)
    {
        _state.Text = text;
        _state.Foreground = Skin.B(color ?? Skin.Muted);
    }

    private async Task ReadOnce(bool manual)
    {
        if (!await _busy.WaitAsync(0)) return;
        try
        {
            if (_reader == null)
            {
                SetState("Connecting...");
                _reader = await Task.Run(_connect);
                _source.Text = "Reading: " + _reader.Source;
                _save.IsVisible = _reader.HasOverworldSave;
            }
            var reader = _reader;
            var snap = await Task.Run(reader.Read);
            Show(snap);
            SetState($"Last read {DateTime.Now:HH:mm:ss}.", Skin.Good);
        }
        catch (Exception e)
        {
            var msg = e.Message;
            AppPaths.Log("Encounter viewer: " + e);
            SetState("Couldn't read: " + msg, Skin.Bad);
            // a dropped connection: connect again next time
            if (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
            {
                var r = _reader;
                _reader = null;
                _ = Task.Run(() => r?.Dispose());
            }
            if (manual && _now.Children.Count == 0) _now.Children.Add(Skin.T(msg, 14, Skin.Warn));
            // stop hammering a console that isn't there
            if (!manual && e is InvalidOperationException) { _watch.IsChecked = false; }
        }
        finally { _busy.Release(); }
    }

    private async Task SaveAndRead()
    {
        if (_reader == null) return;
        if (!await Dialogs.YesNo(this,
                "This SAVES your game so the list of Pokémon walking on the map in memory is up to date.\n\n" +
                "ShinyForge presses X, R, A and B on the Switch. Stand in the overworld with no menu open first.\n\nSave now?",
                "Save the game?")) return;
        await _busy.WaitAsync();
        try
        {
            SetState("Saving the game...");
            var r = _reader;
            await Task.Run(r.SaveGame);
        }
        catch (Exception e) { SetState("Couldn't save: " + e.Message, Skin.Bad); return; }
        finally { _busy.Release(); }
        await ReadOnce(manual: true);
    }

    private void Show(EncounterSnapshot snap)
    {
        var key = string.Join(";", snap.Slots.Select(EncounterReader.Key)) + "#" + string.Join(";", snap.Notes);
        if (key == _lastShown) return;
        _lastShown = key;
        _now.Children.Clear();
        foreach (var slot in snap.Slots) _now.Children.Add(SlotCard(slot));
        foreach (var n in snap.Notes) _now.Children.Add(Skin.Small(n));
        if (snap.Slots.Count == 0 && snap.Notes.Count == 0) _now.Children.Add(Skin.T("Nothing found yet.", 14, Skin.Muted));

        var alert = false;
        foreach (var slot in snap.Slots)
        {
            if (!_seen.Add(EncounterReader.Key(slot))) continue;
            _count++;
            var pk = slot.Pokemon;
            var line = $"{DateTime.Now:HH:mm:ss}  {EncounterReader.Headline(pk, slot.Partial)}";
            var color = pk.IsShiny ? Skin.Gold : EncounterReader.IsRareForm(pk) ? Skin.Good : Skin.Text;
            _history.Children.Insert(0, Skin.T(line, 12.5, color));
            if (_history.Children.Count > 200) _history.Children.RemoveAt(_history.Children.Count - 1);
            if (_alertShiny.IsChecked == true && pk.IsShiny) alert = true;
            if (_alertForm.IsChecked == true && EncounterReader.IsRareForm(pk)) alert = true;
            if (_alertSpecial.IsChecked == true && Special(pk)) alert = true;
        }
        if (alert)
        {
            Sounds.Play();
            Activate();
        }
    }

    private static bool Special(PKHeX.Core.PKM pk) =>
        pk is PKHeX.Core.IAlpha { IsAlpha: true } || EncounterReader.Marks(pk).Count > 0 || pk is PKHeX.Core.IScaledSize3 { Scale: 0 or 255 };

    private static Control SlotCard(EncounterSlot slot)
    {
        var pk = slot.Pokemon;
        var accent = pk.IsShiny ? Skin.Gold : EncounterReader.IsRareForm(pk) ? Skin.Good : Skin.Accent;
        var body = new StackPanel { Spacing = 3 };
        body.Children.Add(Skin.Small(slot.Where));
        body.Children.Add(Skin.T(EncounterReader.Headline(pk, slot.Partial), 20, pk.IsShiny ? Skin.Gold : Skin.Text, FontWeight.Bold));
        if (EncounterReader.IsRareForm(pk))
            body.Children.Add(Skin.T("✔ " + EncounterReader.RareForm(pk), 15, Skin.Good, FontWeight.SemiBold));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*"), Margin = new Thickness(0, 4, 0, 0) };
        var row = 0;
        foreach (var (label, value) in EncounterReader.Details(pk, slot.Partial))
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = Skin.T(label, 13, Skin.Muted, wrap: false);
            var v = new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Foreground = Skin.B(Skin.Text), FontSize = 13 };
            Grid.SetRow(l, row); Grid.SetRow(v, row); Grid.SetColumn(v, 1);
            grid.Children.Add(l); grid.Children.Add(v);
            row++;
        }
        body.Children.Add(grid);
        if (!string.IsNullOrEmpty(slot.Extra)) body.Children.Add(Skin.Small(slot.Extra));
        return new Border
        {
            Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(accent), BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12), Child = body,
        };
    }
}

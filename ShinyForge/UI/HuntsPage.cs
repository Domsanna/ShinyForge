using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// Hunts (a sidebar page; a game's Hunt tab opens it in a window of its own): several hunts side by side - start another hunt
/// and come back to this one later, each with its own timer (time spent hunting, start and finish date) and its own encounters.
/// Same data as the Windows version (Services\HuntProfiles).
/// </summary>
public sealed class HuntsPage : UserControl
{
    private readonly string? _gameId;
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly Border _detailBox;
    private readonly StackPanel _detail = new() { Spacing = 12 };
    private readonly StackPanel _empty = new() { Spacing = 12, IsVisible = false };
    private readonly TextBlock _name = Skin.T("", 19, Skin.Text, FontWeight.SemiBold);
    private readonly TextBlock _meta = Skin.MutedText("");
    private readonly TextBlock _time = new(), _encounters = new(), _dates = new();
    private readonly TextBlock _state = Skin.T("", 13, Skin.Text);
    private readonly TextBlock _notes = Skin.MutedText("");
    private readonly FancyButton _activate = new("Make active", Skin.GlyphPlay, Skin.Accent);
    private readonly FancyButton _timer = new("Start timer", Skin.GlyphPlay, Skin.PanelHi);
    private readonly FancyButton _plusOne = new("+1 encounter", Skin.GlyphSparkle, Skin.PanelHi);
    private readonly FancyButton _finish = new("Found it!", Skin.GlyphCheck, Skin.Good);
    private readonly FancyButton _edit = new("Edit", Skin.GlyphSettings, Skin.PanelHi);
    private readonly FancyButton _stats = new("Statistics", Skin.GlyphInfo, Skin.PanelHi);
    private readonly FancyButton _delete = new("Delete", Skin.GlyphStop, Skin.StopRed);
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, (int Count, int Shinies, DateTime At)> _encounterCache = new();
    private readonly Dictionary<string, (Border Box, TextBlock Name, TextBlock Line, TextBlock Right)> _rows = new();
    private string? _shownKey;
    private Dictionary<string, string?> _huntedBy = new();   // game id → what hunts it now (made again each refresh)
    private string? _selected;

    public HuntsPage(string? gameId = null)
    {
        _gameId = gameId;
        var add = new FancyButton("New hunt", Skin.GlyphSparkle, Skin.Accent);
        add.Click += async (_, _) => await NewHunt();
        var intro = Skin.MutedText(
            "Each hunt keeps its own timer and encounters. The active hunt of a game counts while its bot hunts (or while your own timer runs); " +
            "make another one active to switch - the first waits, paused, until you come back.");
        intro.MaxWidth = 720;
        intro.HorizontalAlignment = HorizontalAlignment.Left;
        var header = Skin.PageHeader("Hunts", intro, add);
        header.Margin = new Thickness(0, 0, 0, 16);

        // ---- the chosen hunt
        foreach (var b in new[] { _activate, _timer, _plusOne, _finish, _edit, _stats, _delete }) b.IsEnabled = false;
        _activate.Click += (_, _) =>
        {
            if (Selected() is not { } p) return;
            if (p.State == HuntState.Active) HuntProfiles.Pause(p.Id); else HuntProfiles.Activate(p.Id);
            Fill();
        };
        _timer.Click += (_, _) => { if (Selected() is { } p) { HuntProfiles.SetTimer(p.Id, !p.TimerRunning); Fill(); } };
        _plusOne.Click += (_, _) => { if (Selected() is { } p) { HuntProfiles.Edit(p.Id, x => x.ManualEncounters++); _encounterCache.Remove(p.Id); Fill(); } };
        _finish.Click += async (_, _) => await Finish();
        _edit.Click += async (_, _) => { if (Selected() is { } p) await Edit(p); };
        _delete.Click += async (_, _) =>
        {
            if (Selected() is not { } p) return;
            if (!await Dialogs.YesNo(this, $"Delete the hunt \"{p.Name}\"? Its timer and notes are lost (the encounter log itself stays).", "Hunts")) return;
            HuntProfiles.Delete(p.Id);
            _selected = null;
            Fill();
        };
        _stats.Click += (_, _) => { if (Selected() is { } p) new HuntStatsWindow(profileId: p.Id).Show(Dialogs.Owner(this)!); };
        _notes.FontStyle = FontStyle.Italic;
        _detail.Children.Add(new StackPanel { Spacing = 3, Children = { _name, _meta } });
        _detail.Children.Add(new WrapPanel { ItemSpacing = 10, LineSpacing = 10, Children = { Skin.Stat("hunting time", _time), Skin.Stat("encounters", _encounters), Skin.Stat("started", _dates) } });
        _detail.Children.Add(_state);
        _detail.Children.Add(_notes);
        _detail.Children.Add(Skin.Wrap(_activate, _timer, _plusOne, _finish, Skin.More(_edit, _stats, _delete)));
        var first = new FancyButton("Start your first hunt", Skin.GlyphSparkle, Skin.Accent);
        first.Click += async (_, _) => await NewHunt();
        _empty.Children.Add(Skin.H2("No hunts yet"));
        _empty.Children.Add(Skin.MutedText("A hunt starts by itself when a bot hunts a game. Make one yourself to time a hunt you play by hand, or to set its target Pokémon."));
        _empty.Children.Add(Skin.Wrap(first));
        _detailBox = new Border
        {
            Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(20, 18), VerticalAlignment = VerticalAlignment.Top,
            Child = new Panel { Children = { _detail, _empty } },
        };

        // ---- the hunts on the left, the chosen one on the right
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("380,20,*") };
        var list = new ScrollViewer { Content = _list, Padding = new Thickness(0, 0, 12, 0) };
        var detail = new ScrollViewer { Content = _detailBox };
        Grid.SetColumn(detail, 2);
        grid.Children.Add(list);
        grid.Children.Add(detail);
        DockPanel.SetDock(header, Dock.Top);
        Content = new DockPanel { Margin = new Thickness(32, 26, 32, 24), MaxWidth = 1300, HorizontalAlignment = HorizontalAlignment.Left, Children = { header, grid } };

        // the clock and hunt changes refresh the page while it's shown
        Action changed = () => Dispatcher.UIThread.Post(Fill);
        _clock.Tick += (_, _) => Fill();
        AttachedToVisualTree += (_, _) =>
        {
            HuntProfiles.Changed += changed;
            _clock.Start();
            if (_selected == null)
            {
                var all = Ordered();
                _selected = (all.FirstOrDefault(p => p.GameId == _gameId && p.State == HuntState.Active) ?? all.FirstOrDefault())?.Id;
            }
            Fill();
        };
        DetachedFromVisualTree += (_, _) => { HuntProfiles.Changed -= changed; _clock.Stop(); };
    }

    /// <summary>The hunts in a window of their own (from a game's Hunt tab, which keeps running behind it).</summary>
    public static void ShowWindow(Control owner, string? gameId)
    {
        new Window
        {
            Title = "ShinyForge - hunts", Icon = App.Icon, Width = 1180, Height = 680, MinWidth = 900, MinHeight = 460,
            Background = Skin.B(Skin.Bg), WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new HuntsPage(gameId),
        }.Show(Dialogs.Owner(owner)!);
    }

    private static List<HuntProfile> Ordered() => HuntProfiles.All.OrderBy(p => p.State).ThenByDescending(p => p.Started ?? p.Created).ToList();

    private HuntProfile? Selected() => _selected == null ? null : HuntProfiles.Get(_selected);

    private void Fill()
    {
        var all = Ordered();
        if (_selected != null && all.All(p => p.Id != _selected)) _selected = all.FirstOrDefault()?.Id;
        _huntedBy = all.Select(p => p.Game).OfType<Game>().DistinctBy(g => g.Id).ToDictionary(g => g.Id, HuntProfiles.HuntedBy);
        // the list is made again only when hunts come, go or change group; otherwise its texts are updated
        var key = string.Join("|", all.Select(p => p.Id + p.State));
        if (key != _shownKey)
        {
            _shownKey = key;
            _list.Children.Clear();
            _rows.Clear();
            HuntState? group = null;
            foreach (var p in all)
            {
                if (p.State != group)
                {
                    group = p.State;
                    _list.Children.Add(Skin.Section(p.State switch { HuntState.Active => "Active", HuntState.Paused => "Paused", _ => "Finished" }, _list.Children.Count == 0 ? 0 : 14));
                }
                _list.Children.Add(MakeRow(p));
            }
            if (all.Count == 0) _list.Children.Add(Skin.MutedText("Your hunts appear here."));
        }
        foreach (var p in all) UpdateRow(p);
        UpdateDetail();
    }

    private Border MakeRow(HuntProfile p)
    {
        var name = Skin.T("", 13.5, Skin.Text, FontWeight.SemiBold, false);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var line = Skin.Small("");
        line.TextWrapping = TextWrapping.NoWrap;
        line.TextTrimming = TextTrimming.CharacterEllipsis;
        var right = Skin.T("", 12.5, Skin.Muted, FontWeight.Normal, false);
        right.VerticalAlignment = VerticalAlignment.Center;
        right.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(right, Dock.Right);
        var box = new Border
        {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(14, 9), Cursor = new Cursor(StandardCursorType.Hand),
            Child = new DockPanel { Children = { right, new StackPanel { Spacing = 2, Children = { name, line } } } },
        };
        var id = p.Id;
        box.PointerReleased += (_, _) => { _selected = id; Fill(); };
        _rows[id] = (box, name, line, right);
        return box;
    }

    private void UpdateRow(HuntProfile p)
    {
        if (!_rows.TryGetValue(p.Id, out var r)) return;
        var enc = Count(p);
        r.Name.Text = p.Name;
        r.Name.Foreground = Skin.B(p.State == HuntState.Finished && p.FoundSpecies.Length > 0 ? Skin.Gold : Skin.Text);
        var live = p.State == HuntState.Active && HuntedBy(p) != null;
        r.Line.Text = (live ? "● hunting now  •  " : "") + $"{p.GameTitle}  •  {(p.Target.Length > 0 ? p.Target : "any shiny")}  •  {enc.Count:N0} encounters";
        r.Line.Foreground = Skin.B(live ? Skin.Good : Skin.Muted);
        r.Right.Text = p.State == HuntState.Finished && p.FoundSpecies.Length > 0 ? "★ " + p.FoundSpecies : HuntProfiles.Format(p.Time);
        r.Right.Foreground = Skin.B(p.State == HuntState.Active ? Skin.Good : p.State == HuntState.Finished ? Skin.Gold : Skin.Muted);
        var sel = p.Id == _selected;
        r.Box.Background = Skin.B(sel ? Skin.PanelHi : Skin.Panel);
        r.Box.BorderBrush = Skin.B(sel ? Skin.Accent : Skin.Border);
    }

    private string? HuntedBy(HuntProfile p) => p.GameId is { } id && _huntedBy.TryGetValue(id, out var by) ? by : null;

    private (int Count, int Shinies) Count(HuntProfile p)
    {
        if (_encounterCache.TryGetValue(p.Id, out var c) && (DateTime.Now - c.At).TotalSeconds < 10) return (c.Count, c.Shinies);
        var n = HuntProfiles.Encounters(p, out var shinies);
        _encounterCache[p.Id] = (n, shinies, DateTime.Now);
        return (n, shinies);
    }

    private void UpdateDetail()
    {
        var p = Selected();
        _detail.IsVisible = p != null;
        _empty.IsVisible = p == null;
        foreach (var b in new[] { _activate, _timer, _plusOne, _finish, _edit, _delete, _stats }) b.IsEnabled = p != null;
        if (p == null) return;
        _activate.Text = p.State == HuntState.Active ? "Pause hunt" : p.State == HuntState.Finished ? "Reopen" : "Make active";
        _activate.Glyph = p.State == HuntState.Active ? Skin.GlyphStop : Skin.GlyphPlay;
        _timer.Text = p.TimerRunning ? "Stop timer" : "Start timer";
        _timer.IsEnabled = _plusOne.IsEnabled = _finish.IsEnabled = p.State != HuntState.Finished;
        // a game with a bot counts by itself even before its bot has written a log; the log is what statistics and counting read
        var by = HuntedBy(p);
        var bot = by != null || (p.Game is { } g && GameTile.HasBot(g));
        var log = p.Game is { } lg && HuntStats.SourceFor(lg) != null;
        _stats.IsEnabled = log;
        var enc = Count(p);
        _name.Text = p.Name;
        _meta.Text = $"Pokémon {p.GameTitle}  •  {(p.Target.Length > 0 ? "hunting " + p.Target : "any shiny")}" +
                     (p.State == HuntState.Finished && p.FoundSpecies.Length > 0 ? $"  •  ★ found {p.FoundSpecies}" : "");
        _time.Text = HuntProfiles.Format(p.Time);
        _encounters.Text = $"{enc.Count:N0}" + (enc.Shinies > 0 ? $"  ({enc.Shinies} shiny)" : "");
        _dates.Text = p.Started is { } s ? $"{s:yyyy-MM-dd}" : "not yet";
        _state.Text =
            (p.State == HuntState.Active
                ? by != null ? $"Hunting now - {by} is hunting this game, so the timer is running." :
                  p.TimerRunning ? "Active - the timer is running (started by hand)." : bot ? "Active - the timer runs while this game's bot is hunting." : "Active - no bot hunts this game, so use Start timer while you hunt."
                : p.State == HuntState.Paused ? "Paused - make it active to continue where you left off." : $"Finished {p.Finished:yyyy-MM-dd HH:mm}.") +
            (p.Calendar is { } c ? $" {HuntProfiles.Format(c)} from start to {(p.Finished != null ? "finish" : "now")}." : "") +
            $" Encounters are {(log ? "read from the bot's log" : "counted by hand (+1 encounter)")}.";
        _state.Foreground = Skin.B(p.State == HuntState.Active ? Skin.Good : Skin.Text);
        _notes.Text = p.Notes;
        _notes.IsVisible = p.Notes.Length > 0;
    }

    private async Task NewHunt()
    {
        var d = new HuntProfileEditWindow(null, _gameId);
        if (!await d.ShowDialog<bool>(Dialogs.Owner(this)!) || d.Game == null) return;
        var p = HuntProfiles.Create(d.HuntName, d.Game, d.Target, d.MakeActive);
        HuntProfiles.Edit(p.Id, x => x.Notes = d.Notes);
        _selected = p.Id;
        Fill();
    }

    private async Task Edit(HuntProfile p)
    {
        var d = new HuntProfileEditWindow(p, p.GameId);
        if (!await d.ShowDialog<bool>(Dialogs.Owner(this)!) || d.Game == null) return;
        HuntProfiles.Edit(p.Id, x => { x.Name = d.HuntName; x.Target = d.Target; x.Notes = d.Notes; x.GameId = d.Game.Id; x.Seconds = d.Seconds ?? x.Seconds; });
        if (d.MakeActive && p.State != HuntState.Active) HuntProfiles.Activate(p.Id);
        _encounterCache.Remove(p.Id);
        Fill();
    }

    private async Task Finish()
    {
        if (Selected() is not { } p) return;
        var species = p.Target;
        if (species.Length == 0)
        {
            var d = new HuntProfileEditWindow(null, null, askSpecies: true);
            if (!await d.ShowDialog<bool>(Dialogs.Owner(this)!)) return;
            species = d.Target;
        }
        HuntProfiles.Finish(p.Id, species);
        Fill();
        var done = HuntProfiles.Get(p.Id)!;
        await Dialogs.Info(this, $"{done.Name}: {(species.Length > 0 ? "★ " + species : "finished")}\n\nHunting time: {HuntProfiles.Format(done.Time)}\n" +
                                 $"Started {done.Started:yyyy-MM-dd HH:mm}, finished {done.Finished:yyyy-MM-dd HH:mm}" +
                                 (done.Calendar is { } c ? $" ({HuntProfiles.Format(c)})" : ""), "Hunt finished");
    }
}

/// <summary>New / edit hunt (or, with askSpecies, only "which shiny did you find?").</summary>
public sealed class HuntProfileEditWindow : Window
{
    private readonly TextBox _name = Skin.Input("", 360);
    private readonly ComboBox _game;
    private readonly TextBox _target = Skin.Input("", 360);
    private readonly TextBox _notes = Skin.Input("", 360);
    private readonly TextBox _time = Skin.Input("", 120);
    private readonly CheckBox _activate = Skin.Check("Make it the active hunt of its game", true);

    public Game? Game => _game.SelectedIndex >= 0 ? GameCatalog.All[_game.SelectedIndex] : null;
    public string Target => _target.Text?.Trim() ?? "";
    public string HuntName => (_name.Text?.Trim() ?? "") is { Length: > 0 } n ? n : $"{(Target.Length > 0 ? Target : "Shiny")} hunt ({Game?.Title})";
    public string Notes => _notes.Text?.Trim() ?? "";
    public bool MakeActive => _activate.IsChecked == true;
    public double? Seconds { get; private set; }

    public HuntProfileEditWindow(HuntProfile? p, string? gameId, bool askSpecies = false)
    {
        Title = askSpecies ? "Hunt finished" : p == null ? "New hunt" : "Edit hunt";
        Icon = App.Icon;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var titles = GameCatalog.All.Select(g => $"{g.Title}  ({g.PlatformLabel})").ToList();
        var gi = Array.FindIndex(GameCatalog.All, g => g.Id == (p?.GameId ?? gameId));
        _game = Skin.Combo(titles, titles[Math.Max(0, gi)], 360);
        _target.PlaceholderText = "e.g. Deoxys - empty = any shiny";
        _notes.AcceptsReturn = true;
        _notes.Height = 60;
        _time.PlaceholderText = "h:mm:ss";
        if (p != null)
        {
            _name.Text = p.Name; _target.Text = p.Target; _notes.Text = p.Notes;
            _time.Text = $"{(int)p.Time.TotalHours}:{p.Time.Minutes:00}:{p.Time.Seconds:00}";
            _activate.IsChecked = p.State == HuntState.Active;
        }
        var ok = new FancyButton("OK", Skin.GlyphCheck, Skin.Accent);
        var cancel = new FancyButton("Cancel", Skin.GlyphStop, Skin.PanelHi);
        ok.Click += (_, _) =>
        {
            var parts = (_time.Text ?? "").Trim().Split(':');
            if (p != null && parts.Length == 3 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m) && int.TryParse(parts[2], out var s) &&
                h >= 0 && m is >= 0 and < 60 && s is >= 0 and < 60)
                Seconds = h * 3600 + m * 60 + s;
            Close(true);
        };
        cancel.Click += (_, _) => Close(false);
        var form = new StackPanel { Spacing = 6, Margin = new Thickness(16) };
        void Row(string label, Control c) => form.Children.Add(new StackPanel { Spacing = 2, Children = { Skin.Small(label), c } });
        if (askSpecies)
        {
            _target.PlaceholderText = "";
            Row("Which shiny did you find? (leave empty if you gave up)", _target);
        }
        else
        {
            Row("Name", _name);
            Row("Game", _game);
            Row("Target Pokémon", _target);
            Row("Notes", _notes);
            if (p != null) Row("Hunting time", _time);
            form.Children.Add(_activate);
        }
        form.Children.Add(Skin.Row(ok, cancel));
        Content = form;
    }
}

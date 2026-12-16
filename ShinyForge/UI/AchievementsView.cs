using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.Achievements;

namespace ShinyForge.UI;

/// <summary>
/// The Achievements tab: every game, with ShinyForge's own achievements (3DS / Switch games: tracked from the saves, the
/// live game and the hunters) or the player's RetroAchievements progress (Game Boy to DS). What's done and what's still to
/// do, with progress bars. Also opens as its own window (Pop out).
/// </summary>
public sealed class AchievementsView : UserControl, IDisposable
{
    private readonly bool _popout;
    private readonly StackPanel _games = new() { Spacing = 4 };
    private readonly ContentControl _detail = new();
    private readonly TextBlock _totals = Skin.T("", 13, Skin.Muted);
    private readonly TextBlock _status = Skin.Small("");
    private object? _selected;          // AchievementSet or Game (RetroAchievements)
    private int _filter;                // 0 all, 1 still to do, 2 completed
    private int _tier = -1;             // -1 all tiers
    private readonly Action _changed;
    private static readonly Dictionary<string, Bitmap?> Badges = new();
    private static readonly HttpClient Http = WebClients.Make(TimeSpan.FromSeconds(15), githubJson: false);

    public static Color TierColor(Tier t) => t switch
    {
        Tier.Bronze => Color.FromRgb(205, 127, 50),
        Tier.Silver => Color.FromRgb(196, 204, 216),
        Tier.Gold => Color.FromRgb(255, 196, 46),
        _ => Color.FromRgb(150, 170, 255),
    };

    public AchievementsView(bool popout = false, string? selectGame = null)
    {
        _popout = popout;
        var check = new FancyButton("Check now", Skin.GlyphSync, Skin.Accent);
        check.Click += async (_, _) => await CheckNow();
        var pop = new FancyButton("Pop out", Skin.GlyphSparkle, Skin.PanelHi) { IsVisible = !popout };
        pop.Click += (_, _) => AchievementsWindow.ShowOrFocus();
        var stream = new FancyButton("Stream pop-ups", Skin.GlyphRecord, Skin.PanelHi);
        stream.Click += async (_, _) => await SetUpStream();
        var test = new FancyButton("Test pop-up", Skin.GlyphStar, Skin.PanelHi);
        test.Click += (_, _) => AchievementTracker.Push("Test Achievement", "This is how an unlocked achievement looks - in ShinyForge and on your stream.", Tier.Gold, "ShinyForge", points: 90);
        var ra = new FancyButton("RetroAchievements account", Skin.GlyphGame, Skin.PanelHi);
        ra.Click += async (_, _) => { await RaAccountWindow.Ask(this); Refresh(); };
        var s = AppSettings.Current;
        var track = Skin.Check("Track achievements", s.AchievementsEnabled);
        track.IsCheckedChanged += (_, _) => { s.AchievementsEnabled = track.IsChecked == true; s.Save(); AchievementTracker.Start(); RetroAchievements.StartWatching(); };
        var popups = Skin.Check("Pop-ups", s.AchievementPopups);
        popups.IsCheckedChanged += (_, _) => { s.AchievementPopups = popups.IsChecked == true; s.Save(); };
        var sound = Skin.Check("Sound", s.AchievementSound);
        sound.IsCheckedChanged += (_, _) => { s.AchievementSound = sound.IsChecked == true; s.Save(); };
        var top = Skin.Check("Keep on top", false) ;
        top.IsVisible = popout;
        top.IsCheckedChanged += (_, _) => { if (TopLevel.GetTopLevel(this) is Window w) w.Topmost = top.IsChecked == true; };

        var head = new StackPanel
        {
            Margin = new Thickness(popout ? 14 : 28, 14, 20, 6), Spacing = 6,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { Skin.Title("Achievements"), _totals } },
                Skin.Small("Bronze, Silver, Gold and Platinum achievements for every 3DS and Switch Pokémon game (and FireRed / LeafGreen on the Switch), " +
                           "earned from your saves, the live game and ShinyForge's hunters - plus your RetroAchievements for the Game Boy to DS games."),
                Skin.Wrap(check, pop, stream, test, ra),
                Skin.Wrap(track, popups, sound, top),
                _status,
            },
        };
        _totals.VerticalAlignment = VerticalAlignment.Center;

        var left = new ScrollViewer { Content = _games, Width = 300, Padding = new Thickness(popout ? 10 : 24, 4, 8, 12) };
        var right = new ScrollViewer { Content = _detail, Padding = new Thickness(8, 4, 20, 20), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(head);
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;

        _changed = () => Dispatcher.UIThread.Post(Refresh);
        _raChanged = () => Dispatcher.UIThread.Post(RefreshList);
        AchievementTracker.Changed += _changed;
        RetroAchievements.SummariesChanged += _raChanged;
        // the RetroAchievements games' numbers: read in the background when they're older than 15 minutes
        _ = RetroAchievements.RefreshSummariesAsync(RaGames, TimeSpan.FromMinutes(15));
        _selected = selectGame == null ? AchievementSets.All[0]
            : AchievementSets.ForGame(selectGame) is { } chosen ? chosen : GameCatalog.Get(selectGame);
        Refresh();
    }

    public void Dispose()
    {
        AchievementTracker.Changed -= _changed;
        RetroAchievements.SummariesChanged -= _raChanged;
    }

    private readonly Action _raChanged;
    private bool _scrolled;

    /// <summary>The games whose achievements are on RetroAchievements (no ShinyForge set).</summary>
    private static List<Game> RaGames => GameCatalog.All.Where(x => AchievementSets.ForGame(x.Id) == null && RetroAchievements.ConsoleId(x.Platform) != null).ToList();

    private async Task CheckNow()
    {
        _status.Text = "Checking every game's save...";
        if (_selected is AchievementSet set)
        {
            var lines = new List<string>();
            foreach (var id in set.GameIds)
                lines.Add(await AchievementTracker.CheckGameAsync(GameCatalog.Get(id), force: true));
            _status.Text = string.Join("   ", lines.Distinct());
        }
        else
        {
            await AchievementTracker.CheckAllAsync(force: true);
            _status.Text = "Every game checked.";
        }
        Refresh();
    }

    private async Task SetUpStream()
    {
        var s = AppSettings.Current;
        if (!s.OverlayEnabled) { s.OverlayEnabled = true; s.Save(); WebServer.Apply(); }
        else if (!WebServer.Running) WebServer.Apply();
        var url = WebServer.AchievementsUrl;
        if (StreamlabsService.IsOpen)
        {
            try
            {
                var report = await Task.Run(() => { using var sl = StreamlabsService.Connect(); return sl.AddAchievementOverlay(url); });
                await Dialogs.Info(this, "Achievement pop-ups are on your stream:\n\n" + string.Join("\n", report) +
                    $"\n\nThey show at the bottom right of every scene. Move or resize \"{StreamlabsService.AchievementSourceName}\" in Streamlabs if you like - " +
                    "ShinyForge leaves it where you put it. Press Test pop-up to see one.", "Stream pop-ups");
                return;
            }
            catch (Exception e) { await Dialogs.Info(this, "Streamlabs didn't take the pop-ups: " + e.Message, "Stream pop-ups"); return; }
        }
        try { await TopLevel.GetTopLevel(this)!.Clipboard!.SetTextAsync(url); } catch { }
        await Dialogs.Info(this, "Open Streamlabs Desktop and press Stream pop-ups again - ShinyForge adds them to every scene by itself.\n\n" +
                                 $"For OBS or another program: add a Browser source with this address (copied), {StreamlabsService.AchievementW} x {StreamlabsService.AchievementH}:\n{url}", "Stream pop-ups");
    }

    // ================================================================== the list of games
    private void Refresh()
    {
        RefreshList();
        ShowDetail();
    }

    private void RefreshList()
    {
        var sets = AchievementSets.All;
        int done = sets.Sum(AchievementTracker.Count), total = sets.Sum(x => x.List.Count), pts = sets.Sum(AchievementTracker.Points);
        var ra = RetroAchievements.Linked ? RaGames.Select(RetroAchievements.SummaryOf).Where(x => x != null).ToList() : new();
        _totals.Text = $"{done} of {total} earned  •  {pts:N0} points" +
                       (ra.Count > 0 ? $"   |   RetroAchievements: {ra.Sum(x => x!.Earned)} of {ra.Sum(x => x!.Total)}  •  {ra.Sum(x => x!.Points):N0} points" : "");
        _games.Children.Clear();
        _games.Children.Add(Header("SHINYFORGE ACHIEVEMENTS"));
        foreach (var set in sets)
        {
            var g = GameCatalog.Get(set.GameIds[0]);
            var n = AchievementTracker.Count(set);
            _games.Children.Add(Entry(set, set.Title, $"{n} / {set.List.Count}  •  {AchievementTracker.Points(set):N0} pts", n / (double)set.List.Count, g));
        }
        _games.Children.Add(Header("RETROACHIEVEMENTS"));
        foreach (var g in RaGames)
        {
            var s = RetroAchievements.Linked ? RetroAchievements.SummaryOf(g) : null;
            _games.Children.Add(s is { Total: > 0 }
                ? Entry(g, "Pokémon " + g.Title, $"{s.Earned} / {s.Total}  •  {s.Points:N0} of {s.TotalPoints:N0} pts", s.Earned / (double)s.Total, g)
                : Entry(g, "Pokémon " + g.Title, g.PlatformLabel + (RetroAchievements.Linked ? "" : "  •  sign in"), null, g));
        }
    }

    private static TextBlock Header(string text)
    {
        var t = Skin.T(text, 12, Skin.Gold, FontWeight.SemiBold);
        t.Margin = new Thickness(4, 10, 0, 2);
        return t;
    }

    private Control Entry(object key, string title, string sub, double? progress, Game g)
    {
        var sel = Equals(key, _selected);
        var stripe = new Border
        {
            Width = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 10, 0),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Skin.FromDrawing(g.Color1), 0), new GradientStop(Skin.FromDrawing(g.Color2), 1) },
            },
        };
        var text = new StackPanel { Spacing = 2, Children = { Skin.T(title, 13.5, Skin.Text, FontWeight.SemiBold), Skin.Small(sub) } };
        if (progress is { } p)
            text.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = p, Height = 5, MinHeight = 5, Foreground = Skin.B(p >= 1 ? Skin.Gold : Skin.Accent2), Background = Skin.B(Skin.Bg) });
        var row = new Border
        {
            Background = Skin.B(sel ? Skin.PanelHi : Skin.Panel), BorderBrush = Skin.B(sel ? Skin.Accent : Skin.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 7), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Child = new DockPanel { Children = { stripe, text } },
        };
        DockPanel.SetDock(stripe, Dock.Left);
        row.PointerReleased += (_, _) => { _selected = key; Refresh(); };
        // the page opened on a game further down (the RetroAchievements ones): the list scrolls to it once
        if (sel && !_scrolled) { _scrolled = true; row.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => row.BringIntoView(), DispatcherPriority.Background); }
        return row;
    }

    // ================================================================== one game
    private void ShowDetail()
    {
        if (_selected is AchievementSet set) _detail.Content = SetDetail(set);
        else if (_selected is Game g) _detail.Content = RaDetail(g);
    }

    private Control SetDetail(AchievementSet set)
    {
        var col = new StackPanel { Spacing = 8 };
        var n = AchievementTracker.Count(set);
        col.Children.Add(Skin.H2(set.Title));
        col.Children.Add(new ProgressBar { Minimum = 0, Maximum = set.List.Count, Value = n, Height = 10, Foreground = Skin.B(Skin.Gold), Background = Skin.B(Skin.Panel) });
        var tiers = new WrapPanel();
        foreach (var t in Enum.GetValues<Tier>())
        {
            var all = set.List.Count(a => a.Tier == t);
            var got = set.List.Count(a => a.Tier == t && AchievementTracker.IsUnlocked(a));
            tiers.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 18, 0),
                Children = { Medal(t, 18, true, false), Skin.T($"{t}  {got} / {all}", 13, Skin.Text, wrap: false) },
            });
        }
        col.Children.Add(tiers);
        var src = AchievementTracker.SourceOf(set);
        col.Children.Add(Skin.Small(src != null
            ? $"Last read from {src}. Achievements update by themselves whenever ShinyForge sees a newer save" +
              (set.GameIds.Any(id => GameCatalog.Get(id).Bot == BotKind.FrlgSwitch) ? " (or the live game on your Switch)."
               : set.GameIds.Any(id => GameCatalog.Get(id).Platform == Platform.N3DS) ? " (or the game running on your 3DS with ShinyForge Link, while no 3DS bot uses it)." : ".")
            : "Not read yet: on the game's page set its game folder (Saves tab) or choose its save (Collection tab), then press Check now. " +
              "Switch saves come from Checkpoint / JKSV backups (Find in Checkpoint, or the SD card / FTP). " +
              "3DS games are also read live: open the game on the 3DS with ShinyForge Link running (and no 3DS bot using it)."));

        var filter = Skin.Combo(new[] { "All", "Still to do", "Completed" }, null, 160);
        filter.SelectedIndex = _filter;
        filter.SelectionChanged += (_, _) => { _filter = filter.SelectedIndex; ShowDetail(); };
        var tier = Skin.Combo(new[] { "Every tier", "Bronze", "Silver", "Gold", "Platinum" }, null, 160);
        tier.SelectedIndex = _tier + 1;
        tier.SelectionChanged += (_, _) => { _tier = tier.SelectedIndex - 1; ShowDetail(); };
        var reset = new FancyButton("Read again", Skin.GlyphSync, Skin.PanelHi);
        reset.Click += async (_, _) =>
        {
            if (!await Dialogs.YesNo(this, $"Forget the {set.Title} achievements and read them again from the save? What's done is recorded again quietly.", "Achievements")) return;
            AchievementTracker.Reset(set);
            await CheckNow();
        };
        col.Children.Add(Skin.Wrap(filter, tier, reset));

        var list = set.List.Where(a => (_tier < 0 || (int)a.Tier == _tier)
                                       && (_filter == 0 || (_filter == 2) == AchievementTracker.IsUnlocked(a)))
            .OrderBy(a => AchievementTracker.IsUnlocked(a) ? 0 : 1).ThenBy(a => a.Tier).ToList();
        foreach (var a in list) col.Children.Add(Row(a));
        if (list.Count == 0) col.Children.Add(Skin.MutedText(_filter == 2 ? "Nothing earned here yet." : "Everything here is done!"));
        return col;
    }

    private static Control Row(Achievement a)
    {
        var when = AchievementTracker.WhenUnlocked(a);
        var done = when != null;
        var p = AchievementTracker.LastProgress(a);
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(Skin.T(a.Name, 14.5, done ? Skin.Text : Skin.Lighter(Skin.Muted, 0.15), FontWeight.SemiBold));
        text.Children.Add(Skin.T(a.Description, 12.5, Skin.Muted));
        if (!done && p is { Need: > 1 } pr)
        {
            text.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children =
                {
                    new ProgressBar { Minimum = 0, Maximum = pr.Need, Value = pr.Have, Width = 220, Height = 6, MinHeight = 6, Foreground = Skin.B(TierColor(a.Tier)), Background = Skin.B(Skin.Bg), VerticalAlignment = VerticalAlignment.Center },
                    Skin.Small($"{pr.Have:N0} / {pr.Need:N0}"),
                },
            });
        }
        var right = Skin.Small(done ? $"Earned {when:d}" : $"{a.Tier}  •  {Achievement.Points(a.Tier)} pts", done ? Skin.Good : null);
        right.VerticalAlignment = VerticalAlignment.Center;
        right.TextWrapping = TextWrapping.NoWrap;
        var medal = Medal(a.Tier, 46, done, true);
        var dock = new DockPanel { Children = { medal, right, text } };
        DockPanel.SetDock(medal, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        medal.Margin = new Thickness(0, 0, 14, 0);
        right.Margin = new Thickness(12, 0, 0, 0);
        return new Border
        {
            Background = Skin.B(done ? Skin.PanelHi : Skin.Panel), BorderBrush = Skin.B(done ? Skin.Darker(TierColor(a.Tier), 0.35) : Skin.Border),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9), Child = dock,
        };
    }

    /// <summary>A round medal in the tier's colour (grey while still to do).</summary>
    public static Control Medal(Tier t, double size, bool earned, bool star)
    {
        var c = earned ? TierColor(t) : Color.FromRgb(70, 66, 96);
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(new Ellipse
        {
            Fill = new RadialGradientBrush
            {
                Center = new RelativePoint(0.35, 0.3, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.35, 0.3, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Skin.Lighter(c, 0.55), 0), new GradientStop(c, 0.55), new GradientStop(Skin.Darker(c, 0.45), 1) },
            },
            Stroke = Skin.B(Skin.Darker(c, 0.3)), StrokeThickness = 1.5,
        });
        if (star)
            g.Children.Add(new TextBlock
            {
                Text = earned ? "★" : "☆", FontSize = size * 0.5, Foreground = earned ? Skin.B(Color.FromArgb(230, 255, 255, 255)) : Skin.B(Skin.Muted),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
        return g;
    }

    // ================================================================== RetroAchievements
    private Control RaDetail(Game g)
    {
        var col = new StackPanel { Spacing = 8 };
        col.Children.Add(Skin.H2("Pokémon " + g.Title));
        col.Children.Add(Skin.Small($"{g.PlatformLabel} games have their achievements on RetroAchievements (retroachievements.org): they unlock while you play " +
                                    "in an emulator that supports RetroAchievements (RetroArch, BizHawk...) and you're logged in to your account there. " +
                                    "FullDex, mGBA and real cartridges don't register them." +
                                    (ShinyForge.Services.Emulator.RetroArchService.Supports(g) ? " ShinyForge's own emulator does: the game's Play tab plays your ROM with your save, signed in to your account." : "")));
        if (ShinyForge.Services.Emulator.RetroArchService.Supports(g))
        {
            var play = new FancyButton("Play in ShinyForge", Skin.GlyphPlay, Skin.Accent);
            play.Click += (_, _) => { GamePage.ShowPlayTabNext(g.Id); App.MainWindow?.OpenGame(g); };
            col.Children.Add(Skin.Wrap(play));
        }
        var site = new FancyButton("Open RetroAchievements", Skin.GlyphGame, Skin.Accent);
        site.Click += (_, _) => Browser.Open(RetroAchievements.LoginUrl);
        var emus = new FancyButton("Which emulators?", Skin.GlyphHelp, Skin.PanelHi);
        emus.Click += (_, _) => Browser.Open(RetroAchievements.EmulatorsUrl);
        if (!RetroAchievements.Linked)
        {
            var link = new FancyButton("Link my account", Skin.GlyphCheck, Skin.Accent2);
            link.Click += async (_, _) => { await RaAccountWindow.Ask(this); Refresh(); };
            var join = new FancyButton("Create a free account", Skin.GlyphSparkle, Skin.PanelHi);
            join.Click += (_, _) => Browser.Open(RetroAchievements.SignUpUrl);
            col.Children.Add(new Border
            {
                Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(Skin.Warn), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14),
                Child = Skin.Column(8,
                    Skin.T("You need to log in to RetroAchievements for your achievements to register.", 14, Skin.Warn, FontWeight.SemiBold),
                    Skin.T("1. Open RetroAchievements and log in (or create a free account).\n2. Log in to the same account in your emulator " +
                           "(RetroArch: Settings → Achievements).\n3. Press Link my account here and enter your user name and Web API key " +
                           "(retroachievements.org → Settings → Authentication) so ShinyForge can show your progress and pop-ups.", 13, Skin.Text),
                    Skin.Wrap(site, join, link, emus)),
            });
            return col;
        }
        col.Children.Add(Skin.Wrap(site, emus));
        var loading = Skin.MutedText("Reading your RetroAchievements progress...");
        col.Children.Add(loading);
        _ = LoadRa(g, col, loading);
        return col;
    }

    private async Task LoadRa(Game g, StackPanel col, TextBlock loading)
    {
        try
        {
            var found = await RetroAchievements.FindGameAsync(g);
            if (found is not { } game) { loading.Text = "RetroAchievements has no achievement set for this game yet."; return; }
            var p = await RetroAchievements.ProgressAsync(game.Id);
            RetroAchievements.Remember(g, p);   // the list shows the same numbers
            if (!ReferenceEquals(_selected, g)) return;
            col.Children.Remove(loading);
            var open = new FancyButton("Open this game on RetroAchievements", Skin.GlyphGame, Skin.PanelHi);
            open.Click += (_, _) => Browser.Open(p.Url);
            col.Children.Add(Skin.T($"{p.Title}: {p.Earned} of {p.List.Count} earned  •  {p.List.Where(a => a.Earned != null).Sum(a => a.Points)} of {p.List.Sum(a => a.Points)} points", 14, Skin.Text, FontWeight.SemiBold));
            col.Children.Add(new ProgressBar { Minimum = 0, Maximum = Math.Max(1, p.List.Count), Value = p.Earned, Height = 10, Foreground = Skin.B(Skin.Gold), Background = Skin.B(Skin.Panel) });
            col.Children.Add(open);
            var list = p.List.Where(a => _filter == 0 || (_filter == 2) == (a.Earned != null)).ToList();
            var filter = Skin.Combo(new[] { "All", "Still to do", "Completed" }, null, 160);
            filter.SelectedIndex = _filter;
            filter.SelectionChanged += (_, _) => { _filter = filter.SelectedIndex; ShowDetail(); };
            col.Children.Add(filter);
            foreach (var a in list) col.Children.Add(RaRow(a));
        }
        catch (Exception e) { loading.Text = "Couldn't read RetroAchievements: " + e.Message; }
    }

    private static Control RaRow(RetroAchievements.RaAchievement a)
    {
        var img = new Image { Width = 46, Height = 46, Opacity = a.Earned != null ? 1 : 0.35, Margin = new Thickness(0, 0, 14, 0) };
        _ = LoadBadge(a.BadgeUrl, img);
        var right = Skin.Small(a.Earned is { } d ? $"Earned {d.ToLocalTime():d}{(a.Hardcore ? " (hardcore)" : "")}" : $"{a.Points} pts", a.Earned != null ? Skin.Good : null);
        right.VerticalAlignment = VerticalAlignment.Center;
        right.Margin = new Thickness(12, 0, 0, 0);
        var text = new StackPanel { Spacing = 2, Children = { Skin.T(a.Title, 14.5, Skin.Text, FontWeight.SemiBold), Skin.T(a.Description, 12.5, Skin.Muted) } };
        var dock = new DockPanel { Children = { img, right, text } };
        DockPanel.SetDock(img, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        return new Border { Background = Skin.B(a.Earned != null ? Skin.PanelHi : Skin.Panel), BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9), Child = dock };
    }

    private static async Task LoadBadge(string url, Image img)
    {
        try
        {
            Bitmap? bmp;
            lock (Badges) Badges.TryGetValue(url, out bmp);
            if (bmp == null)
            {
                var bytes = await Http.GetByteArrayAsync(url);
                bmp = new Bitmap(new MemoryStream(bytes));
                lock (Badges) Badges[url] = bmp;
            }
            img.Source = bmp;
        }
        catch { }
    }
}

/// <summary>The Achievements tab in its own window (Pop out), so it can sit next to the game or the stream.</summary>
public sealed class AchievementsWindow : Window
{
    private static AchievementsWindow? _open;

    public static void ShowOrFocus()
    {
        if (_open != null) { _open.Activate(); return; }
        _open = new AchievementsWindow();
        _open.Show();
    }

    private AchievementsWindow()
    {
        Title = "ShinyForge - achievements";
        Icon = App.Icon;
        Width = 1060; Height = 760; MinWidth = 760; MinHeight = 480;
        Background = Skin.B(Skin.Bg);
        var view = new AchievementsView(popout: true);
        Content = view;
        Closed += (_, _) => { view.Dispose(); _open = null; };
    }
}

/// <summary>Links a RetroAchievements account: user name + Web API key, checked with RetroAchievements before it's saved.</summary>
public sealed class RaAccountWindow : Window
{
    public static async Task Ask(Control owner)
    {
        var w = new RaAccountWindow();
        if (Dialogs.Owner(owner) is { } o) await w.ShowDialog(o); else w.Show();
        RetroAchievements.StartWatching();
    }

    private RaAccountWindow()
    {
        Title = "RetroAchievements account";
        Icon = App.Icon;
        Width = 560; SizeToContent = SizeToContent.Height;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var s = AppSettings.Current;
        var user = Skin.Input(s.RaUser, 320);
        var key = Skin.Input(s.RaApiKey, 320);
        key.PasswordChar = '•';
        var msg = Skin.Small("");
        var save = new FancyButton("Check and save", Skin.GlyphCheck, Skin.Accent);
        var unlink = new FancyButton("Unlink", Skin.GlyphStop, Skin.PanelHi) { IsVisible = RetroAchievements.Linked };
        var login = new FancyButton("Log in on RetroAchievements", Skin.GlyphGame, Skin.PanelHi);
        login.Click += (_, _) => Browser.Open(RetroAchievements.LoginUrl);
        var keyPage = new FancyButton("Where's my Web API key?", Skin.GlyphHelp, Skin.PanelHi);
        keyPage.Click += (_, _) => Browser.Open(RetroAchievements.KeyUrl);
        save.Click += async (_, _) =>
        {
            var u = (user.Text ?? "").Trim();
            var k = (key.Text ?? "").Trim();
            if (u.Length == 0 || k.Length == 0) { msg.Text = "Enter both your user name and your Web API key."; return; }
            msg.Text = "Checking with RetroAchievements...";
            if (await RetroAchievements.VerifyAsync(u, k) is { } problem) { msg.Text = problem; msg.Foreground = Skin.B(Skin.Bad); return; }
            s.RaUser = u; s.RaApiKey = k; s.Save();
            Close();
        };
        unlink.Click += (_, _) => { s.RaUser = ""; s.RaApiKey = ""; s.Save(); RetroAchievements.StopWatching(); Close(); };
        Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 10,
            Children =
            {
                Skin.H2("Link your RetroAchievements account"),
                Skin.T("Your achievements only register while you're logged in to RetroAchievements - on the website and in your emulator. " +
                       "ShinyForge reads your progress with your user name and Web API key (retroachievements.org → Settings → Authentication); " +
                       "it never sees your password.", 13, Skin.Text),
                Skin.Wrap(login, keyPage),
                Skin.Field(Skin.T("User name", 13, Skin.Text), user),
                Skin.Field(Skin.T("Web API key", 13, Skin.Text), key),
                msg,
                Skin.Wrap(save, unlink),
            },
        };
    }
}

/// <summary>
/// The in-app pop-up (Steam-style): bottom right of the screen, on top of everything, one at a time for 6 seconds.
/// The stream gets the same pop-ups through the overlay page (Stream pop-ups).
/// </summary>
public sealed class AchievementToast : Window
{
    private static readonly Queue<Toast> Queue = new();
    private static bool _showing;

    public static void Show(Toast t)
    {
        Queue.Enqueue(t);
        if (!_showing) Next();
    }

    private static void Next()
    {
        if (Queue.Count == 0) { _showing = false; return; }
        _showing = true;
        var w = new AchievementToast(Queue.Dequeue());
        w.Show();
    }

    private bool _preview;

    /// <summary>For the screenshots: a pop-up that doesn't take the next one from the queue.</summary>
    public static Window Preview(Toast t) => new AchievementToast(t) { _preview = true };

    private AchievementToast(Toast t)
    {
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        CanResize = false;
        Width = 440; Height = 112;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Control icon = t.IconUrl != null ? new Image { Width = 78, Height = 78 } : AchievementsView.Medal(t.Tier, 78, true, true);
        if (icon is Image img) _ = LoadIcon(t.IconUrl!, img);
        var top = t.Summary ? "ACHIEVEMENTS SYNCED" : t.Retro ? "RETROACHIEVEMENTS UNLOCKED" : $"ACHIEVEMENT UNLOCKED  •  {t.Tier.ToString().ToUpperInvariant()}";
        var text = new StackPanel
        {
            Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Skin.T(top + (t.Points > 0 ? $"  •  {t.Points} PTS" : ""), 10.5, Skin.Lighter(Skin.Accent, 0.5), FontWeight.SemiBold, false),
                new TextBlock { Text = t.Name, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Skin.B(Skin.Text), TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = t.Description, FontSize = 12, Foreground = Skin.B(Skin.Muted), TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = t.Game, FontSize = 11, Foreground = Skin.B(Skin.Darker(Skin.Muted, 0.15)), TextTrimming = TextTrimming.CharacterEllipsis },
            },
        };
        icon.Margin = new Thickness(0, 0, 14, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var dock = new DockPanel { Children = { icon, text } };
        DockPanel.SetDock(icon, Dock.Left);
        Content = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 10), BorderThickness = new Thickness(1.5),
            BorderBrush = Skin.B(t.Retro ? Skin.Accent2 : AchievementsView.TierColor(t.Tier)),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromArgb(245, 24, 22, 38), 0), new GradientStop(Color.FromArgb(245, 44, 36, 72), 1) },
            },
            Child = dock,
        };
        Opened += (_, _) =>
        {
            if (Screens.Primary is { } sc)
            {
                var wa = sc.WorkingArea;
                var scale = sc.Scaling;
                Position = new PixelPoint(wa.Right - (int)((Width + 18) * scale), wa.Bottom - (int)((Height + 18) * scale));
            }
            DispatcherTimer.RunOnce(() => { if (IsVisible) Close(); if (!_preview) Next(); }, TimeSpan.FromSeconds(6));
        };
    }

    private static async Task LoadIcon(string url, Image img)
    {
        try
        {
            using var h = WebClients.Make(TimeSpan.FromSeconds(10), githubJson: false);
            img.Source = new Bitmap(new MemoryStream(await h.GetByteArrayAsync(url)));
        }
        catch { }
    }
}

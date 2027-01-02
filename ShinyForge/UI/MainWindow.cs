using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>The main window: header with the tool buttons, a banner for problems/updates, the page area and a status bar.</summary>
public sealed class MainWindow : Window
{
    private readonly ContentControl _content = new();
    private readonly TextBlock _crumb = Skin.T("", 14, Skin.Text, FontWeight.SemiBold, false);
    private readonly FancyButton _back = new("Back", Skin.GlyphBack, Skin.PanelHi) { Height = 30 };
    private readonly Border _topBar = new() { IsVisible = false };
    private readonly TextBlock _status = Skin.T("Ready.", 11.5, Skin.Muted, wrap: false);
    private readonly TextBlock _health = Skin.T("● Checking...", 11.5, Skin.Muted, wrap: false);
    private readonly Border _banner = new() { IsVisible = false, Padding = new Thickness(16, 8) };
    private readonly Border _boardBanner = new() { IsVisible = false, Padding = new Thickness(16, 8) };
    private readonly Stack<(Func<Control> Factory, string Crumb)> _history = new();
    private readonly NavItem _navHome = new(Skin.GlyphHome, "Home"), _navGames = new(Skin.GlyphGame, "Games"),
        _navAchievements = new(Skin.GlyphStar, "Achievements"), _navTools = new(Skin.GlyphTools, "Tools & Updates"),
        _navHunts = new(Skin.GlyphSparkle, "Hunts"), _navSettings = new(Skin.GlyphSettings, "Settings"),
        _navTurbo = new(Skin.GlyphRepeat, "Turbo button");
    private readonly Border _runningBox = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8), Margin = new Thickness(0, 10, 0, 0), Cursor = new Cursor(StandardCursorType.Hand) };
    private readonly TextBlock _runningText = Skin.T("", 12, Skin.Good);
    private bool? _isSwitch;
    private bool _askingSwitchIp, _closeConfirmed, _requirementsChecked;

    /// <summary>What ran at the last look (every few seconds) - the sidebar and the Home page show it.</summary>
    public RunningNow LastRunning { get; private set; } = RunningNow.Nothing;
    public event Action<RunningNow>? RunningUpdated;

    public MainWindow()
    {
        Title = "ShinyForge" + (AppPaths.IsPortable ? "  (portable)" : "");
        Icon = App.Icon;
        Width = 1320; Height = 920;
        MinWidth = 1000; MinHeight = 700;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _status.TextTrimming = TextTrimming.CharacterEllipsis;

        // ---- sidebar: the program's sections; the things that open their own window sit with them
        var logo = new Image { Width = 32, Height = 32, Source = App.LoadBitmap(Path.Combine(AppPaths.AssetsDir, "ShinyForge.png")) };
        var name = Skin.T("ShinyForge", 17, Skin.Text, FontWeight.Bold, false);
        name.VerticalAlignment = VerticalAlignment.Center;
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(6, 2, 0, 18), Children = { logo, name } };
        _navHunts.Click += ShowHunts;
        var dex = new NavItem(Skin.GlyphLibrary, "DexTracker");
        // on a game's page: that game's save and Pokédex; elsewhere the National Dex
        dex.Click += async () =>
        {
            if (CurrentPage is GamePage gp) await gp.OpenDexTrackerForGame();
            else await OpenDexTracker(this, null);
        };
        var guide = new NavItem(Skin.GlyphHelp, "Guide");
        guide.Click += async () => await OpenUserGuide();
        var suggest = new NavItem(Skin.GlyphEdit, "Suggest a feature");
        suggest.Click += async () => await new SuggestWindow().ShowDialog(this);
        _navSettings.Click += ShowSettings;
        _navHome.Click += ShowHome;
        _navGames.Click += ShowGames;
        _navAchievements.Click += () => ShowAchievements();
        _navTools.Click += ShowTools;
        _navTurbo.Click += ShowTurbo;
        _runningBox.Child = _runningText;
        _runningBox.PointerReleased += (_, _) => ShowHome();
        var top = new StackPanel { Spacing = 2, Children = { brand, _navHome, _navGames, _navHunts, dex, _navAchievements, _navTurbo } };
        var bottom = new StackPanel { Spacing = 2, Children = { guide, suggest, _navTools, _navSettings, _runningBox } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        var sidebar = new Border
        {
            Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(10, 14), Width = 214, Child = new DockPanel { Children = { top, bottom } },
        };
        // a narrow window shows the sidebar's icons only (the names become tips)
        var navs = new[] { _navHome, _navGames, _navHunts, dex, _navAchievements, _navTurbo, guide, suggest, _navTools, _navSettings };
        sidebar.LayoutUpdated += (_, _) =>
        {
            var compact = Bounds.Width < 1180;
            if (name.IsVisible != compact) return;
            name.IsVisible = !compact;
            sidebar.Width = compact ? 62 : 214;
            sidebar.Padding = new Thickness(compact ? 8 : 10, 14);
            brand.Margin = new Thickness(compact ? 5 : 6, 2, 0, 18);
            _runningBox.IsVisible = !compact && LastRunning.Any;
            foreach (var n in navs) n.Compact = compact;
        };

        // ---- top bar over a page you got to from another (a game from the games list): Back and where you are
        _back.Click += (_, _) => GoBack();
        _crumb.VerticalAlignment = VerticalAlignment.Center;
        _crumb.TextTrimming = TextTrimming.CharacterEllipsis;
        _crumb.Margin = new Thickness(14, 0, 0, 0);
        DockPanel.SetDock(_back, Dock.Left);
        _topBar.Background = Skin.B(Skin.Bg);
        _topBar.BorderBrush = Skin.B(Skin.Border);
        _topBar.BorderThickness = new Thickness(0, 0, 0, 1);
        _topBar.Padding = new Thickness(16, 8);
        _topBar.Child = new DockPanel { Children = { _back, _crumb } };

        // ---- status bar
        _health.Cursor = new Cursor(StandardCursorType.Hand);
        _health.PointerReleased += (_, _) => ShowHealth();
        var mode = Skin.T($"v{AppInfo.Display}  •  {OsInfo.Name}  •  " + (AppPaths.IsPortable ? "Portable mode  •  data stored next to the program" : $"data in {AppPaths.DataDir}"), 11.5, Skin.Muted, wrap: false);
        var footerRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Children = { _health, mode } };
        DockPanel.SetDock(footerRight, Dock.Right);
        var footer = new Border { Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 5), Child = new DockPanel { Children = { footerRight, _status } } };

        var page = new DockPanel();
        DockPanel.SetDock(_topBar, Dock.Top);
        DockPanel.SetDock(_banner, Dock.Top);
        page.Children.Add(_banner);
        DockPanel.SetDock(_boardBanner, Dock.Top);
        page.Children.Add(_boardBanner);
        page.Children.Add(_topBar);
        page.Children.Add(_content);
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(footer);
        root.Children.Add(sidebar);
        root.Children.Add(page);
        Content = root;

        // ---- safety checks for the whole program
        HealthMonitor.Updated += () => Dialogs.Ui(UpdateHealthLabel);
        HealthMonitor.Problem += item => Dialogs.Ui(() => OnHealthProblem(item));
        HuntService.SwitchUnreachable += msg => Dialogs.Ui(async () => await AskNewSwitchIp(msg));
        Action updatesChanged = () => Dialogs.Ui(() => { RefreshUpdateBanner(); UpdateToolsBadge(); });
        DependencyService.UpdatesChanged += updatesChanged;
        Closed += (_, _) => DependencyService.UpdatesChanged -= updatesChanged;
        UpdateHealthLabel();

        // ---- hunt timer: counts each active hunt's time while its bot hunts (or its timer was started by hand)
        var huntClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        var ticking = false;
        huntClock.Tick += (_, _) =>
        {
            if (ticking) return;
            ticking = true;
            _ = Task.Run(() =>
            {
                try { HuntProfiles.Tick(); }
                catch (Exception ex) { AppPaths.Log("Hunt timer: " + ex.Message); }
                finally { ticking = false; }
            });
        };
        huntClock.Start();
        Action<string, bool> found = (species, shiny) =>
        {
            if (HuntProfiles.OnFound("python", species, shiny) is { } p)
                Dialogs.Ui(() => SetStatus($"★ Hunt \"{p.Name}\" finished: shiny {species} after {HuntProfiles.Format(p.Time)} of hunting."));
        };
        HuntService.Found += found;
        Action<HuntProfile> autoHunt = p => Dialogs.Ui(() => SetStatus($"⏱ Hunt \"{p.Name}\" is counting: {HuntProfiles.Format(p.Time)} of hunting so far (Hunts shows it)."));
        HuntProfiles.AutoStarted += autoHunt;
        Closed += (_, _) => HuntProfiles.AutoStarted -= autoHunt;
        Action<HuntProfile> autoDone = p =>
        {
            Dialogs.Ui(() => SetStatus($"★ Hunt \"{p.Name}\" finished: Pokémon Automation found a shiny after {HuntProfiles.Format(p.Time)} of hunting."));
        };
        HuntProfiles.AutoFinished += autoDone;
        Closed += (_, _) => HuntProfiles.AutoFinished -= autoDone;
        // every Pokémon Automation shiny: a notification, and the game's shiny clip (its page runs the buffer while PA hunts)
        Action<Game, string> paShiny = (game, what) =>
        {
            if (AppSettings.Current.NotifyShiny)
                NotifyService.Send("✨ Shiny found by Pokémon Automation!", $"Pokémon {game.Title}: {what}. Pokémon Automation keeps the game where it stopped.", important: true);
            Dialogs.Ui(() =>
            {
                SetStatus($"★ Pokémon Automation found a shiny in Pokémon {game.Title} ({what}).");
                LivePage(game.Id)?.PaShiny(what);
            });
        };
        HuntProfiles.PaShinyFound += paShiny;
        Closed += (_, _) => HuntProfiles.PaShinyFound -= paShiny;
        Closed += (_, _) => { HuntService.Found -= found; huntClock.Stop(); HuntProfiles.Flush(); };

        // ---- achievements: pop-ups (in ShinyForge; the stream gets them from the overlay page) and the tracker itself
        Action<Services.Achievements.Toast> toast = t => Dialogs.Ui(() => AchievementToast.Show(t));
        Services.Achievements.AchievementTracker.Unlocked += toast;
        Closed += (_, _) =>
        {
            Services.Achievements.AchievementTracker.Unlocked -= toast;
            Services.Achievements.AchievementTracker.Stop();
            Services.Achievements.RetroAchievements.StopWatching();
        };

        ShowHome();
        StartRunningWatch();
        Opened += async (_, _) =>
        {
            if (App.ScreenshotDir != null) return;
            await AskOptimizeCheck();   // first, before anything runs
            await ShowBackupFolderNoticeOnce();
            await OfferGameFolders();
            await StartupChecks();
            StartRecheckTimer();
            Services.Achievements.AchievementTracker.Start();
            Services.Achievements.RetroAchievements.StartWatching();
            Services.OpenHome.OpenHomeBanks.Start();
        };
        // Closing ShinyForge stops everything it runs (the hunter used to keep pressing buttons on the Switch on its own) -
        // after asking, when something is running.
        Closing += async (_, e) =>
        {
            if (_closeConfirmed) return;
            var parts = RunningParts.Find();
            if (parts.Count == 0) return;
            // Only the computer shutting down skips the question (a close sent by another program - a script, an installer -
            // must ask too: skipping it once stopped a hunt without a word). Shutting down: stop everything cleanly right away.
            if (e.CloseReason == WindowCloseReason.OSShutdown)
            {
                RunningParts.StopAll(parts);
                return;
            }
            e.Cancel = true;
            if (!await Dialogs.YesNo(this, RunningParts.Question(parts), "ShinyForge is still running")) return;
            SetStatus("Stopping " + string.Join(", ", parts.Select(p => p.Name.ToLowerInvariant())) + "...");
            Cursor = new Cursor(StandardCursorType.Wait);
            await Task.Run(() => RunningParts.StopAll(parts));
            _closeConfirmed = true;
            Close();
        };
    }

    /// <summary>Every new version asks once whether it may check how this PC can be optimized, before running anything.</summary>
    private async Task AskOptimizeCheck()
    {
        if (!PcOptimizer.ShouldAsk) return;
        var yes = await Dialogs.YesNo(this, PcOptimizer.Question, $"ShinyForge {AppInfo.Display} - optimize your PC?");
        PcOptimizer.Answer(yes);
        if (yes) await RunOptimizeCheck(this);
        else SetStatus("Optimization check skipped - the processor encodes clips and recordings. Run it any time from Settings > Performance.");
    }

    /// <summary>Runs the optimization check and shows what it found.</summary>
    public static async Task RunOptimizeCheck(Control owner)
    {
        if (TopLevel.GetTopLevel(owner) is MainWindow w) w.SetStatus("Checking how this PC can be optimized...");
        var found = await Task.Run(PcOptimizer.Run);
        if (TopLevel.GetTopLevel(owner) is MainWindow w2) w2.SetStatus(found[0]);
        await Dialogs.Info(owner, string.Join("\n\n", found), "Optimization check");
    }

    public Control? CurrentPage => _content.Content as Control;

    /// <summary>Opens DexTracker (the Living Dex / Pokédex) - on a game's own Pokédex when DexTracker has one.</summary>
    public static async Task OpenDexTracker(Control owner, string? dexId)
    {
        try { DexTrackerService.Open(dexId); }
        catch (Exception ex) { await Dialogs.Info(owner, "Couldn't open DexTracker:\n\n" + ex.Message, "DexTracker"); }
    }

    public void SetStatus(string text)
    {
        _status.Text = text;
        ToolTip.SetTip(_status, text);
    }

    // ================================================================ health / safety
    private void UpdateHealthLabel()
    {
        var state = HealthMonitor.Overall;
        var n = HealthMonitor.Items.Count(i => i.State != HealthState.Ok);
        _health.Foreground = Skin.B(state switch { HealthState.Error => Skin.Bad, HealthState.Warning => Skin.Warn, _ => Skin.Good });
        _health.Text = state == HealthState.Ok
            ? $"● All systems OK{(HealthMonitor.LastRun == default ? "" : $" (checked {HealthMonitor.LastRun:HH:mm})")}"
            : $"● {n} problem{(n == 1 ? "" : "s")} - click for details";
    }

    private void OnHealthProblem(HealthItem item)
    {
        SetStatus($"{(item.State == HealthState.Error ? "Problem" : "Warning")} - {item.Feature}: {item.Message}");
        ShowBanner($"{item.Feature}: {item.Message}", health: true);
        if (item.Feature != CpuMonitor.FeatureRising)   // "getting busy" is only shown; "very busy" also beeps
            Sounds.Play(item.State == HealthState.Error ? Sounds.Kind.Error : Sounds.Kind.Alert);
    }

    /// <summary>The Switch stopped answering during a hunt: ask for its new IP, then restart the hunt with it.</summary>
    private async Task AskNewSwitchIp(string why)
    {
        if (_askingSwitchIp) return;
        _askingSwitchIp = true;
        try
        {
            if (await IpPrompt.AskSwitch(this, why + " Its IP address may have changed.") == null) return;
            if (HuntService.HeldFind is { } held)   // shiny failsafe: reconnecting never restarts (= resets) the game
                SetStatus($"Switch IP set to {AppSettings.Current.SwitchIP}. {held} is held - the hunter waits for you (Keep hunting / Start hunting).");
            else if (HuntService.RestartPythonHunt())
                SetStatus($"Switch IP set to {AppSettings.Current.SwitchIP} - the Python hunter was restarted.");
        }
        finally { _askingSwitchIp = false; }
    }

    // ================================================================ navigation
    /// <summary>The start page: what's running, your games, problems and updates.</summary>
    public void ShowHome() => ShowSection(_navHome, () => new HomePage(this), "Home");

    /// <summary>Every game (Switch and 3DS together).</summary>
    public void ShowGames() => ShowSection(_navGames, () =>
    {
        var p = new GamesPage();
        p.Chosen += OpenGame;
        return p;
    }, "Games");

    /// <summary>A game's page, opened from the games list (Back returns there) or from Home.</summary>
    public void OpenGame(Game game)
    {
        var recent = AppSettings.Current.RecentGames;
        recent.Remove(game.Id);
        recent.Insert(0, game.Id);
        if (recent.Count > 8) recent.RemoveRange(8, recent.Count - 8);
        AppSettings.Current.Save();
        if (_history.Count == 0 || CurrentPage is not GamesPage) ShowSection(_navGames, () => { var p = new GamesPage(); p.Chosen += OpenGame; return p; }, "Games", show: false);
        Navigate(() => BuildGamePage(game), $"Games  ›  Pokémon {game.Title}");
    }

    public void ShowAchievements(string? game = null) => ShowSection(_navAchievements, () => new AchievementsView(selectGame: game), "Achievements");

    public void ShowTools() => ShowSection(_navTools, () => new ToolsPage(), "Tools & Updates");

    public void ShowTurbo() => ShowSection(_navTurbo, () => new TurboPage(), "Turbo button");

    public void ShowSettings() => ShowSection(_navSettings, () => new SettingsPage(), "Settings");

    public void ShowHunts() => ShowSection(_navHunts, () => new HuntsPage(), "Hunts");

    /// <summary>The system check, over the page you're on (Back returns to it).</summary>
    public void ShowHealth()
    {
        if (CurrentPage is HealthPage) return;
        Navigate(() => new HealthPage(), "System check");
    }

    /// <summary>After an install or an update check on Tools &amp; Updates: the update banner and the sidebar count follow.</summary>
    public void RefreshUpdates()
    {
        RefreshUpdateBanner();
        UpdateToolsBadge();
    }

    private Control BuildGamePage(Game game)
    {
        _isSwitch = game.IsSwitch;
        if (!_requirementsChecked) { _requirementsChecked = true; _ = CheckPlatformRequirements(); }
        // the game's page is already open, or kept running in the background: the same page again (its hunt, log, numbers)
        if (_content.Content is GamePage shown && shown.Game.Id == game.Id) return shown;
        if (_kept.Remove(game.Id, out var kept)) return kept;
        var p = new GamePage(game);
        p.StatusMessage += SetStatus;
        return p;
    }

    /// <summary>
    /// Game pages left while something on them runs (a 3DS hunt, an SOS chain, a recording, a shiny-clip buffer): kept, so
    /// it carries on in the background while other pages - another game's hunt, the emulator - are used. Disposed once
    /// nothing runs on them any more; opening the game again shows the same page.
    /// </summary>
    private readonly Dictionary<string, GamePage> _kept = new();

    /// <summary>Kept pages whose hunts, recordings and clip buffers have all ended are let go.</summary>
    private void PruneKeptPages()
    {
        foreach (var (id, page) in _kept.ToList())
            if (!page.KeepAlive) { _kept.Remove(id); page.Dispose(); }
    }

    private readonly Dictionary<string, DateTime> _paPageTried = new();

    /// <summary>
    /// Pokémon Automation hunts a game whose page isn't open: its page is made in the background, so the shiny-clip buffer
    /// runs from that game's capture source (Record tab) and a PA shiny gets its clip. Only with shiny clips on and a capture
    /// source chosen for the game; tried again at most every 2 minutes.
    /// </summary>
    private void WatchPaGames(RunningNow now)
    {
        if (!AppSettings.Current.ShinyClips) return;
        foreach (var g in now.Pa.Select(r => r.Game).OfType<Game>().DistinctBy(g => g.Id))
        {
            if (LivePage(g.Id) != null || string.IsNullOrWhiteSpace(AppSettings.Current.For(g.Id).VideoSource)) continue;
            if (_paPageTried.TryGetValue(g.Id, out var at) && (DateTime.Now - at).TotalMinutes < 2) continue;
            _paPageTried[g.Id] = DateTime.Now;
            var page = new GamePage(g);
            page.StatusMessage += SetStatus;
            _kept[g.Id] = page;
            AppPaths.Log($"Pokémon Automation hunts {g.Title}: its page runs in the background for the shiny clip");
        }
    }

    /// <summary>A game's page that runs something, shown or kept (null when there's none).</summary>
    public GamePage? LivePage(string gameId) =>
        _content.Content is GamePage shown && shown.Game.Id == gameId ? shown : _kept.TryGetValue(gameId, out var p) ? p : null;

    /// <summary>Shows the window in front (ShinyForge started again while it was open, or minimised).</summary>
    public void BringForward()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;  // Windows only lets a program come forward like this while it asks for "always on top" for a moment
        Topmost = false;
    }

    /// <summary>Opens a page on top of the current one (Back returns).</summary>
    public void Navigate(Func<Control> factory, string crumb) => _ = NavigateAsync(factory, crumb, root: false, show: true);

    /// <summary>A sidebar section: starts a new history with its page.</summary>
    private void ShowSection(NavItem item, Func<Control> factory, string crumb, bool show = true)
    {
        _ = NavigateAsync(factory, crumb, root: true, show, item);
    }

    /// <summary>Leaving a game's page never stops anything since 3.3.0: what runs there carries on in the background.</summary>
    private static Task<bool> MayLeavePage() => Task.FromResult(true);

    private async Task NavigateAsync(Func<Control> factory, string crumb, bool root, bool show, NavItem? section = null)
    {
        if (show && !await MayLeavePage()) return;
        if (root)
        {
            _history.Clear();
            foreach (var n in new[] { _navHome, _navGames, _navHunts, _navAchievements, _navTurbo, _navTools, _navSettings }) n.Selected = n == section;
        }
        _history.Push((factory, crumb));
        if (show) ShowPage(factory(), crumb);
    }

    private async void GoBack()
    {
        if (_history.Count <= 1) return;
        if (!await MayLeavePage()) return;
        _history.Pop();
        var (factory, crumb) = _history.Peek();
        ShowPage(factory(), crumb);
    }

    private void ShowPage(Control page, string crumb)
    {
        if (_content.Content is { } old && !ReferenceEquals(old, page))
        {
            if (old is GamePage busy && busy.KeepAlive)
            {
                _kept[busy.Game.Id] = busy;   // its hunt / recording carries on in the background
                SetStatus($"Pokémon {busy.Game.Title} keeps running in the background - it's in Running now on Home.");
            }
            else if (old is IDisposable done) done.Dispose();
        }
        if (page is not GamePage) _isSwitch = null;
        _content.Content = page;
        _crumb.Text = crumb;
        _topBar.IsVisible = _history.Count > 1;
    }

    /// <summary>Looks every few seconds at what runs (off the window's thread) for the sidebar and the Home page.</summary>
    private void StartRunningWatch()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        var looking = false;
        void Look()
        {
            if (looking) return;
            looking = true;
            _ = Task.Run(() =>
            {
                RunningNow now;
                try { now = RunningNow.Find(); }
                catch (Exception ex) { AppPaths.Log("Running now: " + ex.Message); now = RunningNow.Nothing; }
                Dialogs.Ui(() =>
                {
                    looking = false;
                    LastRunning = now;
                    PruneKeptPages();
                    WatchPaGames(now);
                    var lines = now.Lines();
                    _runningText.Text = string.Join("\n", lines.Take(3)) + (lines.Count > 3 ? $"\n+{lines.Count - 3} more" : "");
                    _runningBox.Background = Skin.B(40, Skin.Good);
                    _runningBox.IsVisible = now.Any && Bounds.Width >= 1180;
                    ToolTip.SetTip(_runningBox, string.Join("\n", lines));
                    RunningUpdated?.Invoke(now);
                });
            });
        }
        timer.Tick += (_, _) => Look();
        timer.Start();
        Closed += (_, _) => { timer.Stop(); foreach (var p in _kept.Values) p.Dispose(); _kept.Clear(); };
        Look();
    }

    /// <summary>Tools &amp; Updates in the sidebar shows how many updates wait.</summary>
    private void UpdateToolsBadge() => _navTools.Badge = DependencyService.Updates.Count;

    /// <summary>Opens the user guide (next to the program) in the default web browser.</summary>
    private async Task OpenUserGuide()
    {
        var path = Path.Combine(AppPaths.AppDir, "ShinyForge User Guide.html");
        if (!File.Exists(path)) { await Dialogs.Info(this, "The user guide wasn't found next to ShinyForge:\n" + path); return; }
        try { Browser.Open(path); }
        catch (Exception ex) { await Dialogs.Info(this, ex.Message); }
    }

    /// <summary>FFmpeg is needed for recording on every system: offer it once when a console is chosen.</summary>
    private async Task CheckPlatformRequirements()
    {
        foreach (var dep in DependencyService.All.Where(d => d.Name == "FFmpeg"))
        {
            DependencyService.Refresh(dep);
            if (dep.State == DepState.Missing)
                await ToolsPage.AskInstall(this, dep);
        }
    }

    /// <summary>Tells the user where the Backup Tools folder is - only once per user account.</summary>
    private async Task ShowBackupFolderNoticeOnce()
    {
        var flag = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShinyForge", "backup_folder_notice.flag");
        var seen = File.Exists(flag) || File.Exists(Path.Combine(AppPaths.DataDir, "backup_folder_notice.flag"));
        try { Directory.CreateDirectory(Path.GetDirectoryName(flag)!); File.WriteAllText(flag, DateTime.Now.ToString("s")); } catch { }
        if (seen) return;
        if (await Dialogs.YesNo(this,
                "ShinyForge has a Backup Tools folder:\n\n" + AppPaths.BackupToolsDir + "\n\n" +
                "When ShinyForge starts it first looks for the programs it needs (FFmpeg, Python, pokeldn, esptool...) on this computer. " +
                "Anything it can't find there, it looks for in this folder - so you can copy programs in by hand as a backup.\n\n" +
                "You can open it any time from Tools & Updates.\n\nOpen the folder now?", "ShinyForge - Backup Tools folder"))
            ToolsPage.OpenBackupFolder();
    }

    /// <summary>
    /// After an update from a version that kept each game's files in several places: asks once whether to move them into
    /// one folder per game (GameFolderMigration).
    /// </summary>
    private async Task OfferGameFolders()
    {
        List<GameFolderMigration.Move> plan;
        try { plan = await Task.Run(() => AppSettings.Current.GameFoldersOrganized ? new List<GameFolderMigration.Move>() : GameFolderMigration.Plan()); }
        catch (Exception e) { AppPaths.Log("Game folders: " + e.Message); return; }
        if (plan.Count == 0) return;
        var games = plan.Select(m => GameFolders.Name(m.Game)).Distinct().ToList();
        var answer = await Dialogs.Show(this,
            "ShinyForge now keeps everything about a game in one folder, for example:\n\n" +
            $"   {GameFolders.For(plan[0].Game)}\n" +
            "      Save files, Save backups, HOME exports, Received Pokémon, Inspected Pokémon,\n" +
            "      Pokédex trade, Recordings, Shiny clips, Collection tracker\n\n" +
            $"Your files for {games.Count} game(s) are still in the old places ({string.Join(", ", games.Take(6))}{(games.Count > 6 ? "..." : "")}).\n" +
            "Move them now? Nothing is deleted or overwritten, the settings follow the files, and a list of every move is saved " +
            "as 'Moved files.txt'. New recordings go into each game's Recordings folder (videos already made stay where they are).",
            "ShinyForge - one folder per game", "Move my files", "Later", "Don't ask again");
        if (answer == "Don't ask again") { AppSettings.Current.GameFoldersOrganized = true; AppSettings.Current.Save(); return; }
        if (answer != "Move my files") return;
        SetStatus("Moving your files into one folder per game...");
        GameFolderMigration.Result r;
        try { r = await Task.Run(() => GameFolderMigration.Run()); }
        catch (Exception e)
        {
            AppPaths.Log("Game folders: " + e);
            await Dialogs.Info(this, "Moving the files stopped: " + e.Message + "\nWhat was already moved is listed in 'Moved files.txt' in " + GameFolders.Root, "ShinyForge");
            return;
        }
        SetStatus($"Moved {r.Files} file(s) into {GameFolders.Root}.");
        var open = await Dialogs.Show(this,
            $"Moved {r.Files} file(s) into {GameFolders.Root}." +
            (r.Failed > 0 ? $"\n\n{r.Failed} file(s) couldn't be moved (open in another program?) - they're still in their old place; see 'Moved files.txt'." : ""),
            "ShinyForge - one folder per game", "Open the games folder", "OK");
        if (open == "Open the games folder") OsInfo.OpenFolder(GameFolders.Root);
    }

    /// <summary>Every start: finds the tools, checks for a new ShinyForge and for tool updates (and the tools' support files).</summary>
    private async Task StartupChecks()
    {
        await Task.Run(() => { foreach (var d in DependencyService.All) DependencyService.Refresh(d); });
        if (!AppSettings.Current.CheckUpdatesOnStart)
        {
            // update checks are off: the parts the tools need are still checked (and this user's own files repaired) every start
            SetStatus("Checking the tools' files...");
            await Task.Run(() => DependencyService.CheckSupportFiles());
            if (UpdateWatcher.BannerText() is { } missing) ShowBanner(missing);
            SetStatus("");
            return;
        }
        SetStatus("Checking for updates...");
        await CheckAppUpdate(quiet: true);
        SetStatus("Checking for updates...");
        try
        {
            if (await UpdateWatcher.CheckAtStart() is not { } text) { SetStatus("Everything is up to date."); return; }
            ShowBanner(text);
            SetStatus("Update check finished.");
        }
        catch (Exception e)
        {
            SetStatus("Update check failed (offline?).");
            AppPaths.Log("Update check: " + e);
        }
    }

    /// <summary>
    /// While ShinyForge stays open, the tools (and ShinyForge itself) are checked again every hour (<see cref="UpdateWatcher"/>);
    /// something new opens the update banner.
    /// </summary>
    private void StartRecheckTimer()
    {
        Action<string> show = text => Dialogs.Ui(() => { ShowBanner(text); SetStatus("Update check finished."); });
        UpdateWatcher.Announced += show;
        UpdateWatcher.Start();
        Action board = () => Dialogs.Ui(ShowBoardBanner);
        BoardFirmware.Changed += board;
        BoardFirmware.Start();
        Closed += (_, _) => { UpdateWatcher.Announced -= show; UpdateWatcher.Stop(); BoardFirmware.Changed -= board; BoardFirmware.Stop(); };
    }

    /// <summary>Asks GitHub whether a newer ShinyForge was released and offers it.</summary>
    public async Task CheckAppUpdate(bool quiet)
    {
        AppRelease? r;
        try { r = await AppUpdateService.CheckAsync(); }
        catch (Exception e)
        {
            AppPaths.Log("ShinyForge update check: " + e.Message);
            if (!quiet) await Dialogs.Info(this, "Couldn't reach GitHub to check for a new version:\n" + e.Message, "ShinyForge update");
            return;
        }
        if (r == null || !r.IsNewer || (quiet && r.Tag == AppSettings.Current.SkippedAppVersion))
        {
            if (!quiet) await Dialogs.Info(this, $"You have the newest ShinyForge: {AppInfo.Display}.", "ShinyForge update");
            return;
        }
        await new UpdateWindow(r).ShowDialog(this);
    }

    /// <summary>The banner shows updates (not a health problem): it follows <see cref="DependencyService.UpdatesChanged"/>.</summary>
    private bool _bannerIsUpdates;

    /// <summary>
    /// After an update, an install or a new check: the update banner is made again from what's still pending, and closes when
    /// nothing is. A banner the user closed stays closed.
    /// </summary>
    private void RefreshUpdateBanner()
    {
        if (!_bannerIsUpdates || !_banner.IsVisible) return;
        if (UpdateWatcher.BannerText() is { } text) ShowBanner(text);
        else { _banner.IsVisible = false; _bannerIsUpdates = false; }
    }

    /// <summary>The trade bot's board has old firmware: says so and offers the update. Goes away once it's updated or unplugged.</summary>
    private void ShowBoardBanner() => ShowBoardBanner(BoardFirmware.Current);

    internal void ShowBoardBanner(OldFirmware? old)
    {
        _boardBanner.IsVisible = old != null;
        if (old == null) return;
        var close = Skin.T("✕", 16, Skin.Muted, wrap: false);
        close.Cursor = new Cursor(StandardCursorType.Hand);
        close.VerticalAlignment = VerticalAlignment.Center;
        close.PointerReleased += (_, _) => _boardBanner.IsVisible = false;
        var update = new FancyButton(old.Controller ? "How to update" : "Update the board", old.Controller ? Skin.GlyphInfo : Skin.GlyphDownload, Skin.Accent) { Height = 32 };
        update.Click += async (_, _) =>
        {
            if (old.Controller) await ControllerFirmwareHelp(old);
            else await new PokeldnWindow(offerUpdate: true).ShowDialog(this);
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { update, close } };
        DockPanel.SetDock(buttons, Dock.Right);
        var text = old.Controller
            ? $"Your controller board ({old.Board.Port}) has old firmware: {old.Installed}. Your Pokémon Automation has {old.Latest}."
            : $"Your ESP32-S3 board ({old.Board.Port}) has old trade firmware: {old.Installed}. The newest is {old.Latest}.";
        var msg = Skin.T("⚠  " + text, 13, Skin.Text, wrap: false);
        msg.TextTrimming = TextTrimming.CharacterEllipsis;
        msg.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(msg, text);
        _boardBanner.Background = Skin.B(Color.FromRgb(56, 44, 18));
        _boardBanner.Child = new DockPanel { Children = { buttons, msg } };
    }

    /// <summary>Pokémon Automation's firmware is put on the board with their own instructions; ShinyForge shows the file and the guide.</summary>
    private async Task ControllerFirmwareHelp(OldFirmware old)
    {
        const string folder = "Open the Firmware folder", guide = "Open their setup guide";
        var pick = await Dialogs.Show(this,
            $"The board on {old.Board.Port} runs Pokémon Automation's firmware {old.Installed}. Your Pokémon Automation comes with {old.Latest}.\n\n" +
            "The HOME Box Sorter, the turbo button and the other bots that use this board may still work with the old one. To update it, put the newer file from Pokémon Automation's Firmware folder " +
            "on the board the way you did the first time (their setup guide shows how). ShinyForge doesn't change this board itself.\n\n" +
            "Once it's updated, plug the board in again and this notice goes away.", "ShinyForge - controller board firmware", folder, guide, "Close");
        if (pick == folder && PokemonAutomation.Find() is { } pa) OsInfo.OpenFolder(Path.Combine(Path.GetDirectoryName(pa)!, "Firmware"));
        else if (pick == guide) Browser.Open(PokemonAutomation.SetupGuide);
    }

    private void ShowBanner(string text, bool health = false)
    {
        UpdateToolsBadge();
        _bannerIsUpdates = !health;
        var close = Skin.T("✕", 16, Skin.Muted, wrap: false);
        close.Cursor = new Cursor(StandardCursorType.Hand);
        close.PointerReleased += (_, _) => _banner.IsVisible = false;
        var review = new FancyButton(health ? "Details" : "Review", health ? Skin.GlyphInfo : Skin.GlyphTools, Skin.Accent) { Height = 32 };
        review.Click += (_, _) =>
        {
            if (health) { ShowHealth(); return; }
            ShowTools();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { review } };
        if (!health && DependencyService.All.Any(d => d.State == DepState.Missing && d.Wanted))
        {
            var installAll = new FancyButton("Install all", Skin.GlyphDownload, Skin.PanelHi) { Height = 32 };
            installAll.Click += async (_, _) => { await ToolsPage.InstallAll(this, _isSwitch, everything: false); RefreshUpdateBanner(); };
            buttons.Children.Add(installAll);
        }
        buttons.Children.Add(close);
        close.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(buttons, Dock.Right);
        var msg = Skin.T("⚠  " + text, 13, Skin.Text, wrap: false);
        msg.TextTrimming = TextTrimming.CharacterEllipsis;
        msg.VerticalAlignment = VerticalAlignment.Center;
        _banner.Background = Skin.B(health ? Color.FromRgb(64, 28, 34) : Color.FromRgb(56, 44, 18));
        _banner.Child = new DockPanel { Children = { buttons, msg } };
        ToolTip.SetTip(msg, text);
        _banner.IsVisible = true;
    }
}

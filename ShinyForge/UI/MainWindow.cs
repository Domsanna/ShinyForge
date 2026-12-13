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
    private readonly TextBlock _crumb = Skin.T("", 13, Skin.Muted, wrap: false);
    private readonly FancyButton _back = new("Back", Skin.GlyphBack, Skin.PanelHi) { IsVisible = false };
    private readonly TextBlock _status = Skin.T("Ready.", 11.5, Skin.Muted, wrap: false);
    private readonly TextBlock _health = Skin.T("● Checking...", 11.5, Skin.Muted, wrap: false);
    private readonly Border _banner = new() { IsVisible = false, Padding = new Thickness(16, 8) };
    private readonly Stack<(Func<Control> Factory, string Crumb)> _history = new();
    private bool? _isSwitch;
    private bool _askingSwitchIp, _closeConfirmed;

    public MainWindow()
    {
        Title = "ShinyForge" + (AppPaths.IsPortable ? "  (portable)" : "");
        Icon = App.Icon;
        Width = 1320; Height = 920;
        MinWidth = 1000; MinHeight = 700;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _status.TextTrimming = TextTrimming.CharacterEllipsis;

        // ---- header
        var logo = new Image { Width = 42, Height = 42, Source = App.LoadBitmap(Path.Combine(AppPaths.AssetsDir, "ShinyForge.png")) };
        _back.Click += (_, _) => GoBack();
        // the page's name takes the room the buttons on the right leave, and ends in "..." on a narrow window instead of
        // running under them
        var name = Skin.T("ShinyForge", 22, Skin.Text, FontWeight.Bold, false);
        var left = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        foreach (var c in new Control[] { logo, name, _back })
        {
            c.Margin = new Thickness(0, 0, 14, 0);
            c.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(c, Dock.Left);
            left.Children.Add(c);
        }
        left.Children.Add(_crumb);
        _crumb.VerticalAlignment = VerticalAlignment.Center;
        _crumb.TextWrapping = TextWrapping.NoWrap;
        _crumb.TextTrimming = TextTrimming.CharacterEllipsis;
        var guide = new FancyButton("Guide", Skin.GlyphHelp, Skin.PanelHi);
        guide.Click += async (_, _) => await OpenUserGuide();
        var stats = new FancyButton("Hunts", Skin.GlyphInfo, Skin.PanelHi);
        stats.Click += (_, _) => new HuntProfilesWindow().Show(this);
        var living = new FancyButton("DexTracker", Skin.GlyphSparkle, Skin.Accent2);
        // on a game's page: that game's save and Pokédex; elsewhere the National Dex
        living.Click += async (_, _) =>
        {
            if (CurrentPage is GamePage gp) await gp.OpenDexTrackerForGame();
            else await OpenDexTracker(this, null);
        };
        var trophies = new FancyButton("Achievements", Skin.GlyphStar, Skin.PanelHi);
        trophies.Click += (_, _) => Navigate(() => new AchievementsView(), "Achievements");
        var tools = new FancyButton("Tools & Updates", Skin.GlyphTools, Skin.PanelHi);
        tools.Click += async (_, _) => { await new ToolsWindow(_isSwitch).ShowDialog(this); RefreshUpdateBanner(); };
        var settings = new FancyButton("Settings", Skin.GlyphSettings, Skin.PanelHi);
        settings.Click += async (_, _) => await new SettingsWindow().ShowDialog(this);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { guide, stats, living, trophies, tools, settings } };
        var header = new Border
        {
            Background = Skin.B(Skin.Panel), Padding = new Thickness(16, 10), BorderBrush = Skin.B(Skin.Accent), BorderThickness = new Thickness(0, 0, 0, 3),
            Child = new DockPanel { Children = { right, left } },
        };
        DockPanel.SetDock(right, Dock.Right);
        // a narrow window has no room for the name beside the logo (the buttons on the right need it)
        header.LayoutUpdated += (_, _) => { var show = header.Bounds.Width >= 1180; if (name.IsVisible != show) name.IsVisible = show; };

        // ---- status bar
        _health.Cursor = new Cursor(StandardCursorType.Hand);
        _health.PointerReleased += async (_, _) => { await new HealthWindow().ShowDialog(this); UpdateHealthLabel(); };
        var mode = Skin.T($"v{AppInfo.Display}  •  {OsInfo.Name}  •  " + (AppPaths.IsPortable ? "Portable mode  •  data stored next to the program" : $"data in {AppPaths.DataDir}"), 11.5, Skin.Muted, wrap: false);
        var footerRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Children = { _health, mode } };
        DockPanel.SetDock(footerRight, Dock.Right);
        var footer = new Border { Background = Skin.B(Skin.Panel), Padding = new Thickness(14, 5), Child = new DockPanel { Children = { footerRight, _status } } };

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_banner, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(_banner);
        root.Children.Add(footer);
        root.Children.Add(_content);
        Content = root;

        // ---- safety checks for the whole program
        HealthMonitor.Updated += () => Dialogs.Ui(UpdateHealthLabel);
        HealthMonitor.Problem += item => Dialogs.Ui(() => OnHealthProblem(item));
        HuntService.SwitchUnreachable += msg => Dialogs.Ui(async () => await AskNewSwitchIp(msg));
        Action updatesChanged = () => Dialogs.Ui(RefreshUpdateBanner);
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

        Navigate(BuildPlatformPage, "", root: true);
        Opened += async (_, _) =>
        {
            if (App.ScreenshotDir != null) return;
            await ShowBackupFolderNoticeOnce();
            await OfferGameFolders();
            await StartupChecks();
            StartRecheckTimer();
            Services.Achievements.AchievementTracker.Start();
            Services.Achievements.RetroAchievements.StartWatching();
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
    private Control BuildPlatformPage()
    {
        _isSwitch = null;
        var p = new PlatformPage();
        p.Chosen += async isSwitch =>
        {
            _isSwitch = isSwitch;
            AppSettings.Current.LastPlatform = isSwitch ? "switch" : "3ds";
            AppSettings.Current.Save();
            await CheckPlatformRequirements();
            // Each console section asks for the console's IP address first (once per run). Cancel still opens the games:
            // recording, trackers and saves don't need the console on the network, and every feature that does asks again.
            var ip = isSwitch ? await IpPrompt.GetOrAskSwitch(this) : await IpPrompt.GetOrAsk(this);
            Navigate(() => BuildGamesPage(isSwitch), $"Nintendo {(isSwitch ? "Switch" : "3DS")}  ({(string.IsNullOrWhiteSpace(ip) ? "no IP yet" : ip)})");
        };
        return p;
    }

    private Control BuildGamesPage(bool isSwitch)
    {
        _isSwitch = isSwitch;
        var p = new GamesPage(isSwitch);
        p.Chosen += game => Navigate(() => BuildGamePage(game), $"{(isSwitch ? "Nintendo Switch" : "Nintendo 3DS")}  ›  Pokémon {game.Title}");
        return p;
    }

    private Control BuildGamePage(Game game)
    {
        var p = new GamePage(game);
        p.StatusMessage += SetStatus;
        return p;
    }

    /// <summary>Shows the window in front (ShinyForge started again while it was open, or minimised).</summary>
    public void BringForward()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;  // Windows only lets a program come forward like this while it asks for "always on top" for a moment
        Topmost = false;
    }

    public void Navigate(Func<Control> factory, string crumb, bool root = false)
    {
        _ = NavigateAsync(factory, crumb, root);
    }

    /// <summary>Leaving a game's page stops its recording and its 3DS hunt: asks first when one runs.</summary>
    private async Task<bool> MayLeavePage()
    {
        if (_content.Content is not GamePage page) return true;
        var what = (page.IsRecording, page.Is3dsHunting) switch
        {
            (true, true) => "A recording and the 3DS shiny hunt are running on this page - leaving it stops both.",
            (true, false) => "A recording is in progress - leaving this game stops it.",
            (false, true) => "The 3DS shiny hunt is running on this page - leaving it stops the hunt.",
            _ => null,
        };
        return what == null || await Dialogs.YesNo(this, what + " Continue?");
    }

    private async Task NavigateAsync(Func<Control> factory, string crumb, bool root)
    {
        if (!await MayLeavePage()) return;
        if (root) _history.Clear();
        _history.Push((factory, crumb));
        ShowPage(factory(), crumb);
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
        if (_content.Content is IDisposable old) old.Dispose();
        _content.Content = page;
        _crumb.Text = crumb;
        _back.IsVisible = _history.Count > 1;
    }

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
                await ToolsWindow.AskInstall(this, dep);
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
            ToolsWindow.OpenBackupFolder();
    }

    /// <summary>Every start: finds the tools, checks for a new ShinyForge and for tool updates (and the tools' support files).</summary>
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
        Closed += (_, _) => { UpdateWatcher.Announced -= show; UpdateWatcher.Stop(); };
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

    private void ShowBanner(string text, bool health = false)
    {
        _bannerIsUpdates = !health;
        var close = Skin.T("✕", 16, Skin.Muted, wrap: false);
        close.Cursor = new Cursor(StandardCursorType.Hand);
        close.PointerReleased += (_, _) => _banner.IsVisible = false;
        var review = new FancyButton(health ? "Details" : "Review", health ? Skin.GlyphInfo : Skin.GlyphTools, Skin.Accent) { Height = 32 };
        review.Click += async (_, _) =>
        {
            if (health) { await new HealthWindow().ShowDialog(this); UpdateHealthLabel(); return; }
            await new ToolsWindow(_isSwitch).ShowDialog(this);
            RefreshUpdateBanner();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { review } };
        if (!health && DependencyService.All.Any(d => d.State == DepState.Missing && d.Wanted))
        {
            var installAll = new FancyButton("Install all", Skin.GlyphDownload, Skin.PanelHi) { Height = 32 };
            installAll.Click += async (_, _) => { await ToolsWindow.InstallAll(this, _isSwitch, everything: false); RefreshUpdateBanner(); };
            buttons.Children.Add(installAll);
        }
        buttons.Children.Add(close);
        close.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(buttons, Dock.Right);
        var msg = Skin.T("⚠  " + text, 13, Skin.Text, wrap: false);
        msg.TextTrimming = TextTrimming.CharacterEllipsis;
        msg.VerticalAlignment = VerticalAlignment.Center;
        _banner.Background = Skin.B(health ? Color.FromRgb(80, 30, 30) : Color.FromRgb(60, 45, 10));
        _banner.Child = new DockPanel { Children = { buttons, msg } };
        ToolTip.SetTip(msg, text);
        _banner.IsVisible = true;
    }
}

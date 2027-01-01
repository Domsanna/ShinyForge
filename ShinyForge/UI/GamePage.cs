using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.ThreeDS;
using ShinyForge.Services.Emulator;

namespace ShinyForge.UI;

/// <summary>One game: shiny hunting, recording, the Pokédex tracker, and saves (HOME folder, Game Info, Checkpoint, wireless trades).</summary>
public sealed partial class GamePage : UserControl, IDisposable
{
    private readonly Game _game;
    private readonly GameSettings _gs;
    private readonly RecordingService _recorder = new();
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly ShinyClipService _clips = new();
    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _liveTimer;
    private DateTime _lastAutoSync = DateTime.MinValue;
    private bool _syncing, _disposed;
    private readonly string _healthKey;

    private TextBlock _huntStatus = Skin.T(""), _recStatus = null!, _saveStatus = null!, _sheetLabel = null!, _trackSaveLabel = null!;
    private TextBox _folderBox = null!, _recFolder = null!;
    private LogView _trackLog = null!;
    private ComboBox? _source, _audio;
    private ComboBox _segments = null!, _trackSource = null!;
    private FancyButton _recButton = null!, _openSheet = null!, _autoSheet = null!;
    private CheckBox _autoMonitor = null!;
    private FoundSave? _save;
    private volatile bool _trackLive;
    private volatile string? _trackError;

    public event Action<string>? StatusMessage;
    public bool IsRecording => _recorder.IsRecording;
    public bool Is3dsHunting => _hunt3ds != null;
    public Game Game => _game;
    /// <summary>Something on this page runs (a 3DS hunt, an SOS chain, a recording, a shiny-clip buffer): leaving the page
    /// keeps it alive in the background (MainWindow keeps the page and shows it again when the game is opened).</summary>
    public bool KeepAlive => !_disposed && (_hunt3ds != null || SosRunning || _recorder.IsRecording || _clips.Running || _paHunting);

    public GamePage(Game game)
    {
        _game = game;
        _gs = AppSettings.Current.For(game.Id);
        _healthKey = "game-" + game.Id;

        var header = BuildHeader();
        if (game.AutomationOnly)
        {
            Content = new ScrollViewer { Content = new StackPanel { Children = { header, BuildAutomationCards() } } };
            return;
        }

        // one tab per feature; every tab is made now and kept (a recording or a hunt carries on while another tab shows)
        var tabs = new PageTabs();
        var hunt = BuildHuntCard();
        if (game.Bot == BotKind.FrlgSwitch)   // the Python hunter shows what it's doing right under its controls
            hunt.Body.Children.Add(Skin.Column(4, Skin.Section("Hunter output"), new HunterOutputView { Height = 300 }));
        tabs.Add(Skin.GlyphSparkle, "Hunt", TabPage(hunt));
        if (RetroArchService.Supports(game)) tabs.Add(Skin.GlyphPlay, "Play", TabPage(BuildPlayCard()));   // Game Boy games in ShinyForge's emulator
        tabs.Add(Skin.GlyphRecord, "Record", TabPage(BuildRecordCard()));
        tabs.Add(Skin.GlyphSheet, "Collection", TabPage(BuildTrackerCard()));
        tabs.Add(Skin.GlyphSave, "Saves", TabPage(BuildSaveCard()));
        if (BuildConsoleToolsCard() is { } tools) tabs.Add(Skin.GlyphTools, "Console tools", TabPage(tools));
        tabs.Select(LastTab.TryGetValue(game.Id, out var last) ? last : 0);
        tabs.Changed += i => LastTab[game.Id] = i;
        _tabs = tabs;
        DockPanel.SetDock(header, Dock.Top);
        Content = new DockPanel { Children = { header, tabs } };
        // a 3DS game: 3DS Capture opened by itself the first time the page shows (the 3DS tools watch its screens)
        bool captureTried = false;
        AttachedToVisualTree += (_, _) => { if (!captureTried) { captureTried = true; Auto3DSCaptureQuiet(); } };

        _recorder.Status += s => Dialogs.Ui(() => _recStatus.Text = s);
        _recorder.Name = game.Title;
        // a finished recording gets a text file with YouTube title ideas next to its videos
        _recorder.Finished += (session, ended) =>
        {
            if (YouTubeTitles.Write(_game, session, ended) is { } titles)
                Dialogs.Ui(() => _recStatus.Text = "Recording stopped. YouTube title ideas: " + Path.GetFileName(titles));
        };
        RunningParts.Register(this, () => _hunt3ds == null ? null
            : _giftHunt ? $"Partner Cap Pikachu hunt (Pokémon {game.Title}) - {_giftTries:N0} tr{(_giftTries == 1 ? "y" : "ies")}"
            : $"The 3DS shiny hunt (Pokémon {game.Title}) - {_bot3ds?.Encounters ?? 0:N0} encounter{(_bot3ds?.Encounters == 1 ? "" : "s")}",
            Stop3DSHuntAndWait, game);
        RunningParts.Register(this, () => SosRunning ? $"SOS chain (Pokémon {game.Title}) - chain {_sosBot?.Chain ?? 0:N0}" : null, () => StopSos(), game);
        _poll.Tick += (_, _) => RefreshHuntStatus();
        _poll.Start();
        if (_gs.AutoMonitor && App.ScreenshotDir == null) Dispatcher.UIThread.Post(() => _autoMonitor.IsChecked = true);
        HealthMonitor.Register(_healthKey, CheckHealth);
        if (game.Bot == BotKind.FrlgSwitch) HuntService.Found += OnFound;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        HealthMonitor.Unregister(_healthKey);
        RunningParts.Unregister(this);
        HuntService.Found -= OnFound;
        _botUnsubscribe?.Invoke(); // the encounter bot keeps running without its page (like the Python hunter)
        // the SOS chain carries on without its page (its hunt window keeps it going) - so must its shiny-clip buffer,
        // or the shiny's clip is lost (seen live: the page was left mid-chain, the buffer stopped, the shiny had no clip)
        if (SosRunning) KeepClipsForSos();
        else _clips.Stop();
        _recorder.Stop();
        _hunt3ds?.Cancel();
        _poll.Stop();
        _watcher?.Dispose();
        _liveTimer?.Stop();
    }

    private IEnumerable<HealthItem> CheckHealth()
    {
        var items = new List<HealthItem>();
        if (_recorder.CheckHealth() is { } r)
            items.Add(r.Error ? HealthMonitor.Error($"Recording ({_game.Title})", r.Message) : HealthMonitor.Warn($"Recording ({_game.Title})", r.Message));
        if (_gs.AutoMonitor && !_trackLive && !Directory.Exists(_gs.GameFolder))
            items.Add(HealthMonitor.Warn($"Collection tracker ({_game.Title})", $"Monitoring is on but the game folder '{_gs.GameFolder}' doesn't exist (drive unplugged?)."));
        if (_gs.AutoMonitor && _trackLive)
        {
            var s = AppSettings.Current;
            if (!HealthMonitor.SwitchReachable(2500))
                items.Add(HealthMonitor.Error($"Collection tracker ({_game.Title})", $"Live monitoring can't reach the Switch at {s.SwitchIP} - its IP may have changed."));
        }
        if (_hunt3ds != null && (DateTime.Now - _last3dsActivity).TotalMinutes > 4)
            items.Add(HealthMonitor.Warn($"3DS hunt ({_game.Title})", $"No activity from the 3DS bot for {(int)(DateTime.Now - _last3dsActivity).TotalMinutes} minutes - is the game still running?"));
        if (_trackError != null)
            items.Add(HealthMonitor.Warn($"Collection tracker ({_game.Title})", "Last sync failed: " + _trackError));
        items.AddRange(ClipHealth());
        return items;
    }

    /// <summary>The shiny-clip buffer's part of the system check: started once its window is open, restarted if FFmpeg quit.</summary>
    private List<HealthItem> ClipHealth()
    {
        var items = new List<HealthItem>();
        // the buffer waits for its capture window (3DS Capture) - start it once the window is open
        if (_clips.WaitingForWindow is { } waiting)
        {
            if (ShinyClipService.MissingWindow(RecordingService.WindowPrefix + waiting) == null) Dialogs.Ui(StartClipBuffer);
            else items.Add(HealthMonitor.Warn($"Shiny clips ({_game.Title})", $"Waiting for the \"{waiting}\" window - open 3DS Capture (or pick another capture source) to save shiny clips."));
        }
        if (_clips.Problem() is { } cp)
        {
            items.Add(HealthMonitor.Warn($"Shiny clips ({_game.Title})", cp + " - restarting it."));
            Dialogs.Ui(StartClipBuffer);
        }
        return items;
    }

    /// <summary>The system-check key of a left page's clip buffer while its SOS chain still runs.</summary>
    private string SosClipsKey => _healthKey + "-sos-clips";

    /// <summary>The page is left while its SOS chain runs: the clip buffer and its check stay until the chain ends.</summary>
    private void KeepClipsForSos()
    {
        HealthMonitor.Register(SosClipsKey, ClipHealth);
        AppPaths.Log($"{_game.Title} page closed while the SOS chain runs - its shiny clip buffer keeps running ({(_clips.Running ? "recording" : _clips.WaitingForWindow != null ? "waiting for its window" : "not running")}).");
    }

    // ================================================================ layout
    /// <summary>The tab each game showed last (this run): coming back to a game opens the same tab.</summary>
    private static readonly Dictionary<string, int> LastTab = new();

    /// <summary>The next time this game's page opens, it opens on its Play tab (right after the Hunt tab).</summary>
    internal static void ShowPlayTabNext(string gameId) => LastTab[gameId] = 1;
    private PageTabs? _tabs;

    /// <summary>Shows one of the page's tabs (0 = Hunt, then Play for the emulator's games, Record, Collection, Saves, Console tools).</summary>
    public void SelectTab(int index) => _tabs?.Select(index);

    /// <summary>A tab's content: the feature's rows, scrolling on their own, at a readable width.</summary>
    private static ScrollViewer TabPage(Control content) => new()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        Content = new Border { Padding = new Thickness(28, 18, 28, 28), MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left, Child = content },
    };

    /// <summary>The game's colours and cover Pokémon in a slim strip, its name, what it can do, and its Pokédex.</summary>
    private Control BuildHeader()
    {
        var c1 = Skin.FromDrawing(_game.Color1);
        var c2 = Skin.FromDrawing(_game.Color2);
        var title = Skin.T("Pokémon " + _game.Title, 22, Colors.White, FontWeight.Bold, false);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var meta = _game.AutomationOnly ? $"{_game.PlatformLabel}  •  Sort your Pokémon HOME boxes automatically"
            : $"{_game.PlatformLabel}  •  Generation {_game.Gen}" + (GameTile.HasBot(_game) ? "  •  Automatic shiny hunting" : "");
        var text = new StackPanel
        {
            Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 0),
            Children = { title, Skin.T(meta, 12.5, Color.FromArgb(220, 255, 255, 255), wrap: false) },
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Height = 92 };
        grid.Children.Add(text);
        if (App.LoadBitmap(Path.Combine(AppPaths.ArtDir, $"{_game.Mascot}.png")) is { } art)
        {
            var image = new Image { Source = art, Height = 82, MaxWidth = 150, Stretch = Stretch.Uniform, Margin = new Thickness(0, 5, 14, 5), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(image, 1);
            grid.Children.Add(image);
        }
        if (!_game.AutomationOnly)
        {
            var dex = new FancyButton("Open Pokédex", Skin.GlyphLibrary, Color.FromArgb(255, 20, 20, 28));
            dex.Click += async (_, _) => await OpenDexTrackerForGame();
            var extract = new FancyButton("Extract Pokémon", Skin.GlyphDownload, Color.FromArgb(255, 20, 20, 28));
            ToolTip.SetTip(extract, "Read the party and every box of the open game and save them all in its Inspected Pokémon folder.\n" + Services.Extract.PokemonExtractor.WontWork(_game) + ".");
            extract.Click += (_, _) => PokemonExtractWindow.ShowFor(this, _game);
            var buttons = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0), Children = { dex, extract } };
            dex.HorizontalAlignment = extract.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(buttons, 2);
            grid.Children.Add(buttons);
        }
        return new Border
        {
            Margin = new Thickness(24, 18, 24, 6), CornerRadius = new CornerRadius(10), ClipToBounds = true,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Skin.Darker(c1, .25), 0), new GradientStop(Skin.Darker(c2, .35), 1) },
            },
            Child = grid,
        };
    }

    /// <summary>
    /// The console's own tools for this game: sys-botbase, Pokémon Automation, the WiFi fix, the trade bot and the Pokémon
    /// inspector (Switch); the 3DS controller and the inspector (3DS). Null = the game has none.
    /// </summary>
    private Card? BuildConsoleToolsCard()
    {
        var card = new Card(Skin.GlyphTools, "Console tools", plain: true);
        if (_game.IsSwitch)
        {
            AddSwitchTools(card);
            return card;
        }
        if (_game.Platform != Platform.N3DS && !Games3DS.All.Any(g => g.ShinyForgeId == _game.Id)) return null;
        var pad = new FancyButton("Open", "", Skin.PanelHi);
        pad.Click += async (_, _) =>
        {
            if (await IpPrompt.GetChecked3DS(this) is { } ip) new ThreeDSControllerWindow(ip).Show(Dialogs.Owner(this)!);
        };
        card.Body.Children.Add(Skin.ListRow(Skin.GlyphGame, Skin.Accent, "3DS controller", "Play the 3DS from this computer and set up ShinyForge Link on its SD card.", pad));
        // X / Y to Ultra Sun / Ultra Moon: read the party and boxes (or another 3DS's Link Trade offer) through ShinyForge Link
        if (Services.EventTrade.TradeGames.FromGameId(_game.Id) is { } v && Services.EventTrade.TradeGames.For(v).Link)
        {
            var inspect = new FancyButton("Open", "", Skin.PanelHi);
            inspect.Click += (_, _) => PokemonInspectorWindow.ShowFor(this, _game.Id);
            card.Body.Children.Add(Skin.ListRow(Skin.GlyphInfo, Skin.Accent, "Pokémon inspector", "Read your party and boxes through ShinyForge Link and see everything about each Pokémon.", inspect));
        }
        return card;
    }

    // ================================================================ helpers
    private static TextBlock Info(string t, Color? c = null) { var b = Skin.T(t, 13, c ?? Skin.Muted); b.Margin = new Thickness(0, 4); return b; }
    private void Status(string s) => Dialogs.Ui(() => StatusMessage?.Invoke(s)); // the bots and the recorder report from their own threads
    private static string? Sel(ComboBox? c) => c?.SelectedItem as string;

    /// <summary>
    /// SysBot.exe must be current before ShinyForge talks to the Switch for a hunt or a tool: an outdated one is offered as an
    /// update first (a self-built copy - with the user's own routines - is updated by building the new source, so its download
    /// page opens). False = stop here.
    /// </summary>
    private async Task<bool> SysBotCurrent()
    {
        if (await DependencyService.SysBotOutdated() is not { } o) return true;
        var update = o.SelfBuilt ? "Open the download page" : "Update now";
        var r = await Dialogs.Show(this,
            $"SysBot.exe is version {o.Installed}, but {o.Latest} is out. Please update it before continuing." +
            (o.SelfBuilt ? "\n\nYour copy is built from source (with your own routines), so it's updated by getting the new source and building it again." : ""),
            "SysBot update", update, "Continue without updating", Dialogs.Cancel);
        if (r == "Continue without updating") return true;
        if (r != update) return false;
        if (o.SelfBuilt) { Browser.Open(DependencyService.SysBotReleases); return false; }
        var dep = DependencyService.All.First(d => d.Name == "SysBot.exe");
        try { Status(await DependencyService.Install(dep, m => Dialogs.Ui(() => Status(m)))); }
        catch (Exception ex) { await Dialogs.Info(this, ex.Message, "SysBot update"); return false; }
        return await DependencyService.SysBotOutdated(fresh: true) == null;
    }

    private async Task<bool> EnsureDependency(string name)
    {
        var dep = DependencyService.All.FirstOrDefault(d => d.Name == name);
        if (dep == null) return true; // not a tool on this OS
        DependencyService.Refresh(dep);
        if (dep.State != DepState.Missing) return true;
        await ToolsPage.AskInstall(this, dep);
        DependencyService.Refresh(dep);
        return dep.State != DepState.Missing;
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.ThreeDS;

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

    public GamePage(Game game)
    {
        _game = game;
        _gs = AppSettings.Current.For(game.Id);
        _healthKey = "game-" + game.Id;

        var info = Skin.T(game.AutomationOnly
                ? $"{game.PlatformLabel}\n\nSort your Pokémon HOME boxes automatically - with ShinyForge's HOME Box Sorter or Pokémon Automation's programs."
                : $"{game.PlatformLabel}  •  Generation {game.Gen}\n\n" +
                  (HuntService.OptionsFor(game).Count > 0 || Games3DS.All.Any(p => p.ShinyForgeId == game.Id) ? "★ Automatic shiny hunting available.\n" : "") +
                  "Record gameplay in timed segments, keep your DexTracker Pokédex up to date, back up every Pokémon " +
                  "from your save into a 'Pokemon Home' folder and get a Game Info report.", 13, Skin.Muted);
        info.Margin = new Thickness(20, 24, 20, 0);
        info.MaxWidth = 640;
        info.HorizontalAlignment = HorizontalAlignment.Left;
        // the description wraps into the room beside the game's tile (a narrow window used to cut it off)
        var tile = new GameTile(game, large: true);
        DockPanel.SetDock(tile, Dock.Left);
        var header = new DockPanel { Margin = new Thickness(14, 4, 0, 0), Children = { tile, info } };
        if (game.AutomationOnly)
        {
            Content = new ScrollViewer { Content = new StackPanel { Children = { header, BuildAutomationCards() } } };
            return;
        }

        // the Python hunter (FireRed / LeafGreen) shows what it's doing right under the hunt controls
        var hunterOutput = game.Bot == BotKind.FrlgSwitch;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions(hunterOutput ? "500,360,610" : "500,610"), Margin = new Thickness(10, 6, 10, 20) };
        void Put(Control c, int col, int row) { Grid.SetColumn(c, col); Grid.SetRow(c, row); grid.Children.Add(c); }
        Put(BuildHuntCard(), 0, 0);
        Put(BuildRecordCard(), 1, 0);
        if (hunterOutput)
        {
            var output = new Card(Skin.GlyphInfo, "Hunter output");
            output.Body.Children.Add(new HunterOutputView { Height = 270 });
            Put(output, 0, 1);
            Grid.SetColumnSpan(output, 2);
        }
        var lastRow = hunterOutput ? 2 : 1;
        Put(BuildTrackerCard(), 0, lastRow);
        Put(BuildSaveCard(), 1, lastRow);
        Content = new ScrollViewer { Content = new StackPanel { Children = { header, grid } } };

        _recorder.Status += s => Dialogs.Ui(() => _recStatus.Text = s);
        _recorder.Name = game.Title;
        // a finished recording gets a text file with YouTube title ideas next to its videos
        _recorder.Finished += (session, ended) =>
        {
            if (YouTubeTitles.Write(_game, session, ended) is { } titles)
                Dialogs.Ui(() => _recStatus.Text = "Recording stopped. YouTube title ideas: " + Path.GetFileName(titles));
        };
        RunningParts.Register(this, () => _hunt3ds != null ? $"The 3DS shiny hunt ({game.Title})" : null, Stop3DSHuntAndWait);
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
        _clips.Stop();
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
        await ToolsWindow.AskInstall(this, dep);
        DependencyService.Refresh(dep);
        return dep.State != DepState.Missing;
    }
}

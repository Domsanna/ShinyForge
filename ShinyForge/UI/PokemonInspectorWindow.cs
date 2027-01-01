using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.EventTrade;

namespace ShinyForge.UI;

/// <summary>
/// The Pokémon inspector: trade a Pokémon to ShinyForge and see everything PKHeX knows about it - legal or not (authentic or
/// fake), form (Antique / Phony, Alcremie's cream and sweet, Pumpkaboo's size...), size, IVs, origin, ribbons, memories - and
/// get it back unchanged. Local wireless: a touch trade with the ESP32 board (pokeldn's trade back). Online (sys-botbase):
/// the offer is read from the trade screen and the trade is left, so nothing is traded. 3DS (Ultra Sun / Ultra Moon): the offer
/// the other 3DS makes is read from the bot 3DS's memory through ShinyForge Link. Any PKHeX file can be opened too.
/// </summary>
public sealed class PokemonInspectorWindow : Window
{
    private static PokemonInspectorWindow? _open;

    /// <summary>One inspector window at a time (the board / sys-botbase can only do one thing at a time).</summary>
    public static void ShowFor(Control owner, string? gameId)
    {
        if (_open is { IsVisible: true }) { _open.Activate(); return; }
        _open = new PokemonInspectorWindow(gameId);
        _open.Show(Dialogs.Owner(owner)!);
    }

    private const string BoardSteps =
        "1. Press Start - the ESP32 board (pokeldn) waits for a local trade.\n" +
        "2. On the console: search for a local Link Trade ({0}). {1}\n" +
        "3. Press B on the console to back out: nothing is traded, so nothing changes or evolves. Then press Stop.\n" +
        "If you confirm a trade anyway, you get ShinyForge's stand-in: trade again right away offering it, and your own Pokémon " +
        "comes back byte for byte (a trade evolution then starts evolving - press B).";

    private const string CursorStep =
        "Move the cursor over your boxes: this game shows the board the Pokémon under the cursor, and its report follows the cursor here. Don't confirm a trade.";
    private const string PickStep =
        "Pick the Pokémon to look at - don't confirm the trade. Its report shows up here. This game only shows the board a Pokémon once " +
        "it's picked (not while the cursor moves): back out of the pick and pick another to look at it too.";

    private const string OnlineSteps =
        "1. Open the game on this Switch (sys-botbase) with your save loaded, then press Start.\n" +
        "2. On the other console: Link Trade with the code shown, and offer the Pokémon to look at.\n" +
        "3. ShinyForge reads it from the trade screen and leaves the trade - nothing is traded, it never leaves your game.\n" +
        "Online needs Nintendo Switch Online on both consoles, and a Switch with custom firmware online risks a ban.";

    private const string OwnSteps =
        "1. On your 3DS (ShinyForge Link running): open Pokémon {0} with your save loaded.\n" +
        "2. Press Read my Pokémon - ShinyForge reads your party and boxes straight from the game and keeps a copy and a report of " +
        "every one in the game's Inspected Pokémon folder. Nothing is traded or changed on the 3DS.\n" +
        "3. Click any Pokémon in the list to see its report here. Moved or levelled up Pokémon in the game? Press Read my Pokémon " +
        "again - only what changed is saved again.";

    private const string ThreeDSSteps =
        "1. On the bot 3DS (ShinyForge Link running): open Pokémon {0} with your save loaded, then press Start.\n" +
        "2. On both 3DS: Link Trade over local wireless (Festival Plaza in Sun/Moon, the PSS in X/Y and ORAS), and connect to each other. The bot 3DS can be played from " +
        "here with the 3DS controller button.\n" +
        "3. On the other 3DS, pick the Pokémon to look at - its report shows up here. Don't confirm the trade on the bot 3DS: " +
        "back out (B), so nothing is traded or evolves. Pick another to look at it too, then press Stop.\n" +
        "The first time, ShinyForge learns where the game keeps the offered Pokémon: open the trade screen, let it read the memory " +
        "while nothing is picked, then pick when it says so. That takes a minute or two and is remembered.";

    private readonly ComboBox _game;
    private readonly List<GameVersion> _versions = TradeGames.EventGames.ToList();
    private readonly CheckBox _online;
    private readonly TextBox _code;
    private readonly NumericUpDown _wait;
    private readonly CheckBox _relearn = Skin.Check("Learn again where the game keeps the offered Pokémon (if nothing shows up)", false);
    private readonly CheckBox _station = Skin.Check("Another player's 3DS: Link Trade with them (needs a second 3DS)", false);
    private readonly FancyButton _readOwn = new("Read my Pokémon", Skin.GlyphPlay, Skin.Accent);
    private readonly ListBox _own = new() { Height = 300, IsVisible = false };
    private List<Services.ThreeDS.BoxSlot> _ownSlots = new();
    private readonly Control _codeRow, _waitRow;
    private readonly TextBlock _support = Skin.T("", 12), _steps = Skin.T("", 12.5, Skin.Text);
    private readonly FancyButton _start = new("Start", Skin.GlyphPlay, Skin.Accent);
    private readonly FancyButton _stop = new("Stop", Skin.GlyphStop, Skin.StopRed) { IsEnabled = false };
    private readonly TextBlock _status = Skin.T("Not running.", 15, Skin.Gold);
    private readonly LogView _log = Skin.LogBox(260);
    private readonly StackPanel _report = new() { Spacing = 6, Margin = new Thickness(18, 14, 18, 18) };
    private CancellationTokenSource? _cts;
    private Task? _run;
    private bool _closeConfirmed;

    private PokemonInspectorWindow(string? gameId)
    {
        Title = "ShinyForge - Pokémon Inspector";
        Icon = App.Icon;
        Width = 1380; Height = 900;
        MinWidth = 1000; MinHeight = 620;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var o = AppSettings.Current.EventTrade;
        var want = gameId != null && TradeGames.FromGameId(gameId) is { } fromPage ? fromPage
                 : Enum.TryParse<GameVersion>(o.Game, out var saved) ? saved : GameVersion.SW;
        var names = _versions.Select(v => $"Pokémon {TradeGames.Name(v)}" + (TradeGames.For(v).CanInspect ? "" : "  (can't be traded - open a file instead)")).ToList();
        _game = Skin.Combo(names, names[Math.Max(0, _versions.IndexOf(want))], 400);
        _online = Skin.Check("Online through this Switch's sys-botbase (reads the offer, no trade)", o.Online);
        _code = Skin.Input("", 120);
        _wait = Skin.Number(20, 300, o.WaitSeconds, 130);

        static TextBlock Head(string t) { var h = Skin.H2(t); h.Margin = new Thickness(0, 12, 0, 4); return h; }
        static TextBlock Note(string t) { var n = Skin.T(t, 13, Skin.Muted); n.VerticalAlignment = VerticalAlignment.Center; return n; }
        var openFile = new FancyButton("Open a file...", Skin.GlyphFolder, Skin.PanelHi);
        ToolTip.SetTip(openFile, "Inspect a PKHeX Pokémon file (any game: .pk9, .pa9, .pk8, .pb8, .pa8, .pb7, .pk7, .pk6 ...).");
        var folder = new FancyButton("Open folder", Skin.GlyphFolder, Skin.PanelHi);
        ToolTip.SetTip(folder, "A copy of every Pokémon looked at, with its report as a text file (the game's Inspected Pokémon folder in your ShinyForge Games folder).");
        _steps.MaxWidth = 500;
        _codeRow = Skin.Wrap(Note("Link Trade code (8 digits, blank = the game's default / random online):"), _code);
        _waitRow = Skin.Wrap(Note("Wait for a trainer (s, online):"), _wait);
        var left = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 4, Width = 530,
            Children =
            {
                Head("Game"), _game, _support,
                Head("How"), _online, _station, _relearn,
                _codeRow,
                _waitRow,
                _steps,
                Head("Inspect"), Skin.Wrap(_readOwn, _start, _stop), _status, _own, Skin.Wrap(openFile, folder),
                _log,
            },
        };
        _log.Height = 260;
        var right = new Border
        {
            Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Margin = new Thickness(6, 16, 16, 16),
            Child = new ScrollViewer { Content = _report },
        };
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Grid.SetColumn(right, 1);
        root.Children.Add(new ScrollViewer { Content = left });
        root.Children.Add(right);
        Content = root;
        Skin.Frame(this, Skin.GlyphInfo, "Pokémon inspector", "Everything about a Pokémon - traded in and given back unchanged, or opened from a file.");
        _report.Children.Add(Skin.MutedText("Trade a Pokémon to ShinyForge (Start) or open a PKHeX file - its report shows here: legal or not, form, size, IVs, origin, ribbons and more."));

        _game.SelectionChanged += (_, _) => Refill();
        _online.IsCheckedChanged += (_, _) => Refill();
        _station.IsCheckedChanged += (_, _) => Refill();
        _readOwn.Click += async (_, _) => await ReadOwn();
        _own.SelectionChanged += (_, _) =>
        {
            if (_own.SelectedIndex < 0 || _own.SelectedIndex >= _ownSlots.Count) return;
            var s = _ownSlots[_own.SelectedIndex];
            Show(s.Pokemon, s.Where);   // its copy and report were saved when it was read
        };
        _start.Click += async (_, _) => await StartInspector();
        _stop.Click += (_, _) => { _cts?.Cancel(); _status.Text = "Stopping..."; };
        folder.Click += (_, _) => OsInfo.OpenFolder(Directory.CreateDirectory(TrainerFolder(Version)).FullName);
        openFile.Click += async (_, _) =>
        {
            if (await Dialogs.PickFile(this, "Choose a Pokémon file", TrainerFolder(Version),
                    ("Pokémon files", new[] { "*.pk9", "*.pa9", "*.pk8", "*.pb8", "*.pa8", "*.pb7", "*.pk7", "*.pk6", "*.pk5", "*.pk4", "*.pk3" })) is not { } f) return;
            if (ReceivedPokemon.Read(f) is { } pk) Show(pk, Path.GetFileName(f));
            else { _report.Children.Clear(); _report.Children.Add(Skin.T("PKHeX can't read this file as a Pokémon.", 13, Skin.Bad)); }
        };
        Closing += async (_, e) =>
        {
            if (_cts == null || _closeConfirmed) return;
            e.Cancel = true;
            if (!await Dialogs.YesNo(this, "The inspector is running - if a Pokémon was traded to the board and not back yet, " +
                                           "it stays saved as a file only. Stop it and close?", Title!)) return;
            _cts?.Cancel();
            _closeConfirmed = true;
            Close();
        };
        RunningParts.Register(this, () => _cts != null ? "The Pokémon inspector" : null, () => RunningParts.StopAndWait(_cts, _run));
        Closed += (_, _) => { if (_cts == null) RunningParts.Unregister(this); if (_open == this) _open = null; };
        Refill();
    }

    private GameVersion Version => _game.SelectedIndex >= 0 ? _versions[_game.SelectedIndex] : GameVersion.SW;

    private void Refill()
    {
        var link = TradeGames.For(Version).Link;
        var online = _online.IsChecked == true && !link;
        _online.IsVisible = _codeRow.IsVisible = _waitRow.IsVisible = !link;
        var own = link && _station.IsChecked != true;
        _station.IsVisible = link;
        _relearn.IsVisible = link && !own;
        _readOwn.IsVisible = own;
        _start.IsVisible = _stop.IsVisible = !own;
        _own.IsVisible = own && _ownSlots.Count > 0;
        var cant = PokemonInspector.CantInspect(Version, online);
        _support.Text = cant == null ? "✔ " + TradeGames.For(Version).Note : "✖ " + cant;
        _support.Foreground = Skin.B(cant == null ? Skin.Good : Skin.Warn);
        var host = BoardDistributor.HostFor(Version);
        _steps.Text = own ? string.Format(OwnSteps, TradeGames.Name(Version)) : link ? string.Format(ThreeDSSteps, TradeGames.Name(Version)) : online ? OnlineSteps : string.Format(BoardSteps, host?.ConsoleSteps.TrimEnd('.') ?? "",
            PokemonInspector.FollowsCursor(Version) ? CursorStep : PickStep);
        _wait.IsEnabled = online;
        _start.IsEnabled = cant == null && _cts == null;
    }

    private void Say(string line) => Dialogs.Ui(() => _log.Append(line));

    private void Show(PKM pk, string caption)
    {
        _report.Children.Clear();
        try { ReceivedPokemonWindow.Render(_report, PokemonReport.Of(pk), pk, caption); }
        catch (Exception e) { _report.Children.Add(Skin.T("Couldn't read this Pokémon: " + e.Message, 13, Skin.Bad)); }
    }

    /// <summary>
    /// The Pokémon looked at go into the game's Collection Tracker spreadsheet and DexTracker (only empty slots are filled).
    /// </summary>
    private async Task UpdateTrackers(GameVersion v)
    {
        if (InspectedTracker.GameOf(v) is not { } game) return;
        Say("Updating the Collection Tracker and DexTracker with the Pokémon looked at...");
        await InspectedTracker.SyncAsync(game, s => Dialogs.Ui(() => Say(s)));
    }

    /// <summary>The trainer name for this inspection (asked every time, the last one pre-filled); null if cancelled.</summary>
    private async Task<string?> AskTrainer(GameVersion v)
    {
        if (InspectedTracker.GameOf(v) is not { } game) return "";
        if (await TrainerPrompt.Ask(this, game) is not { } name) return null;
        Say($"Trainer: {name} - Pokémon go in {InspectedTracker.FolderFor(v, name)}");
        return name;
    }

    /// <summary>The inspected Pokémon folder of the trainer typed last for the game.</summary>
    private static string TrainerFolder(GameVersion v) =>
        InspectedTracker.FolderFor(v, InspectedTracker.GameOf(v) is { } g ? InspectedTracker.CurrentTrainer(g) : null);

    /// <summary>One 3DS: read the party and boxes of the game running on it and list them.</summary>
    private async Task ReadOwn()
    {
        if (await IpPrompt.GetChecked3DS(this) is not { } host) return;
        var v = Version;
        if (await AskTrainer(v) is not { } trainer) return;
        _readOwn.IsEnabled = false;
        _status.Text = "Reading your party and boxes from the 3DS...";
        try
        {
            var list = await PokemonInspector.ReadOwnAsync(v, host, s => Dialogs.Ui(() => Say(s)));
            _ownSlots = list;
            _own.ItemsSource = list.Select(s => $"{s.Where}:  {ReceivedPokemon.NameOf(s.Pokemon)}  (Lv. {s.Pokemon.CurrentLevel})").ToList();
            _own.IsVisible = list.Count > 0;
            var party = list.Count(s => s.InParty);
            if (list.Count == 0) { _status.Text = "No Pokémon found in the party or boxes."; Say(_status.Text); return; }
            Say($"Read {party} in the party and {list.Count - party} in the boxes.");
            // a copy and a report of every one, so nobody has to click through them all
            var last = DateTime.MinValue;
            var saved = false;   // a progress update still queued after the end mustn't cover the final status
            var written = await Task.Run(() => PokemonInspector.SaveAll(list.Select(s => s.Pokemon).ToList(), v, trainer, (i, n) =>
            {
                if (i >= n || (DateTime.UtcNow - last).TotalMilliseconds < 200) return;
                last = DateTime.UtcNow;
                Dialogs.Ui(() => { if (!saved) _status.Text = $"Saving a copy and report of each one ({i} of {n})..."; });
            }));
            saved = true;
            _status.Text = $"Read {party} in the party and {list.Count - party} in the boxes - copies and reports are in the game's Inspected Pokémon " +
                           $"folder ({(written == list.Count ? "all new" : $"{written} new or changed, the rest already there")}). Click one to see its report.";
            Say(_status.Text);
            await UpdateTrackers(v);
        }
        catch (Exception e)
        {
            _status.Text = "Couldn't read the 3DS: " + e.Message;
            Say(_status.Text);
            HealthMonitor.Report(PokemonInspector.Feature, HealthState.Error, e.Message);
        }
        finally { _readOwn.IsEnabled = true; }
    }

    private async Task StartInspector()
    {
        var link = TradeGames.For(Version).Link;
        var online = _online.IsChecked == true && !link;
        string? host = null;
        if (link && (host = await IpPrompt.GetChecked3DS(this)) == null) return;
        var code = (_code.Text ?? "").Trim();
        if (!link && code.Length > 0 && EventTradeRunner.ParseCode(code) == null)
        {
            await Dialogs.Info(this, "The Link Trade code must have 8 digits (or leave it blank).", Title!);
            return;
        }
        if (online && !await IpPrompt.EnsureSwitch(this)) return;
        if (online && HuntService.IsPythonHuntRunning())
        {
            await Dialogs.Info(this, "A shiny hunt is using the Switch right now - stop it before starting the inspector.", Title!);
            return;
        }
        var v = Version;
        if (await AskTrainer(v) is not { } trainer) return;
        await Task.Run(() => InspectedTracker.Organize(v, trainer));   // copies saved before go into their Event / Shiny / OT folders
        var inspector = new PokemonInspector { ThreeDSHost = host ?? "", Relearn = _relearn.IsChecked == true, Trainer = trainer };
        var looked = 0;
        inspector.Inspected += _ => Interlocked.Increment(ref looked);
        inspector.Log += Say;
        inspector.Status += s => Dialogs.Ui(() => _status.Text = s);
        inspector.Inspected += seen => Dialogs.Ui(() => Show(seen.Pokemon, Path.GetFileName(seen.File)));
        _cts = new CancellationTokenSource();
        _start.IsEnabled = false;
        _stop.IsEnabled = true;
        _log.Clear();
        try { await (_run = inspector.RunAsync(v, online, code, (int)(_wait.Value ?? 60), _cts.Token)); }
        catch (OperationCanceledException) { _status.Text = "Stopped."; }
        catch (Exception e)
        {
            Say("Stopped: " + e.Message);
            _status.Text = "Stopped: " + e.Message;
            HealthMonitor.Report(PokemonInspector.Feature, HealthState.Error, e.Message);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (!IsVisible) RunningParts.Unregister(this);   // the window was closed meanwhile
            if (link) _relearn.IsChecked = false;
            if (looked > 0) await UpdateTrackers(v);
            _stop.IsEnabled = false;
            Refill();
        }
    }
}

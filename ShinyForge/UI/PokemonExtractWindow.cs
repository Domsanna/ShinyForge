using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.OpenHome;
using ShinyForge.Services.EventTrade;
using ShinyForge.Services.Extract;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.UI;

/// <summary>
/// Extract Pokémon: reads the party and every box of the game that's open and connected, and saves a copy and a report of each
/// Pokémon in the game's Inspected Pokémon folder. What is already saved is skipped. Says first that this needs a hacked
/// console, and leads to trade inspection for one that isn't.
/// </summary>
public sealed class PokemonExtractWindow : Window
{
    private static PokemonExtractWindow? _open;

    /// <summary>One window at a time (a console answers one program at a time); another game's idle window is replaced.</summary>
    public static void ShowFor(Control owner, Game game)
    {
        if (_open is { IsVisible: true } w)
        {
            if (w._game.Id == game.Id || w._cts != null) { w.Activate(); return; }
            w.Close();
        }
        _open = new PokemonExtractWindow(game);
        _open.Show(Dialogs.Owner(owner)!);
    }

    private readonly Game _game;
    private readonly IReadOnlyList<ExtractWay> _ways;
    private readonly ComboBox _way;
    private readonly TextBlock _steps = Skin.T("", 12.5, Skin.Text);
    private readonly FancyButton _read = new("Read and save my Pokémon", Skin.GlyphPlay, Skin.Accent);
    private readonly FancyButton _stop = new("Stop", Skin.GlyphStop, Skin.StopRed) { IsEnabled = false };
    private readonly TextBlock _status = Skin.T("Not running.", 15, Skin.Gold);
    private readonly ListBox _list = new() { Height = 260, IsVisible = false };
    private readonly LogView _log = Skin.LogBox(160);
    private readonly StackPanel _report = new() { Spacing = 6, Margin = new Thickness(18, 14, 18, 18) };
    private List<BoxSlot> _slots = new();
    private CancellationTokenSource? _cts;

    internal PokemonExtractWindow(Game game)
    {
        _game = game;
        _ways = PokemonExtractor.Ways(game);
        Title = "ShinyForge - Extract Pokémon";
        Icon = App.Icon;
        Width = 1240; Height = 900;
        MinWidth = 980; MinHeight = 600;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        static TextBlock Head(string t) { var h = Skin.H2(t); h.Margin = new Thickness(0, 12, 0, 4); return h; }
        var names = _ways.Select(PokemonExtractor.Name).ToList();
        _way = Skin.Combo(names, names[0], 400);
        _way.IsVisible = names.Count > 1;
        _steps.MaxWidth = 500;

        var hacked = _ways.Any(w => w != ExtractWay.Emulator);
        var notice = new StackPanel { Spacing = 6 };
        notice.Children.Add(Skin.T("⚠  " + PokemonExtractor.WontWork(game), 14.5, Skin.Warn));
        if (hacked) notice.Children.Add(Skin.T("ShinyForge reads your party and boxes from the game's memory. Only a console with custom firmware allows that, with the game open and the console connected to ShinyForge."
            + (_ways.Contains(ExtractWay.Emulator) ? " ShinyForge's own emulator works too." : ""), 12.5, Skin.Text));
        notice.Children.Add(Skin.T(PokemonExtractor.NotHacked(game), 12.5, Skin.Text));
        if (PokemonExtractor.HasTradeInspection(game))
        {
            var trade = new FancyButton("Trade inspection", Skin.GlyphInfo, Skin.PanelHi) { HorizontalAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(trade, "Look at Pokémon one at a time in a Link Trade. Nothing is traded.");
            trade.Click += (_, _) => PokemonInspectorWindow.ShowFor(this, game.Id);
            notice.Children.Add(trade);
        }
        var folder = new FancyButton("Open folder", Skin.GlyphFolder, Skin.PanelHi);
        ToolTip.SetTip(folder, "The game's Inspected Pokémon folder, where the copies and reports are saved.");
        folder.Click += (_, _) => OsInfo.OpenFolder(Directory.CreateDirectory(InspectedTracker.FolderFor(_game, InspectedTracker.CurrentTrainer(_game))).FullName);

        var left = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 4, Width = 530,
            Children =
            {
                new Border { Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(Skin.Warn), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Child = notice },
                Head("Before you start"), _way, _steps,
                Head("Extract"),
                Skin.Small("Saves a copy and a report of every Pokémon in the game's Inspected Pokémon folder. Pokémon already saved there are skipped; one that changed (levelled up, evolved) replaces its old copy. Nothing in the game is changed."),
                Skin.Wrap(_read, _stop, folder), _status, _list, _log,
            },
        };
        _log.Height = 160;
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
        Skin.Frame(this, Skin.GlyphDownload, "Extract Pokémon", $"Pokémon {game.Title}: save your whole party and every box at once.");
        _report.Children.Add(Skin.MutedText("After reading, click a Pokémon in the list to see its report here."));

        _way.SelectionChanged += (_, _) => _steps.Text = PokemonExtractor.Steps(_game, Way);
        _steps.Text = PokemonExtractor.Steps(_game, Way);
        _read.Click += async (_, _) => await Extract();
        _stop.Click += (_, _) => { _cts?.Cancel(); _status.Text = "Stopping..."; };
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedIndex < 0 || _list.SelectedIndex >= _slots.Count) return;
            var s = _slots[_list.SelectedIndex];
            _report.Children.Clear();
            try { ReceivedPokemonWindow.Render(_report, PokemonReport.Of(s.Pokemon), s.Pokemon, s.Where); }
            catch (Exception e) { _report.Children.Add(Skin.T("Couldn't read this Pokémon: " + e.Message, 13, Skin.Bad)); }
        };
        RunningParts.Register(this, () => _cts != null ? $"Extracting Pokémon (Pokémon {_game.Title})" : null, () => _cts?.Cancel(), _game);
        Closed += (_, _) => { _cts?.Cancel(); RunningParts.Unregister(this); if (_open == this) _open = null; };
    }

    private ExtractWay Way => _ways[Math.Max(0, _way.SelectedIndex)];

    private void Say(string line) => Dialogs.Ui(() => _log.Append(line));

    /// <summary>What is using the console now (sys-botbase and ShinyForge Link serve one at a time), or null.</summary>
    private static string? Busy(ExtractWay way)
    {
        if (way == ExtractWay.Emulator) return null;
        var parts = RunningParts.Find().Where(p => !p.Name.StartsWith("Extracting")).ToList();
        var inspector = parts.FirstOrDefault(p => p.Name.Contains("inspector", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("trade", StringComparison.OrdinalIgnoreCase))?.Name;
        if (way != ExtractWay.Switch) return parts.FirstOrDefault(p => p.Game?.Platform == Platform.N3DS)?.Name ?? inspector;
        if (HuntService.IsPythonHuntRunning()) return "The shiny hunter";
        if (EncounterBotService.IsRunning) return "The encounter bot";
        if (HuntService.SysBotProcesses().Any()) return "SysBot.exe";
        return TurboService.Describe() ?? inspector;
    }

    private async Task Extract()
    {
        if (_cts != null) return;
        var way = Way;
        var cts = _cts = new CancellationTokenSource();   // set first: a second click can't start a second read
        _read.IsEnabled = _way.IsEnabled = false;
        try
        {
            if (await Task.Run(() => Busy(way)) is { } busy)
            {
                await Dialogs.Info(this, $"{busy} is using the console right now. Stop it before extracting your Pokémon.", Title!);
                return;
            }
            string host = "";
            if (way == ExtractWay.Switch) { if (!await IpPrompt.EnsureSwitch(this)) return; host = AppSettings.Current.SwitchIP; }
            else if (way != ExtractWay.Emulator) { if (await IpPrompt.GetChecked3DS(this) is not { } ip) return; host = ip; }
            if (await TrainerPrompt.Ask(this, _game) is not { } trainer) return;

            _stop.IsEnabled = true;
            _log.Clear();
            _list.IsVisible = false;
            _status.Text = "Reading your party and boxes...";
            var finished = false;   // a progress update still queued after the end mustn't cover the final status
            var result = await PokemonExtractor.ReadAsync(_game, way, host, AppSettings.Current.SwitchPort,
                s => Dialogs.Ui(() => { if (!finished) _status.Text = s; }), cts.Token);
            finished = true;
            _slots = result.Pokemon;
            _list.ItemsSource = _slots.Select(s => $"{s.Where}:  {ReceivedPokemon.NameOf(s.Pokemon)}  (Lv. {s.Pokemon.CurrentLevel})").ToList();
            _list.IsVisible = true;
            var party = _slots.Count(s => s.InParty);
            Say($"Read {party} in the party and {_slots.Count - party} in the boxes.");
            foreach (var n in result.Notes) Say(n);
            Say("Saving in " + InspectedTracker.FolderFor(_game, trainer));

            var last = DateTime.MinValue;
            var saved = false;
            var count = await Task.Run(() => PokemonInspector.SaveNew(_slots.Select(s => s.Pokemon).ToList(), _game, trainer, (i, n) =>
            {
                if (i >= n || (DateTime.UtcNow - last).TotalMilliseconds < 200) return;
                last = DateTime.UtcNow;
                Dialogs.Ui(() => { if (!saved) _status.Text = $"Saving a copy and report of each one ({i} of {n})..."; });
            }, cts.Token));
            saved = true;
            _status.Text = $"{(count.Failed == 0 ? "✔" : "⚠")} {count.New} new saved, {count.Updated} updated, {count.Already} already saved (skipped)" +
                           (count.Failed > 0 ? $", {count.Failed} couldn't be saved (see ShinyForge's log)" : "") + "." +
                           (result.Notes.Any(n => n.StartsWith('⚠')) ? " Not everything could be read - see below." : "");
            Say(_status.Text);
            _stop.IsEnabled = false;
            if (count.New + count.Updated > 0)
            {
                Say("Updating the Collection Tracker and DexTracker...");
                await InspectedTracker.SyncAsync(_game, Say);
            }
            // nothing new to save, but OpenHome may still miss some (it was open last time, or was installed since)
            else await OpenHomeBanks.FillAsync(_game, Say);
        }
        catch (OperationCanceledException) { _status.Text = "Stopped. Pokémon saved before you stopped are kept."; Say(_status.Text); }
        catch (Exception e)
        {
            _status.Text = "Couldn't extract your Pokémon: " + e.Message;
            Say(_status.Text);
            AppPaths.Log($"Extract: {_game.Title} ({way}): {e}");
        }
        finally
        {
            _cts = null;
            cts.Dispose();
            _stop.IsEnabled = false;
            _read.IsEnabled = _way.IsEnabled = true;
        }
    }
}

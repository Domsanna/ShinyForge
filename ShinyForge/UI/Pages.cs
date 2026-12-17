using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>What runs right now: hunters, bots and recordings, and the hunts whose timer is counting.</summary>
public sealed record RunningNow(List<RunningParts.Part> Parts, List<(HuntProfile Hunt, int Encounters)> Hunts, List<PaRun> Pa)
{
    public static readonly RunningNow Nothing = new(new(), new(), new());

    /// <summary>Looks everything up (process scans, the hunt logs) - call it off the window's thread.</summary>
    public static RunningNow Find()
    {
        var parts = RunningParts.Find();
        var hunts = HuntProfiles.All
            .Where(p => p.State == HuntState.Active && (p.TimerRunning || (p.Game is { } g && HuntProfiles.IsHunting(g))))
            .Select(p => (p, HuntProfiles.Encounters(p, out _))).ToList();
        List<PaRun> pa;
        try { pa = PaRuns.Running(); } catch (Exception e) { AppPaths.Log("Running now (Pokémon Automation): " + e.Message); pa = new(); }
        return new RunningNow(parts, hunts, pa);
    }

    public bool Any => Parts.Count > 0 || Hunts.Count > 0 || Pa.Count > 0;

    /// <summary>One line each, for the sidebar box.</summary>
    public List<string> Lines() =>
        Hunts.Select(h => $"● {h.Hunt.GameTitle}  •  {h.Encounters:N0}")
            .Concat(Pa.Select(r => $"● PA: {r.Name}" + (r.Count > 0 ? $"  •  {r.Count:N0}" : "")))
            .Concat(Parts.Select(p => "● " + p.Name)).ToList();
}

/// <summary>The start page: what's running, the games opened last, and whether everything is OK.</summary>
public sealed class HomePage : UserControl, IDisposable
{
    private readonly MainWindow _main;
    private readonly StackPanel _running = new() { Spacing = 8 };
    private readonly StackPanel _status = new() { Spacing = 8 };

    public HomePage(MainWindow main)
    {
        _main = main;
        var root = new StackPanel { Margin = new Thickness(32, 26, 32, 30), Spacing = 4, MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(Skin.Title("Home"));
        root.Children.Add(Skin.MutedText("Hunt shinies, record your gameplay, track your collection and back up your Pokémon."));

        root.Children.Add(Skin.Section("Running now"));
        root.Children.Add(_running);
        // the PC controller and the 3DS: off here = the 3DS controller window leaves the controller alone (for the emulator)
        var pad = Skin.Check("My PC controller also controls the 3DS (in the 3DS controller window). It pauses by itself while ShinyForge's emulator is open.",
                             AppSettings.Current.ThreeDSGamepad);
        pad.IsCheckedChanged += (_, _) => { AppSettings.Current.ThreeDSGamepad = pad.IsChecked == true; AppSettings.Current.Save(); };
        root.Children.Add(pad);

        root.Children.Add(Skin.Section("Your games"));
        var recent = AppSettings.Current.RecentGames.Select(Find).OfType<Game>().Take(4).ToList();
        var all = new FancyButton("All games", Skin.GlyphGame, Skin.PanelHi);
        all.Click += (_, _) => _main.ShowGames();
        if (recent.Count == 0)
            root.Children.Add(Skin.Wrap(Skin.MutedText("The games you open show up here."), all));
        else
        {
            var tiles = new WrapPanel { Margin = new Thickness(-6, 0, 0, 0) };
            foreach (var g in recent)
            {
                var tile = new GameTile(g) { Margin = new Thickness(6) };
                tile.Clicked += _main.OpenGame;
                tiles.Children.Add(tile);
            }
            root.Children.Add(tiles);
            root.Children.Add(Skin.Wrap(all));
        }

        root.Children.Add(Skin.Section("Status"));
        root.Children.Add(_status);
        Content = new ScrollViewer { Content = root };

        ShowRunning(main.LastRunning);
        ShowStatus();
        main.RunningUpdated += ShowRunning;
        HealthMonitor.Updated += StatusChanged;
        DependencyService.UpdatesChanged += StatusChanged;
    }

    public void Dispose()
    {
        _main.RunningUpdated -= ShowRunning;
        HealthMonitor.Updated -= StatusChanged;
        DependencyService.UpdatesChanged -= StatusChanged;
    }

    private static Game? Find(string id) => id == GameCatalog.Home.Id ? GameCatalog.Home : GameCatalog.All.FirstOrDefault(g => g.Id == id);

    private void ShowRunning(RunningNow now)
    {
        _running.Children.Clear();
        if (!now.Any)
        {
            var games = new FancyButton("Choose a game", Skin.GlyphGame, Skin.Accent);
            games.Click += (_, _) => _main.ShowGames();
            _running.Children.Add(Skin.ListRow(Skin.GlyphInfo, Skin.Muted, "Nothing is running", "Open a game to start a shiny hunt or a recording.", games));
            return;
        }
        foreach (var (hunt, encounters) in now.Hunts)
        {
            FancyButton? open = null;
            if (hunt.Game is { } g)
            {
                open = new FancyButton("Open game", Skin.GlyphGame, Skin.PanelHi);
                open.Click += (_, _) => _main.OpenGame(g);
            }
            _running.Children.Add(Skin.ListRow(Skin.GlyphSparkle, Skin.Gold, $"Hunt \"{hunt.Name}\"  •  Pokémon {hunt.GameTitle}",
                $"{HuntProfiles.Format(hunt.Time)} of hunting  •  {encounters:N0} encounter{(encounters == 1 ? "" : "s")}", open));
        }
        foreach (var run in now.Pa)
        {
            FancyButton? open = null;
            if (run.Game is { } g)
            {
                open = new FancyButton("Open game", Skin.GlyphGame, Skin.PanelHi);
                open.Click += (_, _) => _main.OpenGame(g);
            }
            var minutes = (int)(DateTime.Now - run.Started).TotalMinutes;
            _running.Children.Add(Skin.ListRow(Skin.GlyphPlay, Skin.Good,
                $"Pokémon Automation: {run.Name}" + (run.Game is { } pg ? $"  •  Pokémon {pg.Title}" : ""),
                $"Running for {minutes / 60}h {minutes % 60:00}m" + (run.StatsText.Length > 0 ? "  •  " + run.StatsText : "") +
                "  •  stop it in Pokémon Automation", open));
        }
        foreach (var part in now.Parts)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (part.Game is { } g)
            {
                var open = new FancyButton("Open game", Skin.GlyphGame, Skin.PanelHi);
                open.Click += (_, _) => _main.OpenGame(g);
                buttons.Children.Add(open);
            }
            var stop = new FancyButton("Stop", Skin.GlyphStop, Skin.StopRed);
            stop.Click += async (_, _) =>
            {
                if (!await Dialogs.YesNo(_main, $"Stop {part.Name}?")) return;
                stop.IsEnabled = false;
                await Task.Run(() => { try { part.Stop(); } catch (Exception e) { AppPaths.Log($"Stopping {part.Name}: {e.Message}"); } });
            };
            buttons.Children.Add(stop);
            _running.Children.Add(Skin.ListRow(Skin.GlyphPlay, Skin.Good, part.Name, null, buttons));
        }
    }

    private void StatusChanged() => Dialogs.Ui(ShowStatus);

    private void ShowStatus()
    {
        _status.Children.Clear();
        var state = HealthMonitor.Overall;
        var problems = HealthMonitor.Items.Count(i => i.State != HealthState.Ok);
        var details = new FancyButton("Details", Skin.GlyphInfo, Skin.PanelHi);
        details.Click += (_, _) => _main.ShowHealth();
        _status.Children.Add(state == HealthState.Ok
            ? Skin.ListRow(Skin.GlyphCheck, Skin.Good, "All systems OK", HealthMonitor.LastRun == default ? "Checking..." : $"Checked at {HealthMonitor.LastRun:HH:mm}", details)
            : Skin.ListRow(Skin.GlyphWarn, state == HealthState.Error ? Skin.Bad : Skin.Warn, $"{problems} problem{(problems == 1 ? "" : "s")}",
                HealthMonitor.Items.FirstOrDefault(i => i.State != HealthState.Ok) is { } first ? $"{first.Feature}: {first.Message}" : null, details));
        var tools = new FancyButton("Tools & Updates", Skin.GlyphTools, Skin.PanelHi);
        tools.Click += (_, _) => _main.ShowTools();
        _status.Children.Add(UpdateWatcher.BannerText() is { } updates
            ? Skin.ListRow(Skin.GlyphDownload, Skin.Warn, "Updates are waiting", updates, tools)
            : Skin.ListRow(Skin.GlyphCheck, Skin.Good, "Your tools are up to date", null, tools));
    }
}

/// <summary>Every game, Switch and 3DS (and older) together, with filters and a search box.</summary>
public sealed class GamesPage : UserControl
{
    public event Action<Game>? Chosen;
    private readonly StackPanel _list = new() { Spacing = 4 };
    private readonly TextBox _search = Skin.Input("", 240);
    private readonly List<(string Key, FancyButton Chip)> _chips = new();
    private string _filter;

    public GamesPage()
    {
        _filter = AppSettings.Current.LastPlatform is "switch" or "3ds" or "bot" ? AppSettings.Current.LastPlatform : "";
        var root = new StackPanel { Margin = new Thickness(28, 22, 20, 30), Spacing = 4 };
        root.Children.Add(Skin.Title("Games"));
        root.Children.Add(Skin.MutedText("BOT = automatic shiny hunting. Every game can record gameplay, track your collection and back up its save."));
        var filters = Skin.Wrap();
        foreach (var (key, text) in new[] { ("", "All"), ("switch", "Nintendo Switch"), ("3ds", "3DS and older"), ("bot", "With a bot") })
        {
            var chip = new FancyButton(text, "", Skin.PanelHi) { Height = 30 };
            chip.Click += (_, _) => { _filter = key; AppSettings.Current.LastPlatform = key; AppSettings.Current.Save(); Fill(); };
            _chips.Add((key, chip));
            filters.Children.Add(chip);
        }
        _search.PlaceholderText = "Search games";
        _search.Height = 30;
        _search.TextChanged += (_, _) => Fill();
        filters.Children.Add(_search);
        filters.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(filters);
        root.Children.Add(_list);
        Content = new ScrollViewer { Content = root };
        Fill();
    }

    private void Fill()
    {
        foreach (var (key, chip) in _chips) chip.BaseColor = key == _filter ? Skin.Accent : Skin.PanelHi;
        var text = _search.Text?.Trim() ?? "";
        var handheld = GameCatalog.ForHandheld.GroupBy(g => g.PlatformLabel).Reverse();   // newest console first
        var groups = GameCatalog.SwitchTiles.GroupBy(g => g.PlatformLabel).Concat(handheld);
        _list.Children.Clear();
        foreach (var grp in groups)
        {
            var games = grp.Where(g => _filter switch
                {
                    "switch" => g.IsSwitch,
                    "3ds" => !g.IsSwitch,
                    "bot" => GameTile.HasBot(g),
                    _ => true,
                })
                .Where(g => text.Length == 0 || ("Pokémon " + g.Title).Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (games.Count == 0) continue;
            var header = Skin.T(grp.Key, 13, Skin.Muted, FontWeight.SemiBold, false);
            header.Margin = new Thickness(4, 18, 0, 0);
            _list.Children.Add(header);
            var wrap = new WrapPanel { Margin = new Thickness(-6, 0, 0, 0) };
            foreach (var game in games)
            {
                var tile = new GameTile(game) { Margin = new Thickness(6) };
                tile.Clicked += g => Chosen?.Invoke(g);
                wrap.Children.Add(tile);
            }
            _list.Children.Add(wrap);
        }
        if (_list.Children.Count == 0)
        {
            var none = Skin.MutedText(text.Length > 0 ? $"No games match \"{text}\"." : "No games here.");
            none.Margin = new Thickness(4, 20, 0, 0);
            _list.Children.Add(none);
        }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.OpenHome;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.UI;

/// <summary>The game page: the collection tracker (DexTracker, spreadsheets, save monitoring).</summary>
public sealed partial class GamePage
{
    private Card BuildTrackerCard()
    {
        var card = new Card(Skin.GlyphSheet, "Collection Tracker → DexTracker", Skin.Good, plain: true);
        var dexId = DexTrackerService.DexFor(_game);
        card.Body.Children.Add(Info("Sync marks every Pokémon in your party and boxes in DexTracker " +
                                    (dexId != null ? $"(National, Form and {dexId.Replace(" Dex", "")} Pokédex)" : "(National and Form Dex)") +
                                    ". Only empty slots are filled."));
        var wb = SpreadsheetService.FindWorkbook(_game);
        _sheetLabel = Info(SpreadsheetService.Describe(_game, wb), wb != null ? Skin.Text : Skin.Muted);
        var change = new FancyButton("Choose spreadsheet", Skin.GlyphSheet, Skin.PanelHi);
        change.Click += async (_, _) =>
        {
            var cur = SpreadsheetService.FindWorkbook(_game);
            var start = cur != null ? Path.GetDirectoryName(cur) : Directory.Exists(AppSettings.Current.SpreadsheetRoot) ? AppSettings.Current.SpreadsheetRoot : SpreadsheetService.BundledRoot;
            if (await Dialogs.PickFile(this, "Choose the Pokédex tracker", start, ("Excel workbooks", new[] { "*.xlsm", "*.xlsx" })) is not { } file) return;
            _gs.SpreadsheetPath = file;
            AppSettings.Current.Save();
            RefreshSheetLabel();
        };
        var auto = new FancyButton("Auto-recognize", Skin.GlyphSync, Skin.PanelHi);
        auto.Click += (_, _) => { _gs.SpreadsheetPath = ""; AppSettings.Current.Save(); RefreshSheetLabel(); };
        var open = new FancyButton("Open", Skin.GlyphSheet, Skin.PanelHi);
        open.Click += (_, _) => { if (SpreadsheetService.FindWorkbook(_game) is { } cur) OsInfo.Open(cur); };
        _openSheet = open;
        _autoSheet = auto;
        _openSheet.IsVisible = _autoSheet.IsVisible = wb != null || !string.IsNullOrWhiteSpace(_gs.SpreadsheetPath);

        var sources = new List<string> { "Save file" };
        if (_game.Bot == BotKind.FrlgSwitch) sources.Insert(0, "Live from the Switch (party + PC boxes)");
        _trackSource = Skin.Combo(sources, sources.Contains(_gs.TrackerSource) ? _gs.TrackerSource : null, 360);   // remembered per game
        _trackLive = (Sel(_trackSource) ?? "").StartsWith("Live");
        _trackSource.SelectionChanged += (_, _) =>
        {
            _trackLive = (Sel(_trackSource) ?? "").StartsWith("Live");
            _gs.TrackerSource = Sel(_trackSource) ?? "";
            AppSettings.Current.Save();
            if (_gs.AutoMonitor) SetMonitoring(true);   // monitor what's chosen now (the live timer or the save folder)
        };
        card.Body.Children.Add(Skin.Row(Skin.T("Read from", 13, Skin.Text, wrap: false), _trackSource));
        var sync = new FancyButton("Sync now", Skin.GlyphSync, Skin.Accent);
        sync.Click += async (_, _) => await SyncTracker(manual: true);
        _autoMonitor = Skin.Check("Monitor automatically", false);
        _autoMonitor.IsCheckedChanged += (_, _) => SetMonitoring(_autoMonitor.IsChecked == true);
        card.Body.Children.Add(Skin.Wrap(sync, _autoMonitor));
        card.Body.Children.Add(Skin.Section("Save file", 14));

        _trackSaveLabel = Info("Save file: searching...");
        var pickSave = new FancyButton("Choose save file...", Skin.GlyphSave, Skin.PanelHi);
        pickSave.Click += async (_, _) => await ChooseTrackerSave();
        var autoSave = new FancyButton("Use auto-detected", Skin.GlyphSync, Skin.PanelHi);
        autoSave.Click += (_, _) => { _gs.SaveFilePath = ""; AppSettings.Current.Save(); UpdateTrackerSaveLabel(); };
        card.Body.Children.Add(_trackSaveLabel);
        card.Body.Children.Add(Skin.Wrap(pickSave, autoSave));

        card.Body.Children.Add(Skin.Section("Tracker spreadsheet", 14));
        card.Body.Children.Add(_sheetLabel);
        card.Body.Children.Add(Skin.Wrap(change, auto, open));
        if (!SpreadsheetService.CanUpdate)
            card.Body.Children.Add(Info($"A tracker spreadsheet is updated with Microsoft Excel on Windows (it keeps the trackers' macros and pictures intact), " +
                                        $"so on {OsInfo.Name} Sync updates DexTracker only."));
        _resetTracker = new FancyButton("Start over (reset tracker)", Skin.GlyphWarn, Skin.StopRed);
        _resetTracker.Click += async (_, _) => await ResetTracker();
        card.Body.Children.Add(Skin.Wrap(_resetTracker));
        if (OpenHomeBanks.Supported(_game)) AddOpenHome(card);
        card.Body.Children.Add(Skin.Section("Sync log", 14));
        _trackLog = Skin.LogBox(140);
        card.Body.Children.Add(_trackLog);
        Dispatcher.UIThread.Post(UpdateTrackerSaveLabel);
        return card;
    }

    /// <summary>OpenHome: this game's bank there, filled after every scan of the game's Pokémon.</summary>
    private void AddOpenHome(Card card)
    {
        card.Body.Children.Add(Skin.Section("OpenHome", 14));
        var status = Info("Looking for OpenHome...");
        async Task Refresh() { var line = await Task.Run(() => OpenHomeBanks.StatusLine(_game)); status.Text = line; }
        var auto = Skin.Check("Fill this game's bank after every scan (all games)", AppSettings.Current.OpenHomeFill);
        auto.IsCheckedChanged += async (_, _) =>
        {
            AppSettings.Current.OpenHomeFill = auto.IsChecked == true;
            AppSettings.Current.Save();
            if (!AppSettings.Current.OpenHomeFill) await Task.Run(OpenHomeBanks.StopWaiting);
            await Refresh();
        };
        var fill = new FancyButton("Fill OpenHome now", Skin.GlyphSync, Skin.PanelHi);
        fill.Click += async (_, _) =>
        {
            fill.IsEnabled = false;
            try { await OpenHomeBanks.FillAsync(_game, Log, asked: true); await Refresh(); }
            finally { fill.IsEnabled = true; }
        };
        var rescan = new FancyButton("Rescan and sort...", Skin.GlyphSync, Skin.PanelHi);
        rescan.Click += async (_, _) =>
        {
            const string all = "All games", one = "This game";
            var answer = await Dialogs.Show(this,
                "Read the Inspected Pokémon folders again, add what OpenHome doesn't have yet, and put the banks in National Dex order?\n\n" +
                "  •  Pokémon files you put in a game's Inspected Pokémon folder yourself are added too.\n" +
                "  •  Every Pokémon in the game's bank gets its place by National Dex number, also the ones you put there. Boxes you gave a name in OpenHome stay as they are.\n" +
                "  •  One you released or moved out in OpenHome isn't put back.\n" +
                "  •  The banks are backed up first. OpenHome has to be closed; if it's open, this happens when you close it.",
                "Rescan and sort", all, one, "Cancel");
            if (answer is not (all or one)) return;
            fill.IsEnabled = rescan.IsEnabled = false;
            try { await OpenHomeBanks.RescanAsync(answer == all ? GameCatalog.All.ToList() : new[] { _game }, Log); await Refresh(); }
            finally { fill.IsEnabled = rescan.IsEnabled = true; }
        };
        card.Body.Children.Add(Info("Extract Pokémon, Read my Pokémon and the trade inspection put this game's Pokémon in its own OpenHome bank. " +
                                    "OpenHome has to be closed for that; if it's open, they're added when you close it. Scans don't change or move Pokémon you put there yourself. " +
                                    "Rescan and sort also adds files you put in the Inspected Pokémon folders, and puts the banks in National Dex order."));
        card.Body.Children.Add(status);
        card.Body.Children.Add(Skin.Wrap(fill, rescan, auto));
        // what's shown is from before the last scan or before OpenHome was closed: read again every time the tab is opened
        status.AttachedToVisualTree += async (_, _) => { auto.IsChecked = AppSettings.Current.OpenHomeFill; await Refresh(); };
    }

    private FancyButton _resetTracker = null!;

    /// <summary>Starts this game's Pokédex tracking over: monitoring off, the chosen save forgotten, and (Windows) every Y mark in its tracker spreadsheets back to N.</summary>
    private async Task ResetTracker()
    {
        if (_syncing) { Log("A sync is running - try again when it's done."); return; }
        var books = SpreadsheetService.CanUpdate ? SpreadsheetService.AllWorkbooks(_game) : new List<string>();
        var what = books.Count == 0 ? "(no tracker spreadsheet to reset for this game - only the tracking settings are reset)"
            : "set every 'In Box', 'OT' and 'Shiny' mark back to N in:\n" + string.Join("\n", books.Select(b => "      " + b));
        if (await Dialogs.Show(this,
                $"Start over on Pokémon {_game.Title}?\n\nThis will:\n" +
                "  • turn off automatic monitoring for this game\n" +
                "  • forget the save file chosen for the tracker (the newest save is picked automatically again)\n" +
                $"  • {what}\n\n" +
                "A backup copy of each spreadsheet is made first (Backups can restore it). 'N/A' cells and other columns aren't touched.",
                "Start over - reset Pokédex tracking", "Start over", Dialogs.Cancel) != "Start over") return;
        if (books.Count > 0 && !await EnsureDependency("Microsoft Excel")) return;
        _syncing = true;
        _resetTracker.IsEnabled = false;
        try
        {
            _autoMonitor.IsChecked = false; // stops the watcher / live timer
            _gs.SaveFilePath = "";
            AppSettings.Current.Save();
            foreach (var wb in books)
            {
                if (await Task.Run(() => BackupService.Backup(wb, spreadsheet: true)) is { } b)
                    Log("Backup made: " + Path.GetFileName(Path.GetDirectoryName(b)) + "/" + Path.GetFileName(b));
                Log($"Cleared {await SpreadsheetService.ResetAsync(wb, Log)} mark(s) in {Path.GetFileName(wb)}.");
            }
            _trackError = null;
            Log("Tracker reset - ready to start over.");
            Status($"Pokédex tracking reset for {_game.Title}");
        }
        catch (Exception ex)
        {
            Log("Reset failed: " + ex.Message);
            await Dialogs.Info(this, "Couldn't reset the tracker: " + ex.Message + "\n\nThe backup copy made before is in the Backups window.", "Start over");
        }
        finally
        {
            _syncing = false;
            _resetTracker.IsEnabled = true;
            UpdateTrackerSaveLabel();
            RefreshSheetLabel();
        }
    }

    private void Log(string s) => Dialogs.Ui(() => Skin.Append(_trackLog, $"[{DateTime.Now:HH:mm:ss}] {s}"));

    private void RefreshSheetLabel()
    {
        var wb = SpreadsheetService.FindWorkbook(_game);
        _sheetLabel.Text = SpreadsheetService.Describe(_game, wb);
        _sheetLabel.Foreground = Skin.B(wb != null ? Skin.Text : Skin.Muted);
        _openSheet.IsVisible = _autoSheet.IsVisible = wb != null || !string.IsNullOrWhiteSpace(_gs.SpreadsheetPath);
    }

    /// <summary>Opens DexTracker for this game: adds this game's save first (never another game's), then opens its own Pokédex.</summary>
    public async Task OpenDexTrackerForGame()
    {
        if (!_game.AutomationOnly)
        {
            var save = await Task.Run(ResolveTrackerSave);
            await Task.Run(() => DexTrackerService.AddGameSave(save, _game, Log));
        }
        await MainWindow.OpenDexTracker(this, DexTrackerService.DexFor(_game));
    }

    private FoundSave? ResolveTrackerSave()
    {
        if (!string.IsNullOrWhiteSpace(_gs.SaveFilePath) && File.Exists(_gs.SaveFilePath) && SaveUtil.TryGetSaveFile(_gs.SaveFilePath, out var chosen) && chosen != null)
            return new FoundSave(_gs.SaveFilePath, chosen);
        return _save ?? SaveService.FindSaves(_game, _gs).FirstOrDefault();
    }

    private void UpdateTrackerSaveLabel()
    {
        Task.Run(ResolveTrackerSave).ContinueWith(t => Dialogs.Ui(() =>
        {
            var s = t.IsFaulted ? null : t.Result;
            var picked = !string.IsNullOrWhiteSpace(_gs.SaveFilePath) && s?.Path == _gs.SaveFilePath;
            _trackSaveLabel.Foreground = Skin.B(s != null ? Skin.Good : Skin.Warn);
            _trackSaveLabel.Text = s == null
                ? "Save file: none found - choose one, use Find in Checkpoint, or put it in the game's save folder (Saves tab)."
                : $"Save file ({(picked ? "chosen by you" : "auto-detected")}): {Path.GetFileName(s.Path)} - {s.Save.OT}, {s.Save.Version}, {s.Save.PlayedHours}h {s.Save.PlayedMinutes:00}m\n    {Path.GetDirectoryName(s.Path)}";
        }));
    }

    private async Task ChooseTrackerSave()
    {
        if (await Dialogs.PickFile(this, $"Choose a Pokémon {_game.Title} save file", Directory.Exists(_gs.GameFolder) ? _gs.GameFolder : GameSaveFolders.For(_game),
                ("Save files", new[] { "*.sav", "*.dsv", "*.sa1", "*.srm", "*.bin", "main" })) is not { } file) return;
        if (!SaveUtil.TryGetSaveFile(file, out var sav) || sav == null) { await Dialogs.Info(this, "That file isn't a Pokémon save file PKHeX can read.", "Choose save file"); return; }
        if (!_game.Versions.Contains(sav.Version) && !await Dialogs.YesNo(this, $"This save is from Pokémon {sav.Version}, not {_game.Title}. Use it anyway?", "Choose save file")) return;
        _gs.SaveFilePath = file;
        if (string.IsNullOrWhiteSpace(_gs.GameFolder)) { _gs.GameFolder = Path.GetDirectoryName(file)!; _folderBox.Text = _gs.GameFolder; }
        AppSettings.Current.Save();
        UpdateTrackerSaveLabel();
    }

    private bool _monitorWaits;

    private void SetMonitoring(bool on)
    {
        _gs.AutoMonitor = on;
        AppSettings.Current.Save();
        _watcher?.Dispose();
        _watcher = null;
        _liveTimer?.Stop();
        _liveTimer = null;
        if (!on) { Log("Automatic monitoring off."); return; }
        if (_trackLive)
        {
            _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _liveTimer.Tick += async (_, _) => await SyncTracker(manual: false);
            _liveTimer.Start();
            Log(OpenSwitchGame.IsOpen(_game) ? "Monitoring the live game every 5 minutes."
                : $"Monitoring the live game every 5 minutes, once ShinyForge knows Pokémon {_game.Title} is open: press Sync now while you play.");
            return;
        }
        // the chosen game folder, else the game's own save folder
        var watch = Directory.Exists(_gs.GameFolder) ? _gs.GameFolder : GameSaveFolders.For(_game);
        if (!Directory.Exists(watch)) { Log("Set the game folder (Saves tab) first, then turn monitoring on."); _autoMonitor.IsChecked = false; return; }
        _watcher = new FileSystemWatcher(watch) { IncludeSubdirectories = true, EnableRaisingEvents = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
        _watcher.Changed += OnSaveChanged;
        _watcher.Created += OnSaveChanged;
        Log($"Watching {watch} - the tracker updates whenever a new save is exported there.");
    }

    private void OnSaveChanged(object? sender, FileSystemEventArgs e)
    {
        if (e.FullPath.Contains("Pokemon Home for") || e.Name?.EndsWith(".txt") == true) return;
        if ((DateTime.Now - _lastAutoSync).TotalSeconds < 20) return;
        _lastAutoSync = DateTime.Now;
        Dialogs.Ui(async () => { await Task.Delay(5000); await SyncTracker(manual: false); });
    }

    private async Task SyncTracker(bool manual)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            // DexTracker always; a tracker spreadsheet only if you already have one (they are no longer downloaded) and Excel can update it
            var wb = SpreadsheetService.CanUpdate ? SpreadsheetService.FindWorkbook(_game) : null;
            if (wb != null && !await EnsureDependency("Microsoft Excel")) wb = null;
            Collection owned;
            if (_trackLive)
            {
                // the timer never looks which game is open: that could crash the Switch while a game starts
                if (!manual && !OpenSwitchGame.IsOpen(_game))
                {
                    if (!_monitorWaits) Log($"Monitoring waits: ShinyForge doesn't know if Pokémon {_game.Title} is still open. Press Sync now while you play to go on.");
                    _monitorWaits = true;
                    return;
                }
                _monitorWaits = false;
                if (manual ? !await IpPrompt.EnsureSwitch(this) : !HealthMonitor.SwitchReachable(2500))
                {
                    Log($"Can't reach the Switch at {AppSettings.Current.SwitchIP}.");
                    _trackError = $"can't reach the Switch at {AppSettings.Current.SwitchIP}";
                    OpenSwitchGame.Saw(null);
                    return;
                }
                Log("Reading party and PC boxes from the Switch...");
                var s = AppSettings.Current;
                owned = await Task.Run(() => { using var live = new LiveFrlg(s.SwitchIP, s.SwitchPort); return live.ReadCollection(_game); });
            }
            else
            {
                var save = await Task.Run(ResolveTrackerSave);
                if (save == null)
                {
                    // no save: the Pokémon inspector's saved Pokémon still count
                    if (await Task.Run(() => InspectedTracker.Build(_game, Log)) is not { } inspected)
                    { Log("No save file found - use 'Choose save file...' or put it in the game's save folder (Saves tab)."); return; }
                    owned = inspected;
                }
                else
                {
                    Log($"Reading {save.Path}");
                    owned = Collection.FromSave(save.Save, save.Path);
                }
            }
            // what the Pokémon inspector looked at (Switch trades, 3DS Read my Pokémon) is part of the collection too
            if (owned.Mons.All(m => m.Where != "Inspected Pokémon"))
            {
                var added = await Task.Run(() => InspectedTracker.AddTo(owned, _game));
                if (added > 0) Log($"Added {added} Pokémon from the inspector's Inspected Pokémon folder" +
                                   (InspectedTracker.CurrentTrainer(_game) is { } t ? $" ({t})." : "."));
            }
            Log($"{owned.Total} Pokémon, {owned.BySpecies.Count} species ({owned.BySpecies.Values.Count(e => e.Shiny)} shiny) - {owned.Source}");
            await Task.Run(() =>
            {
                if (wb != null && BackupService.Backup(wb, spreadsheet: true) is { } b) Log("Backup made: " + Path.GetFileName(b));
                if (File.Exists(owned.Source)) BackupService.Backup(owned.Source, spreadsheet: false);
            });
            // DexTracker keeps its own backups (savefile.json.bak + one copy per day in DexTracker/Backups)
            var dt = await Task.Run(() => DexTrackerService.MarkCollection(owned, _game, Log));
            if (wb != null)
            {
                var result = await SpreadsheetService.UpdateAsync(wb, owned, Log);
                Log($"Spreadsheet: {result.MarkedInBox} new 'In Box', {result.MarkedOT} new 'OT', {result.MarkedShiny} new 'Shiny' across {result.Sheets} sheet(s).");
            }
            _trackError = null;
            Status($"DexTracker updated ({dt.Species + dt.Shiny + dt.Forms + dt.GameDex} new)" + (wb != null ? $" and {Path.GetFileName(wb)}" : ""));
        }
        catch (Exception ex)
        {
            Log("Error: " + ex.Message);
            _trackError = ex.Message;
            if (_trackLive && ex is (IOException or System.Net.Sockets.SocketException)) OpenSwitchGame.Saw(null);
            if (manual) await Dialogs.Info(this, ex.Message, "Collection Tracker");
        }
        finally { _syncing = false; }
    }
}

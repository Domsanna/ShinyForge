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

/// <summary>The game page: exporting the save and the game info card.</summary>
public sealed partial class GamePage
{
    private Card BuildSaveCard()
    {
        var card = new Card(Skin.GlyphSave, "Pokémon HOME folder + Game Info", Skin.Accent2, plain: true);
        card.Body.Children.Add(Info($"Drop this game's save into its save folder ({GameSaveFolders.FolderName(_game)}) or choose another folder below - both are searched. " +
                                    "Export copies every Pokémon into a Pokémon HOME folder and writes a Game Info report."));
        _folderBox = Skin.Input(_gs.GameFolder, 380);
        var browse = new FancyButton("Browse", Skin.GlyphFolder, Skin.PanelHi);
        browse.Click += async (_, _) =>
        {
            if (await Dialogs.PickFolder(this, "Folder with this game's files / exported save", _folderBox.Text) is not { } f) return;
            _folderBox.Text = f;
            _gs.GameFolder = f;
            AppSettings.Current.Save();
            ScanSaves();
        };
        card.Body.Children.Add(Skin.Field(null, _folderBox, browse));
        var scan = new FancyButton("Find save", Skin.GlyphSync, Skin.PanelHi);
        scan.Click += (_, _) => ScanSaves();
        var export = new FancyButton("Export Pokémon + Game Info", Skin.GlyphDownload, Skin.Accent);
        export.Click += async (_, _) => await ExportSave();
        card.Body.Children.Add(Skin.Wrap(export, scan));
        var info = new FancyButton("View Game Info", Skin.GlyphInfo, Skin.PanelHi);
        info.Click += async (_, _) =>
        {
            var p = Path.Combine(GameFolders.For(_game), GameFolders.HomeExports, "game info.txt");   // where Export writes it
            if (File.Exists(p)) OsInfo.Open(p);
            else await Dialogs.Info(this, "Export first - the Game Info document is created together with the Pokémon HOME folder.", "Game Info");
        };
        var saveFolder = new FancyButton("Open save folder", Skin.GlyphFolder, Skin.PanelHi);
        saveFolder.Click += (_, _) =>
        {
            GameSaveFolders.EnsureAll();
            OsInfo.OpenFolder(GameSaveFolders.For(_game));
        };
        var row = Skin.Wrap(info, saveFolder);
        if (OsInfo.IsWindows)
        {
            var pkhex = new FancyButton("Open in PKHeX", Skin.GlyphTools, Skin.PanelHi);
            pkhex.Click += async (_, _) => { if (await SysBotCurrent()) await OpenInPKHeX(); };
            row.Children.Insert(0, pkhex);
        }
        if (VivillonForms.Supports(_game))
        {
            var vivillon = new FancyButton("Vivillon patterns", Skin.GlyphSparkle, Skin.PanelHi);
            vivillon.Click += async (_, _) => await new VivillonWindow(_game, _save?.Path).ShowDialog(Dialogs.Owner(this)!);
            row.Children.Add(vivillon);
        }
        card.Body.Children.Add(row);
        var fromConsole = Skin.Section("Get the save from your console", 14);
        card.Body.Children.Add(fromConsole);
        var checkpoint = new FancyButton("Find in Checkpoint", Skin.GlyphSave, Skin.PanelHi);
        checkpoint.Click += async (_, _) => await FindInCheckpoint();
        // Checkpoint backs up 3DS / DS / Virtual Console / Switch saves - not GBA games (a 3DS can't run them in a way it sees)
        checkpoint.IsVisible = _game.Platform != Platform.GBA;
        var buttons = Skin.Wrap(checkpoint);
        if (_game.IsSwitch)
        {
            var trades = new FancyButton("Wireless trades (pokeldn)", Skin.GlyphWifi, Skin.PanelHi);
            trades.Click += async (_, _) => { if (await SysBotCurrent()) await new PokeldnWindow().ShowDialog(Dialogs.Owner(this)!); };
            buttons.Children.Add(trades);
        }
        if (FullDexService.Supports(_game))
        {
            // FullDex plays this DS / GBA game in widescreen; its save (black2.sav, heartgold-fr.sav...) becomes this game's save
            var fullDex = new FancyButton("FullDex", Skin.GlyphGame, Skin.PanelHi);
            fullDex.Click += async (_, _) => await new FullDexWindow(_game, UseFoundSave).ShowDialog(Dialogs.Owner(this)!);
            buttons.Children.Add(fullDex);
        }
        if (MgbaService.Supports(_game))
        {
            // mGBA keeps a Game Boy save beside its ROM ("Pokemon Crystal.sav"); the ROM's header says which game it is
            var mgba = new FancyButton("mGBA", Skin.GlyphGame, Skin.PanelHi);
            mgba.Click += async (_, _) => await new MgbaWindow(_game, UseFoundSave).ShowDialog(Dialogs.Owner(this)!);
            buttons.Children.Add(mgba);
        }
        card.Body.Children.Add(buttons);
        fromConsole.IsVisible = buttons.Children.Any(c => c.IsVisible);
        _saveStatus = Info("", Skin.Text);
        card.Body.Children.Add(_saveStatus);
        // the game's own save folder is always searched, so there's always something to look in
        Dispatcher.UIThread.Post(ScanSaves);
        return card;
    }

    /// <summary>A save found by FullDex / mGBA becomes this game's save: the tracker reads it and the game folder is its folder.</summary>
    private void UseFoundSave(FoundSave save)
    {
        _gs.SaveFilePath = save.Path;
        _folderBox.Text = _gs.GameFolder = Path.GetDirectoryName(save.Path)!;
        AppSettings.Current.Save();
        ScanSaves();
        if (_gs.AutoMonitor) SetMonitoring(true);   // watch that folder from now on
    }

    // ---------------------------------------------------------------- Checkpoint (SD card) saves
    private static readonly HashSet<string> CheckpointWarned = new();

    private bool _switchFtpStarted; // ShinyForge opened the FTP app on the Switch during this Checkpoint step

    private async Task FindInCheckpoint()
    {
        if (!await SysBotCurrent()) return;
        try { await FindInCheckpointSteps(); }
        finally
        {
            // whatever happened after it (picked, cancelled, failed): offer to close the FTP app and go back to the game
            if (_switchFtpStarted) { _switchFtpStarted = false; await OfferBackToGame(); }
        }
    }

    /// <summary>Finds this game's Checkpoint backups on the SD card, warns first, offers a fresh backup on a rescan, lets the user pick, copies to the computer.</summary>
    private async Task FindInCheckpointSteps()
    {
        var rescan = !string.IsNullOrEmpty(_gs.CheckpointBackup);
        if (!CheckpointWarned.Contains(_game.Id))
        {
            if (!await Dialogs.YesNo(this,
                    "Before ShinyForge uses your Checkpoint saves:\n\n" +
                    "  • Save your game in-game first.\n" +
                    "  • Back up the save YOURSELF with Checkpoint on your console. ShinyForge only reads those backups - it can't make them, and it never changes anything on your SD card.\n" +
                    "  • Keep your own copies of your saves somewhere safe.\n\n" +
                    $"ShinyForge copies the backup you pick to\n{CheckpointService.GameFolder(_game)}\nand uses that copy for the Pokémon HOME folder, Game Info and the Pokédex tracker.\n\n" +
                    "Are you ready to continue?", "ShinyForge - Checkpoint saves"))
                return;
            CheckpointWarned.Add(_game.Id);
        }
        var console = _game.IsSwitch ? "Switch" : "3DS";
        var source = await Dialogs.YesNoCancel(this,
            "Where are the Checkpoint backups?\n\n" +
            $"Yes = on the SD card INSIDE the {console} - read over WiFi (Checkpoint's FTP server, or the ftpd app)\n" +
            "No = an SD card put into this computer (or a copy of it)", "ShinyForge - Checkpoint saves");
        if (source == Dialogs.Cancel) return;
        var wifi = source == Dialogs.Yes;
        if (rescan)
        {
            var r = await Dialogs.YesNoCancel(this,
                "Would you like to back up a fresh save before ShinyForge rescans?\n\n" +
                "Yes = I'll make a new Checkpoint backup now (the steps are shown next)\nNo = rescan the backups that are already on the SD card", "ShinyForge - fresh backup?");
            if (r == Dialogs.Cancel) return;
            if (r == Dialogs.Yes && await Dialogs.Show(this,
                    $"1. Save your game in Pokémon {_game.Title}, then close the game.\n2. Open Checkpoint on the console and select the game.\n" +
                    "3. Choose Backup and confirm (the suggested date-and-time name is fine).\n" +
                    (wifi ? "4. Leave Checkpoint open with its FTP server on (Checkpoint's settings).\n\nClick OK when the fresh backup is made."
                          : "4. Put the console's SD card into this computer (or reconnect it).\n\nClick OK when the fresh backup is on the SD card and the card is connected."), "ShinyForge - make a fresh backup", Dialogs.Ok, Dialogs.Cancel) != Dialogs.Ok)
                return;
        }
        _saveStatus.Foreground = Skin.B(Skin.Muted);
        List<string> roots;
        var where = _game.IsSwitch ? "switch/Checkpoint/saves" : "3ds/Checkpoint/saves";
        if (wifi)
        {
            var root = await MirrorFromConsole();
            if (root == null) return;
            roots = new List<string> { root };
        }
        else
        {
            _saveStatus.Text = "Looking for Checkpoint on the SD card...";
            roots = await Task.Run(() => CheckpointService.FindRoots(_game.IsSwitch));
        }
        if (!wifi && roots.Count == 0)
        {
            if (!await Dialogs.YesNo(this, $"No Checkpoint folder ({where}) was found on any drive.\n\nPut the console's SD card into this computer - or, if you copied it, choose that folder.\n\nChoose a folder now?", "ShinyForge - Checkpoint"))
            { _saveStatus.Text = "No Checkpoint folder found."; return; }
            if (await Dialogs.PickFolder(this, "The SD card (or the Checkpoint / saves folder copied from it)", AppSettings.Current.CheckpointFolder) is not { } f) { _saveStatus.Text = ""; return; }
            AppSettings.Current.CheckpointFolder = f;
            AppSettings.Current.Save();
            roots = await Task.Run(() => CheckpointService.FindRoots(_game.IsSwitch));
            if (roots.Count == 0) { _saveStatus.Foreground = Skin.B(Skin.Warn); _saveStatus.Text = $"That folder doesn't contain {where}."; return; }
        }
        _saveStatus.Text = "Reading the Checkpoint backups of this game...";
        var backups = await Task.Run(() => CheckpointService.FindBackups(_game, roots));
        if (backups.Count == 0)
        {
            var ids = CheckpointService.TitleIds.TryGetValue(_game.Id, out var x) ? $" (title ID {string.Join(" / ", x)})" : "";
            _saveStatus.Foreground = Skin.B(Skin.Warn);
            _saveStatus.Text = $"No Checkpoint backup of Pokémon {_game.Title} was found.";
            await Dialogs.Info(this, $"No Checkpoint backup of Pokémon {_game.Title}{ids} with a readable save was found in:\n\n  {string.Join("\n  ", roots)}\n\nBack the game up with Checkpoint on the console first, then try again.", "ShinyForge - Checkpoint");
            return;
        }
        var chosen = backups[0];
        if (backups.Count > 1)
        {
            var picker = new CheckpointPicker(_game.Title, backups);
            await picker.ShowDialog(Dialogs.Owner(this)!);
            if (picker.Chosen == null) { _saveStatus.Text = ""; return; }
            chosen = picker.Chosen;
        }
        _saveStatus.Text = "Copying the backup to this computer...";
        FoundSave copied;
        try { copied = await Task.Run(() => CheckpointService.CopyToPc(chosen, _game)); }
        catch (Exception ex) { _saveStatus.Foreground = Skin.B(Skin.Bad); _saveStatus.Text = "Couldn't copy the backup: " + ex.Message; return; }
        _gs.CheckpointBackup = chosen.Folder;
        _gs.GameFolder = CheckpointService.GameFolder(_game);
        _gs.SaveFilePath = copied.Path;
        AppSettings.Current.Save();
        _folderBox.Text = _gs.GameFolder;
        _save = copied;
        _saveStatus.Foreground = Skin.B(Skin.Good);
        _saveStatus.Text = $"✔ Checkpoint backup \"{chosen.BackupName}\" ({chosen.Time:yyyy-MM-dd HH:mm}) copied to this computer.\n" +
                           $"    Trainer {copied.Save.OT}  •  TID {copied.Save.DisplayTID}  •  {copied.Save.Version}  •  {copied.Save.PlayedHours}h {copied.Save.PlayedMinutes:00}m";
        UpdateTrackerSaveLabel();
    }

    /// <summary>Reads this game's Checkpoint backups from the SD card inside the console over WiFi (FTP) into the local mirror.
    /// Returns the mirrored saves folder, or null if cancelled / it failed (the status line says why).</summary>
    private async Task<string?> MirrorFromConsole()
    {
        var console = _game.IsSwitch ? "Switch" : "3DS";
        var ip = _game.IsSwitch ? await IpPrompt.GetOrAskSwitch(this) : await IpPrompt.GetOrAsk(this);
        if (ip == null) { _saveStatus.Text = ""; return null; }
        int? port;
        var startedApp = false;
        if (!_game.IsSwitch)
        {
            // The 3DS can't be controlled from here: the user closes the game and opens the FTP app.
            var host3 = ip;
            if (await Task.Run(() => ConsoleSdService.FindPort(host3)) == null &&
                await Dialogs.Show(this,
                    "Before ShinyForge continues, on the 3DS:\n\n" +
                    "  1. Save your game, then close it (HOME → Close).\n" +
                    "  2. Open Checkpoint (with its FTP server turned on in Checkpoint's settings) or the ftpd app.\n" +
                    "  3. Leave it open while ShinyForge reads the saves.\n\n" +
                    "Click OK when the FTP app is running.", "ShinyForge - open the FTP app on the 3DS", Dialogs.Ok, Dialogs.Cancel) != Dialogs.Ok)
            { _saveStatus.Text = ""; return null; }
        }
        while (true)
        {
            _saveStatus.Text = $"Connecting to the {console} at {ip} (FTP)...";
            var host = ip;
            port = await Task.Run(() => ConsoleSdService.FindPort(host));
            if (port != null) break;
            if (_game.IsSwitch && !startedApp)
            {
                startedApp = true;
                var (started, cancelled) = await StartSwitchFtpApp(ip);
                if (cancelled) { _saveStatus.Text = ""; return null; }
                if (started != null) { port = started; _switchFtpStarted = true; break; }
            }
            var r = await Dialogs.YesNoCancel(this, ConsoleSdService.HowToTurnOn(_game.IsSwitch, ip) +
                                                    "\n\nYes = try again    No = enter a different IP address", "ShinyForge - read the console's SD card");
            if (r == Dialogs.Cancel) { _saveStatus.Text = ""; return null; }
            if (r == Dialogs.No)
            {
                ip = _game.IsSwitch ? await IpPrompt.AskSwitch(this) : await IpPrompt.Ask(this);
                if (ip == null) { _saveStatus.Text = ""; return null; }
            }
        }
        try
        {
            var (h, p) = (ip, port.Value);
            var result = await Task.Run(() => ConsoleSdService.Mirror(_game, h, p, msg => Dialogs.Ui(() => _saveStatus.Text = msg)));
            _saveStatus.Text = $"Read {result.TitleFolders} Checkpoint folder(s) of this game from the {console} ({result.Downloaded} file(s) downloaded).";
            return result.Root;
        }
        catch (Exception ex)
        {
            _saveStatus.Foreground = Skin.B(Skin.Bad);
            _saveStatus.Text = $"Couldn't read the {console}'s SD card: {ex.Message}";
            AppPaths.Log("Console SD read failed: " + ex);
            return null;
        }
    }

    /// <summary>Switch only: makes sure no game is open (the user closes it; ShinyForge waits for their OK and checks), then opens
    /// the Homebrew Menu by starting a game while holding R, finds ftpd / Checkpoint there and starts it (sys-botbase).
    /// Returns the FTP port, or null when it couldn't (Cancelled = the user stopped).</summary>
    private async Task<(int? Port, bool Cancelled)> StartSwitchFtpApp(string ip)
    {
        var botPort = AppSettings.Current.SwitchPort;
        if (!HealthMonitor.SwitchReachable(2500)) return (null, false); // no sys-botbase: the user starts the FTP app
        if (HuntService.IsPythonHuntRunning())
        {
            await Dialogs.Info(this, "The FireRed/LeafGreen hunter is running on the Switch. Stop the hunt first - ShinyForge won't press " +
                                     "buttons on the Switch while it's hunting.", "ShinyForge - open the FTP app");
            return (null, true);
        }
        while (true)
        {
            _saveStatus.Text = "Checking whether a game is open on the Switch...";
            string? running;
            try { running = await Task.Run(() => ConsoleFtpLauncher.RunningGame(ip, botPort)); }
            catch (Exception ex)
            {
                // never press buttons without knowing that no game is open
                AppPaths.Log("Switch game check failed: " + ex.Message);
                return (null, false);
            }
            if (running == null) break;
            var how = await AskAboutOtherGame(running, "open the FTP app", "ShinyForge - close the game first");
            if (how == null) return (null, true);
            if (how == SwitchGameLauncher.OtherGame.Refuse) continue; // the user closed it - check again
            try { await Task.Run(() => SwitchGameLauncher.CloseGame(ip, botPort, how.Value, msg => Dialogs.Ui(() => _saveStatus.Text = msg))); }
            catch (Exception ex)
            {
                AppPaths.Log("Closing the Switch game failed: " + ex.Message);
                await Dialogs.Info(this, ex.Message, "ShinyForge - close the game first");
                return (null, true);
            }
        }
        if (await Dialogs.Show(this,
                "The game is closed. ShinyForge will now, through sys-botbase:\n\n" +
                "  • start a game while holding R - the Homebrew Menu opens instead of the game,\n" +
                "  • find ftpd (or Checkpoint) in the Homebrew Menu and start it.\n\n" +
                "Don't touch the Switch's controller until it's done (about a minute).",
                "ShinyForge - open the FTP app", Dialogs.Ok, Dialogs.Cancel) != Dialogs.Ok)
            return (null, true);
        try
        {
            var port = await Task.Run(() => ConsoleFtpLauncher.StartFtpApp(ip, botPort, msg => Dialogs.Ui(() => _saveStatus.Text = msg)));
            return (port, false);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Starting the Switch FTP app failed: " + ex);
            await Dialogs.Info(this, "ShinyForge couldn't start the FTP app on the Switch:\n\n" + ex.Message +
                                     "\n\nYou can start it yourself instead (the steps are shown next).", "ShinyForge - open the FTP app");
            return (null, false);
        }
    }

    /// <summary>After the WiFi save read: close the FTP app, open the game and (FireRed / LeafGreen) load the save and start the hunt.</summary>
    private async Task OfferBackToGame()
    {
        var hunt = _game.Bot == BotKind.FrlgSwitch && !HuntService.IsPythonHuntRunning();
        if (!await Dialogs.YesNo(this,
                "ShinyForge is done with the Switch's SD card.\n\n" +
                $"Yes = close the FTP app and open Pokémon {_game.Title}" + (hunt ? ", load your save and start the shiny hunt" : "") + "\n" +
                "No = leave the FTP app open (close it yourself: HOME, X, Close)", "ShinyForge - back to the game"))
            return;
        if (await OpenGameOnSwitch(t => _saveStatus.Text = t) && hunt && await EnsureDependency("Python 3"))
            await StartHuntNow("python");
    }

    /// <summary>Before a FireRed / LeafGreen hunt: is the game open on the Switch with the save loaded? If not (nothing open, the
    /// FTP app / Homebrew Menu still open), offer to open it. False = don't start the hunt.</summary>
    private async Task<bool> EnsureGameOpen()
    {
        var s = AppSettings.Current;
        var ids = SwitchGameLauncher.TitleIds(_game);
        if (ids.Length == 0) return true;
        Status("Checking the Switch...");
        string? running;
        bool ftp;
        try
        {
            running = await Task.Run(() => ConsoleFtpLauncher.RunningGame(s.SwitchIP, s.SwitchPort));
            ftp = running != null && await Task.Run(() => ConsoleSdService.FindPort(s.SwitchIP)) != null;
        }
        catch { return true; } // can't tell - the hunter reports problems itself
        if (running != null && ids.Contains(running) && !ftp) return true;
        if (running != null && !ftp)
        {
            var how = await AskAboutOtherGame(running, $"start Pokémon {_game.Title} and the hunt", "Shiny Hunt");
            return how != null && await OpenGameOnSwitch(Status, how.Value);
        }
        var r = await Dialogs.YesNoCancel(this,
            (ftp ? "The FTP app is still open on the Switch." : $"Pokémon {_game.Title} isn't open on the Switch.") + "\n\n" +
            $"Yes = open Pokémon {_game.Title}" + (_game.Bot == BotKind.FrlgSwitch ? " and load your save" : "") +
            " first (ShinyForge finds it on the HOME menu or in All Software by its icon)" +
            (_game.Bot == BotKind.FrlgSwitch ? "" : " - then get into the game where the bot should start") + "\n" +
            "No = start the hunt anyway", "Shiny Hunt");
        return r == Dialogs.No || (r == Dialogs.Yes && await OpenGameOnSwitch(Status));
    }

    /// <summary>
    /// Another game (<paramref name="id"/>) is open and ShinyForge wants to <paramref name="then"/>: by name; save + close for games
    /// ShinyForge can save, the user saves then ShinyForge closes for other Pokémon games, the user closes any other game itself
    /// (→ Refuse once closed). Null = cancelled / still open.
    /// </summary>
    private async Task<SwitchGameLauncher.OtherGame?> AskAboutOtherGame(string id, string then, string caption)
    {
        var s = AppSettings.Current;
        var name = SwitchGameLauncher.GameName(id);
        var head = $"{name} is open on the Switch.\n\n";
        if (SwitchGameLauncher.GameOf(id) == null)
        {
            if (await Dialogs.Show(this, head + $"Save your progress in it and close it yourself (HOME, X, Close), then press OK - ShinyForge then goes on to {then}.",
                    caption, Dialogs.Ok, Dialogs.Cancel) != Dialogs.Ok) return null;
            string? still;
            try { still = (await Task.Run(() => SwitchGameLauncher.Running(s.SwitchIP, s.SwitchPort))).TitleId; }
            catch { still = null; }
            if (still != id) return SwitchGameLauncher.OtherGame.Refuse;
            await Dialogs.Info(this, $"{name} is still open on the Switch - close it, then try again.", caption);
            return null;
        }
        if (SwitchGameLauncher.CanSave(id))
        {
            var r = await Dialogs.YesNoCancel(this, head + $"Should ShinyForge save {name} before closing it?\n\n" +
                $"Yes = save it, close it, then {then}\nNo = close it WITHOUT saving (unsaved progress is lost)", caption);
            return r == Dialogs.Yes ? SwitchGameLauncher.OtherGame.SaveAndClose : r == Dialogs.No ? SwitchGameLauncher.OtherGame.Close : null;
        }
        return await Dialogs.Show(this, head + $"ShinyForge can't save {name} itself. Save your progress in it now, then press OK - ShinyForge closes it and goes on to {then}.",
                caption, Dialogs.Ok, Dialogs.Cancel) == Dialogs.Ok ? SwitchGameLauncher.OtherGame.Close : null;
    }

    /// <summary>Opens this game on the Switch (closing the FTP app first) and, for FireRed / LeafGreen, loads the save.</summary>
    private async Task<bool> OpenGameOnSwitch(Action<string> status, SwitchGameLauncher.OtherGame otherGame = SwitchGameLauncher.OtherGame.Refuse)
    {
        var s = AppSettings.Current;
        if (HuntService.IsPythonHuntRunning())
        {
            await Dialogs.Info(this, "The hunter is running - stop it first.", "ShinyForge - open the game");
            return false;
        }
        try
        {
            await Task.Run(() => SwitchGameLauncher.OpenGame(s.SwitchIP, s.SwitchPort, _game, m => Dialogs.Ui(() => status(m)), default, otherGame));
            status($"Pokémon {_game.Title} is open on the Switch" + (_game.Bot == BotKind.FrlgSwitch ? " with your save loaded." : "."));
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Opening the game on the Switch failed: " + ex);
            status(ex.Message);
            await Dialogs.Info(this, ex.Message, "ShinyForge - open the game");
            return false;
        }
    }

    /// <summary>Shiny failsafe: a find is still held (the hunt was never told to go on) - starting resets the game, so ask first.</summary>
    private async Task<bool> ConfirmHeldFind() =>
        HuntService.HeldFind is not { } held ||
        await Dialogs.Show(this, HuntService.HeldFindQuestion(held), "Shiny Hunt - a find is held", "Start hunting", Dialogs.Cancel) == "Start hunting";

    /// <summary>Starts the chosen hunt bot (and, for the Python hunter, the rolling shiny-clip buffer).</summary>
    private async Task StartHuntNow(string key, bool heldFindConfirmed = false)
    {
        if (!heldFindConfirmed && !await ConfirmHeldFind()) return;
        try
        {
            HuntService.ReleaseShinyHold(); // the user chose to hunt again
            _gs.HuntBot = key;
            AppSettings.Current.Save();
            HuntService.ResetAutoFixes();
            HuntService.Start(_game, key);
            Status(key == "python"
                ? OsInfo.IsWindows ? "Python hunter started in its own window." : "Python hunter started - its output goes to hunt_console.log in the bot folder."
                : "SysBot.exe opened with the routine pre-selected - press Start All there.");
            if (key == "python") StartClipBuffer();
        }
        catch (Exception ex) { await Dialogs.Info(this, ex.Message, "Shiny Hunt"); }
        RefreshHuntStatus();
    }

    private void ScanSaves()
    {
        _gs.GameFolder = _folderBox.Text ?? "";
        AppSettings.Current.Save();
        _saveStatus.Foreground = Skin.B(Skin.Muted);
        _saveStatus.Text = "Searching for save files...";
        Task.Run(() => SaveService.FindSaves(_game, _gs)).ContinueWith(t => Dialogs.Ui(() =>
        {
            var saves = t.IsFaulted ? new List<FoundSave>() : t.Result;
            _save = saves.FirstOrDefault();
            _saveStatus.Foreground = Skin.B(_save != null ? Skin.Good : Skin.Warn);
            _saveStatus.Text = _save == null
                ? $"No save file for this game was found in its save folder ({GameSaveFolders.FolderName(_game)})" + (string.IsNullOrWhiteSpace(_gs.GameFolder) ? "" : " or the folder above") + " (searched 3 folder levels deep)."
                : $"✔ Save found: {Path.GetFileName(_save.Path)}\n    Trainer {_save.Save.OT}  •  TID {_save.Save.DisplayTID}  •  {_save.Save.Version}  •  " +
                  $"{_save.Save.PlayedHours}h {_save.Save.PlayedMinutes:00}m" + (saves.Count > 1 ? $"  ({saves.Count} saves found, newest used)" : "");
            UpdateTrackerSaveLabel();
        }));
    }

    private async Task ExportSave()
    {
        if (_save == null) { ScanSaves(); await Dialogs.Info(this, "No save file loaded yet - choose the game folder first.", "Export"); return; }
        try
        {
            BackupService.Backup(_save.Path, spreadsheet: false);
            var (folder, count) = SaveService.ExportPokemon(_save.Save, _game);
            SaveService.WriteGameInfo(_save.Save, _game, _save.Path, folder);
            _saveStatus.Foreground = Skin.B(Skin.Good);
            _saveStatus.Text = $"✔ Exported {count} Pokémon to '{Path.GetFileName(folder)}' and wrote 'game info.txt'.";
            Status($"Exported {count} Pokémon from {_game.Title}.");
            OsInfo.OpenFolder(folder);
        }
        catch (Exception ex) { await Dialogs.Info(this, ex.Message, "Export"); }
    }

    private async Task OpenInPKHeX()
    {
        if (!await EnsureDependency("PKHeX")) return;
        if (DependencyService.PathOf("PKHeX") is not { } exe) return;
        // PKHeX's File > Open and its save folder list look in this game's save folder too
        GameSaveFolders.EnsureAll();
        GameSaveFolders.AddToPkhex(exe, GameSaveFolders.For(_game));
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, _save != null ? $"\"{_save.Path}\"" : "") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
    }
}

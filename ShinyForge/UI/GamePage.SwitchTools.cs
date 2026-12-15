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

/// <summary>The game page: the Switch tools card (sys-botbase menu, controller, game launcher).</summary>
public sealed partial class GamePage
{
    /// <summary>The connection line + sys-botbase (version, install sys-botbase-cpp) + Pokémon Automation. USB is Windows-only.</summary>
    private void AddSwitchTools(Card card)
    {
        var s = AppSettings.Current;
        card.Body.Children.Add(Info(s.SwitchUsb ? "Talks to the Switch over a USB cable (sys-botbase) - change it under sys-botbase."
                                                   : string.IsNullOrWhiteSpace(s.SwitchIP) ? "Talks to the Switch over WiFi (sys-botbase) - its IP is asked the first time a tool needs it."
                                                   : $"Talks to the Switch over WiFi at {s.SwitchIP}:{s.SwitchPort} (sys-botbase) - the IP is in Settings."));
        void Tool(string glyph, string name, string detail, Func<Task> open)
        {
            var b = new FancyButton("Open", "", Skin.PanelHi);
            b.Click += async (_, _) => await open();
            card.Body.Children.Add(Skin.ListRow(glyph, Skin.Accent, name, detail, b));
        }
        Tool(Skin.GlyphSettings, "sys-botbase", "See which sys-botbase the Switch runs, install sys-botbase-cpp, or switch between WiFi and USB.", SysBotBaseMenu);
        Tool(Skin.GlyphPlay, "Pokémon Automation", "Run Pokémon Automation's programs for this game.", async () => { if (await SysBotCurrent()) await PokemonAutomationMenu(); });
        // Sword / Shield, BDSP: their local wireless drops the WiFi - the fix (ldn_mitm) gets a row of its own
        if (LdnMitmInstaller.Needed(_game))
            Tool(Skin.GlyphWifi, "WiFi fix (ldn_mitm)", "Keeps the Switch on WiFi while the game uses local wireless - the bots need it over WiFi.", WifiFixMenu);
        // trade bot: events, giveaways and touch trades (local wireless through the ESP32 board, or online) for the games it can trade in
        if (Services.EventTrade.TradeGames.FromGameId(_game.Id) is { } v && Services.EventTrade.TradeGames.For(v).CanTrade)
        {
            Tool(Skin.GlyphSparkle, "Trade bot", "Give out event Pokémon and giveaways with automatic trades.", () => { EventTradeWindow.ShowFor(this, _game.Id); return Task.CompletedTask; });
            // trade a Pokémon to ShinyForge to see everything about it (legal or not, form, size...) and get it back unchanged
            Tool(Skin.GlyphInfo, "Pokémon inspector", "Trade a Pokémon in to see everything about it, then get it back unchanged.", () => { PokemonInspectorWindow.ShowFor(this, _game.Id); return Task.CompletedTask; });
        }
    }

    /// <summary>
    /// The page of an app like Pokémon HOME: Pokémon Automation's programs, ShinyForge's own HOME Box Sorter (it reads the screen
    /// with Windows' text recognition) and the console's screen, live from the capture card.
    /// </summary>
    private Control BuildAutomationCards()
    {
        var card = new Card(Skin.GlyphPlay, "Pokémon Automation");
        card.Body.Children.Add(Info($"Programs for Pokémon HOME: {PokemonAutomation.ProgramsSummary(_game)}. Open Pokémon HOME on the Switch first."));
        var pa = new FancyButton("Pokémon Automation", Skin.GlyphPlay, Skin.Accent);
        pa.Click += async (_, _) => { if (await SysBotCurrent()) await PokemonAutomationMenu(); };
        card.Body.Children.Add(Skin.Wrap(pa));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,720"), Margin = new Thickness(10, 6, 10, 20) };
        grid.Children.Add(card);
        if (!TextRecognition.Available) return grid;

        // ShinyForge's sorter: Pokémon Automation's options plus marking exclusions (same board + capture card)
        var sorter = new Card(Skin.GlyphSync, "HOME Box Sorter (ShinyForge)", Skin.Accent2);
        sorter.Body.Children.Add(Info("Sort boxes or build a living dex on an unmodded Switch / Switch 2 through your ESP32-S3 (Pokémon Automation's " +
                                      "firmware) and the capture card. Skips Pokémon by their markings, checks every move. Close Pokémon Automation first."));
        var open = new FancyButton("Open HOME Box Sorter", Skin.GlyphSync, Skin.Accent2);
        open.Click += async (_, _) =>
        {
            if (await Dialogs.Show(this, Services.HomeSorter.HomeSorterOptions.LongRunWarning, "Organize Pokémon HOME - this can take a long time", Dialogs.Ok, Dialogs.Cancel) != Dialogs.Ok) return;
            await new HomeSorterWindow().ShowDialog(Dialogs.Owner(this)!);
        };
        sorter.Body.Children.Add(Skin.Wrap(open));
        // keep the Switch / Switch 2 from dimming and sleeping (right-stick nudge through the same board)
        var awake = Skin.Check("Keep the console awake", AppSettings.Current.HomeSorter.KeepAwake);
        var awakeStatus = Skin.Small(Services.HomeSorter.ConsoleKeepAwake.Status);
        awake.IsCheckedChanged += (_, _) =>
        {
            AppSettings.Current.HomeSorter.KeepAwake = awake.IsChecked == true;
            AppSettings.Current.Save();
            Services.HomeSorter.ConsoleKeepAwake.Apply();
        };
        void ShowAwake() => Dialogs.Ui(() => awakeStatus.Text = Services.HomeSorter.ConsoleKeepAwake.Status);
        Services.HomeSorter.ConsoleKeepAwake.StatusChanged += ShowAwake;
        awakeStatus.DetachedFromVisualTree += (_, _) => Services.HomeSorter.ConsoleKeepAwake.StatusChanged -= ShowAwake;
        sorter.Body.Children.Add(Skin.Column(4, awake, awakeStatus));
        Grid.SetColumn(sorter, 1);
        grid.Children.Add(sorter);
        // the console's screen, live from the HOME capture card (shared with the sorter, so watching never blocks it)
        var screen = new Card(Skin.GlyphGame, "Console screen (live)");
        screen.Body.Children.Add(new ConsoleScreenView(CaptureCard.HomeDevice) { Height = 640 });
        Grid.SetRow(screen, 1);
        Grid.SetColumnSpan(screen, 2);
        grid.Children.Add(screen);
        return grid;
    }

    /// <summary>Shows which sys-botbase the Switch runs and offers to install / update Pokémon Automation's sys-botbase-cpp.</summary>
    /// <summary>
    /// Shows which sys-botbase the Switch runs, whether screenshots work, and offers: install / update Pokémon Automation's
    /// sys-botbase-cpp, switch it between WiFi and USB (Windows), or put the previous sys-botbase back.
    /// </summary>
    private async Task SysBotBaseMenu()
    {
        if (!await SysBotCurrent()) return;
        var s = AppSettings.Current;
        Status("Asking the Switch which sys-botbase it runs...");
        var version = await Task.Run(() => SysBotBaseInstaller.InstalledVersion(s.SwitchIP, s.SwitchPort));
        var cpp = SysBotBaseInstaller.IsCpp(version);
        var frozen = version == SysBotBaseInstaller.Frozen;
        // ShinyForge needs screenshots (asked for the memory-light way, so sys-botbase-cpp is tested too)
        var shots = await Task.Run(() => SysBotBaseInstaller.ScreenshotWorks(s.SwitchIP, s.SwitchPort, version));
        Status("");
        var backup = SysBotBaseInstaller.LatestBackup();
        var restoreHow = backup != null
            ? "Restore the previous sys-botbase: start the FTP app on the Switch yourself first (on the HOME menu hold R and press A on any game " +
              "until the Homebrew Menu appears, then choose ftpd), click Restore, then restart the Switch."
            : "There's no backup of the previous sys-botbase on this computer - put it back on the SD card yourself.";
        var heading = version == null ? "The Switch doesn't answer" : frozen ? "sys-botbase is frozen"
                    : cpp ? $"sys-botbase-cpp {version} (Pokémon Automation)" : $"sys-botbase {version} (original)";
        var text = heading + "\n\n" +
                   (version == null ? (s.SwitchUsb ? IpPrompt.UsbMissing : $"Nothing answers at {s.SwitchIP}:{s.SwitchPort}. Is the Switch on, on WiFi, and running Atmosphère?") + "\n\n" : "") +
                   (frozen ? "⚠ " + SysBotBaseInstaller.FrozenHelp + "\n\n"
                    : cpp && !s.SwitchUsb && !shots ? "⚠ " + SysBotBaseInstaller.CppNeedsCaptureCard + " " + restoreHow + "\n\n"
                    : cpp && !s.SwitchUsb ? $"✓ Screenshots come from the capture card ({CaptureCard.Switch1Device()}): sys-botbase-cpp has too little memory for them while a game runs.\n\n"
                    : version != null && !shots ? "⚠ It can't take screenshots on this Switch, and ShinyForge needs them to open games, find the FTP app and save. " + restoreHow + "\n\n" : "") +
                   $"Connection: {(s.SwitchUsb ? "USB cable" : "WiFi")}.\n\n" +
                   "sys-botbase-cpp (github.com/PokemonAutomation/sys-botbase-cpp, GPL-3.0) is a rewrite of sys-botbase with the same commands: " +
                   "lighter on memory, a fix for random crashes, exact button timing, a log file on the SD card and a USB mode. " +
                   "Installing copies it onto the SD card over WiFi with the FTP app (the old files are backed up first); then restart the Switch." +
                   (OsInfo.IsWindows ? "\n\nUSB: the Switch must be out of the dock (so no capture card picture: no recording, no shiny clips), and the Python hunter / " +
                                       "SysBot.exe only work over WiFi. Windows needs the WinUSB driver for the Switch once (Zadig)." : "");
        text += "\n\nldn_mitm (Sword / Shield, BDSP over WiFi): " + (s.LdnMitmFor switch
        {
            "" => "not installed by ShinyForge.",
            "yours" => "you said it's installed.",
            var ams => $"installed by ShinyForge for Atmosphère {ams}.",
        }) + " " + LdnMitmInstaller.WhyNeeded.Replace(" Install it with the WiFi fix button.", "");
        var install = cpp ? "Reinstall / update sys-botbase-cpp" : "Install sys-botbase-cpp";
        const string toUsb = "Use USB", toWifi = "Use WiFi", restore = "Restore previous sys-botbase", close = "Close", ldn = "Install ldn_mitm";
        var buttons = new List<string>();
        if (version != null && !frozen) buttons.Add(install);
        if (version != null && !frozen && !s.SwitchUsb) buttons.Add(ldn);
        if (OsInfo.IsWindows && s.SwitchUsb) buttons.Add(toWifi);
        else if (OsInfo.IsWindows && cpp) buttons.Add(toUsb);
        if (backup != null && (cpp || frozen || version == null)) buttons.Add(restore);
        // Restore first when screenshots don't work (Enter must never install); otherwise Close comes first
        if (buttons.Contains(restore) && version != null && !frozen && !shots) { buttons.Remove(restore); buttons.Insert(0, restore); buttons.Add(close); }
        else buttons.Insert(0, close);
        var choice = await Dialogs.Show(this, text, "ShinyForge - sys-botbase", buttons.ToArray());
        if (choice == restore)
        {
            try
            {
                await Task.Run(() => SysBotBaseInstaller.Restore(s.SwitchIP, backup!, m => Dialogs.Ui(() => Status(m))));
                Status("The previous sys-botbase is back on the SD card - restart the Switch.");
                await Dialogs.Info(this, "The previous sys-botbase is back on the SD card. Restart the Switch to start it.", "sys-botbase");
            }
            catch (Exception ex) { Status(ex.Message); await Dialogs.Info(this, ex.Message, "sys-botbase"); }
            return;
        }
        if (choice == ldn) { await InstallLdnMitm(); return; }
        if (choice != install && choice != toUsb && choice != toWifi) return;
        if (HuntService.IsPythonHuntRunning()) { await Dialogs.Info(this, "The hunter is running - stop it first.", "sys-botbase"); return; }
        if (choice == install && await Dialogs.Show(this, "No game may be open on the Switch (ShinyForge starts the FTP app from the HOME menu). " +
                "Save and close your game, then press OK.", "sys-botbase", Dialogs.Cancel, Dialogs.Ok) != Dialogs.Ok) return;
        try
        {
            if (choice == install)
            {
                var saved = await SysBotBaseInstaller.Install(s.SwitchIP, s.SwitchPort, s.SwitchUsb ? "usb" : "wifi", m => Dialogs.Ui(() => Status(m)));
                Status("sys-botbase-cpp is on the SD card - restart the Switch.");
                await Dialogs.Info(this, "sys-botbase-cpp is on the SD card. Restart the Switch (hold POWER → Power Options → Restart) to start it.\n\n" +
                                         $"The old sys-botbase files are backed up in:\n{saved}\n\nAfter the restart, open sys-botbase again: ShinyForge checks that " +
                                         "screenshots work (it needs them) and offers to put the old one back if they don't.", "sys-botbase");
            }
            else
            {
                var usb = choice == toUsb;
                await Task.Run(() => SysBotBaseInstaller.SetMode(s.SwitchIP, s.SwitchPort, usb ? "usb" : "wifi", m => Dialogs.Ui(() => Status(m))));
                Status($"sys-botbase set to {(usb ? "USB" : "WiFi")} - restart the Switch.");
                await Dialogs.Info(this, usb
                    ? "sys-botbase will use USB after a restart.\n\n1. Restart the Switch.\n2. Take it out of the dock and plug it into this computer with a USB-C cable.\n" +
                      "3. First time only: run Zadig (zadig.akeo.ie), pick \"Nintendo Switch\" (057E 3000) and install WinUSB.\n\nTo go back: sys-botbase → Use WiFi."
                    : "sys-botbase will use WiFi after a restart. Restart the Switch and put it back in the dock.", "sys-botbase");
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("sys-botbase install / switch failed: " + ex);
            Status(ex.Message);
            await Dialogs.Info(this, ex.Message, "sys-botbase");
        }
    }

    /// <summary>
    /// The WiFi fix for Sword / Shield and BDSP in one place: what goes wrong, whether ldn_mitm is on the Switch (read from the
    /// SD card on request), install / reinstall it, and how to switch it off for local trades.
    /// </summary>
    private async Task WifiFixMenu()
    {
        var s = AppSettings.Current;
        string? found = null;
        while (true)
        {
            var status = found ?? s.LdnMitmFor switch
            {
                "" => "Status: not installed by ShinyForge yet.",
                "yours" => "Status: you said it's installed.",
                var ams => $"Status: installed by ShinyForge for Atmosphère {ams}.",
            };
            var text = "The problem: " + LdnMitmInstaller.WhyNeeded.Replace(" Install it with the WiFi fix button.", "") + "\n\n" + status + "\n\n" +
                       "The fix: Install ldn_mitm (close your game first). ShinyForge reads your Atmosphère version from the SD card, " +
                       "copies the matching ldn_mitm and its on/off switch, then you restart the Switch. You only do this once " +
                       "(and again after updating Atmosphère).\n\n" +
                       $"Local trades with a friend's Switch: press {LdnMitmInstaller.MenuCombo} in any game, open ldnmitm_config and " +
                       "turn it off. It's back on after every restart." +
                       (s.SwitchUsb ? "\n\nYou use sys-botbase over USB right now, so the WiFi problem doesn't affect the bots." : "");
            const string close = "Close", check = "Check my Switch", have = "It's already installed";
            var install = s.LdnMitmFor == "" ? "Install ldn_mitm" : "Reinstall / update ldn_mitm";
            var buttons = new List<string> { close, install, check };
            if (s.LdnMitmFor == "") buttons.Add(have);
            var choice = await Dialogs.Show(this, text, "ShinyForge - WiFi fix (Sword / Shield, BDSP)", buttons.ToArray());
            if (choice == install) { await InstallLdnMitm(); return; }
            if (choice == have) { s.LdnMitmFor = "yours"; s.Save(); found = null; continue; }
            if (choice != check) return;
            if (!await IpPrompt.EnsureSwitch(this)) return;
            if (HuntService.IsPythonHuntRunning() || EncounterBotService.IsRunning) { await Dialogs.Info(this, "A hunt is running on the Switch - stop it first.", "WiFi fix"); return; }
            if (await Dialogs.Show(this, "No game may be open on the Switch (ShinyForge starts the FTP app from the HOME menu to read the SD card). " +
                    "Save and close your game, then press OK.", "WiFi fix", Dialogs.Cancel, Dialogs.Ok) != Dialogs.Ok) continue;
            try
            {
                var st = await Task.Run(() => LdnMitmInstaller.Check(s.SwitchIP, s.SwitchPort, m => Dialogs.Ui(() => Status(m))));
                Status("");
                found = $"Status (read from the SD card): Atmosphère {st.Atmosphere}, ldn_mitm {(st.Installed ? "is installed" : "is NOT installed")}. " +
                        (st.Source == null ? $"ShinyForge has no ldn_mitm for Atmosphère {st.Atmosphere} - use sys-botbase over USB instead."
                                           : $"ShinyForge can install the matching one ({st.Source}).");
                if (st.Installed && s.LdnMitmFor == "") { s.LdnMitmFor = "yours"; s.Save(); }
                if (!st.Installed && s.LdnMitmFor != "") { s.LdnMitmFor = ""; s.Save(); }
            }
            catch (Exception ex)
            {
                AppPaths.Log("ldn_mitm check failed: " + ex);
                Status(ex.Message);
                found = "Status: couldn't read the SD card - " + ex.Message;
            }
        }
    }

    /// <summary>
    /// Copies ldn_mitm for the Switch's Atmosphère onto the SD card over the FTP app (<see cref="LdnMitmInstaller"/>) and tells
    /// the user to restart the Switch. No game may be open.
    /// </summary>
    private async Task InstallLdnMitm()
    {
        if (HuntService.IsPythonHuntRunning() || EncounterBotService.IsRunning) { await Dialogs.Info(this, "A hunt is running on the Switch - stop it first.", "ldn_mitm"); return; }
        if (await Dialogs.Show(this, "No game may be open on the Switch (ShinyForge starts the FTP app from the HOME menu). " +
                "Save and close your game, then press OK.", "ldn_mitm", Dialogs.Cancel, Dialogs.Ok) != Dialogs.Ok) return;
        var s = AppSettings.Current;
        try
        {
            var done = await LdnMitmInstaller.Install(s.SwitchIP, s.SwitchPort, m => Dialogs.Ui(() => Status(m)));
            Status("ldn_mitm is on the SD card - restart the Switch.");
            await Dialogs.Info(this, $"ldn_mitm for Atmosphère {done.Atmosphere} is on the SD card" +
                                     (done.AddedMenu ? ", with an overlay menu (Ultrahand) to switch it on and off" : ", with its on/off switch") + ". " +
                                     "Restart the Switch (hold POWER → Power Options → Restart) to start it. Sword / Shield and BDSP then keep the " +
                                     "WiFi - and sys-botbase - while they use local wireless.\n\n" +
                                     "While it's on, local wireless in EVERY game only finds other Switches running ldn_mitm, so local trades and " +
                                     $"battles with a friend's Switch don't find each other. To switch it off: press {LdnMitmInstaller.MenuCombo} " +
                                     "in any game (or on the HOME menu), open ldnmitm_config and turn it off - then start the game you want to trade " +
                                     "in. It's on again after the Switch restarts (or turn it back on there). Online trades aren't affected.\n\n" +
                                     "If the Switch ever fails to boot after this, take out the SD card and delete the folder " +
                                     "atmosphere/contents/4200000000000010 on it.", "ldn_mitm");
        }
        catch (Exception ex)
        {
            AppPaths.Log("ldn_mitm install failed: " + ex);
            Status(ex.Message);
            await Dialogs.Info(this, ex.Message, "ldn_mitm");
        }
    }

    /// <summary>Starts Pokémon Automation's Computer Control (or says where to get it) and opens this game's program list.</summary>
    private async Task PokemonAutomationMenu()
    {
        var found = PokemonAutomation.Find() != null;
        var start = found ? "Start it + programs" : "Download + setup guide";
        var r = await Dialogs.Show(this,
            $"Pokémon Automation's Computer Control has tested programs for this game ({PokemonAutomation.ProgramsSummary(_game)}). It runs on an " +
            "UNMODDED Switch through a microcontroller (e.g. an ESP32-S3 with their firmware - not at the same time as pokeldn) plus a capture " +
            "card, or on a modded Switch through sys-botbase. It's their program, for personal, non-profit use." +
            (found ? "" : "\n\nIt isn't on this computer yet: unzip PA-SerialPrograms-*.zip (from their GitHub) into Downloads, Desktop or Documents - not OneDrive."),
            "Pokémon Automation", start, "Only the programs", Dialogs.Cancel);
        if (r == null || r == Dialogs.Cancel) return;
        try
        {
            if (r == start && found && await PaEquipmentReady() && await PaUnblocked()) PokemonAutomation.Launch(_game);
            if (r == start && !found) { PokemonAutomation.Open(PokemonAutomation.Releases); PokemonAutomation.Open(PokemonAutomation.SetupGuide); }
            PokemonAutomation.Open(PokemonAutomation.ProgramsUrl(_game));
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) // "The operation was canceled by the user"
        {
            Status("Pokémon Automation wasn't started - Windows' security question was cancelled.");
        }
        catch (Exception ex) { await Dialogs.Info(this, ex.Message, "Pokémon Automation"); }
    }

    /// <summary>
    /// Windows asks "The publisher could not be verified" before every start while Pokémon Automation's files carry the
    /// downloaded-from-the-internet mark. Offers to remove it (the user decides). False = don't start it.
    /// </summary>
    private async Task<bool> PaUnblocked()
    {
        if (!OsInfo.IsWindows || !PokemonAutomation.IsBlocked()) return true;
        const string unblock = "Remove the mark", anyway = "Start it anyway";
        var r = await Dialogs.Show(this,
            "Windows marks Pokémon Automation as downloaded from the internet, so it asks \"The publisher could not be verified. " +
            "Are you sure you want to run this software?\" every time it starts.\n\n" +
            "Remove the mark from its folder (what Properties → Unblock does) only if you downloaded it from Pokémon Automation's GitHub. " +
            "Otherwise start it anyway and choose Run when Windows asks.",
            "Pokémon Automation", anyway, unblock, Dialogs.Cancel);
        if (r is null or Dialogs.Cancel) return false;
        if (r == unblock) Status($"Unblocked {PokemonAutomation.Unblock()} file(s) of Pokémon Automation.");
        return true;
    }
}

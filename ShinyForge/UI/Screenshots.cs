using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// Self-test mode (--screenshot DIR): opens the main pages and every window, saves each as a PNG and exits. Lets the
/// macOS / Linux builds be checked on a machine without anyone clicking through them.
/// </summary>
public static class Screenshots
{
    public static async Task Run(string dir, IClassicDesktopStyleApplicationLifetime desktop)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        try
        {
            var main = App.MainWindow!;
            await Settle(2500);
            // SHINYFORGE_SHOTS=turbo: only the Turbo button page (touches no console, so it's safe while a hunt runs)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "turbo")
            {
                await TurboShots(main, dir, log);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=guide: every picture with the sidebar in the user guide and the README, under its name there (portable copies with example data only; touches no console)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "guide" && AppPaths.IsPortable)
            {
                await GuideShots(main, dir, log);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=report: the window that shows an error report before it's sent, with a made-up error (sends nothing)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "report")
            {
                var item = new HealthItem("HOME Box Sorter", HealthState.Error, "The cursor didn't reach row 2, column 3", DateTime.Now,
                                          "The cursor didn't reach row 2, column 3\n\nRun log (last lines):\nReading box 1...");
                var (title, body) = ErrorDoctor.PrepareReport(item, ErrorDoctor.Diagnose(item), null);
                await Window(new ReportReviewWindow(title, body), Path.Combine(dir, "6_report.png"), log);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=suggest: Home with the sidebar, and the Suggest a feature window (sends nothing)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "suggest")
            {
                await Window(new SuggestWindow("A timer for Masuda method eggs\nFor Brilliant Diamond: show how long it takes on average."), Path.Combine(dir, "6_suggest.png"), log);
                await Window(new SuggestWindow(), Path.Combine(dir, "6_suggest_empty.png"), log);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=viewer: the encounter viewer with made-up Pokémon, long enough for its timer to read too (touches no console)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "viewer")
            {
                await Window(new EncounterViewerWindow(GameCatalog.Get("sw_sword"), () => new DemoEncounters()), Path.Combine(dir, "6_encounter_viewer.png"), log, 5000);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=extract: a game page's header and the Extract Pokémon window of each kind of game (touches no console)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "extract")
            {
                foreach (var id in new[] { "sw_violet", "sw_lgp", "3ds_umoon", "gb_red", "gba_emerald" })
                {
                    var game = GameCatalog.Get(id);
                    main.Navigate(() => new GamePage(game), "Pokémon " + game.Title);
                    await Settle(1200);
                    await Snap(main, Path.Combine(dir, $"3_page_{id}.png"), log);
                    await Window(new PokemonExtractWindow(game), Path.Combine(dir, $"6_extract_{id}.png"), log);
                }
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=eggs: the egg box program on the Hunt tab and its settings (portable copies only: it picks that bot; touches no console)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "eggs" && AppPaths.IsPortable)
            {
                foreach (var (id, bot) in new[] { ("sw_shield", EncounterBot.PokeRoutineType.SWSH_EggBot), ("sw_shield", EncounterBot.PokeRoutineType.SWSH_AlcremieBoard), ("sw_bd", EncounterBot.PokeRoutineType.BDSP_EggBot) })
                {
                    var game = GameCatalog.Get(id);
                    AppSettings.Current.For(id).EncounterRoutine = bot.ToString();
                    main.Navigate(() => new GamePage(game), "Pokémon " + game.Title);
                    await Settle(2500);
                    await Snap(main, Path.Combine(dir, $"3_eggs_{id}_{bot}.png"), log);
                    await Window(new EncounterBotSettingsWindow(game, bot), Path.Combine(dir, $"6_eggs_settings_{id}_{bot}.png"), log);
                }
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=openhome: the Collection tab after filling the bank of a demo OpenHome in Data\OpenHome demo (portable copies only, never the user's own)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "openhome" && AppPaths.IsPortable)
            {
                var game = GameCatalog.Get("sw_shield");
                Services.OpenHome.OpenHomeBanks.TestDataDir = Path.Combine(AppPaths.DataDir, "OpenHome demo");
                await Services.OpenHome.OpenHomeBanks.FillAsync(game, log.Add);
                var page = new GamePage(game);
                main.Navigate(() => page, "Pokémon " + game.Title);
                await Settle(1500);
                page.SelectTab(2);
                await Settle(2000);
                await Snap(main, Path.Combine(dir, "3_openhome_collection.png"), log);
                // Rescan and sort: its question, and the page after "This game"
                page.GetVisualDescendants().OfType<FancyButton>().First(b => b.Text.StartsWith("Rescan")).PerformClick();
                await Settle(1000);
                var question = main.OwnedWindows.First();
                await Snap(question, Path.Combine(dir, "6_openhome_rescan.png"), log);
                question.GetVisualDescendants().OfType<FancyButton>().First(b => b.Text == "This game").PerformClick();
                await Settle(2500);
                await Snap(main, Path.Combine(dir, "3_openhome_sorted.png"), log);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=board: the banner for a trade board with old firmware (portable copies only; touches no board)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "board" && AppPaths.IsPortable)
            {
                main.ShowBoardBanner(new OldFirmware(new UsbBoard("COM4", "USB Serial Device (COM4)", "303A", "1001"), false, "1.11.0", "1.16.0"));
                await Settle(1500);
                await Snap(main, Path.Combine(dir, "3_board_banner.png"), log);
                main.ShowBoardBanner(new OldFirmware(new UsbBoard("COM7", "USB-Enhanced-SERIAL CH343 (COM7)", "1A86", "55D3"), true, "2026101400", "2026102500"));
                await Settle(800);
                await Snap(main, Path.Combine(dir, "3_controller_banner.png"), log);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=picnic: the Scarlet / Violet picnic egg bot on the Hunt tab, its settings and the question before it starts (portable copies only; touches no console)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "picnic" && AppPaths.IsPortable)
            {
                var game = GameCatalog.Get("sw_violet");
                var page = new GamePage(game);
                main.Navigate(() => page, "Pokémon " + game.Title);
                await Settle(2500);
                await Snap(main, Path.Combine(dir, "3_picnic.png"), log);
                await Window(new EncounterBotSettingsWindow(game, EncounterBot.PokeRoutineType.SV_EggBot), Path.Combine(dir, "6_picnic_settings.png"), log);
                var question = page.ConfirmPicnicEggs();
                await Settle(1200);
                if (main.OwnedWindows.LastOrDefault() is { } asked)
                {
                    await Snap(asked, Path.Combine(dir, "6_picnic_question.png"), log);
                    asked.Close();
                }
                log.Add("closing the question starts the bot: " + await question);
                AppSettings.Current.For(game.Id).EncounterRoutine = EncounterBot.PokeRoutineType.SV_MiniorBot.ToString();
                page = new GamePage(game);
                main.Navigate(() => page, "Pokémon " + game.Title);
                await Settle(2500);
                await Snap(main, Path.Combine(dir, "3_minior.png"), log);
                await Window(new EncounterBotSettingsWindow(game, EncounterBot.PokeRoutineType.SV_MiniorBot), Path.Combine(dir, "6_minior_settings.png"), log);
                question = page.ConfirmMinior();
                await Settle(1200);
                if (main.OwnedWindows.LastOrDefault() is { } minior)
                {
                    await Snap(minior, Path.Combine(dir, "6_minior_question.png"), log);
                    minior.Close();
                }
                log.Add("closing the question starts the bot: " + await question);
                EncounterBotService.Config.SV_Minior.EveryColour = true;
                question = page.ConfirmMinior();
                await Settle(1200);
                if (main.OwnedWindows.LastOrDefault() is { } every)
                {
                    await Snap(every, Path.Combine(dir, "6_minior_question_every.png"), log);
                    every.Close();
                }
                log.Add("closing the question starts the bot: " + await question);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=vivillon: the Saves tab of Violet and its Vivillon patterns window, with the save in SHINYFORGE_SAVE (portable copies only; touches no console)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "vivillon" && AppPaths.IsPortable)
            {
                var game = GameCatalog.Get("sw_violet");
                var page = new GamePage(game);
                main.Navigate(() => page, "Pokémon " + game.Title);
                await Settle(1500);
                page.SelectTab(3);
                await Settle(2000);
                await Snap(main, Path.Combine(dir, "3_vivillon_saves.png"), log);
                // and what it does: High Plains and the shiny living dex, then Make an edited copy
                var vivillon = new VivillonWindow(game, Environment.GetEnvironmentVariable("SHINYFORGE_SAVE"));
                vivillon.Show(main);
                await Settle(1200);
                vivillon.GetVisualDescendants().OfType<RadioButton>().ElementAt(11).IsChecked = true;
                foreach (var i in new[] { 0, 2 }) vivillon.GetVisualDescendants().OfType<CheckBox>().ElementAt(i).IsChecked = true;
                await Settle(800);
                await Snap(vivillon, Path.Combine(dir, "6_vivillon.png"), log);
                vivillon.GetVisualDescendants().OfType<FancyButton>().First(b => b.Text.StartsWith("Make")).PerformClick();
                await Settle(6000);
                if (vivillon.OwnedWindows.LastOrDefault() is { } made)
                {
                    await Snap(made, Path.Combine(dir, "6_vivillon_made.png"), log);
                    made.Close();
                }
                await Settle(500);
                await Snap(vivillon, Path.Combine(dir, "6_vivillon_done.png"), log);
                vivillon.Close();
                await Window(new VivillonWindow(game, null), Path.Combine(dir, "6_vivillon_nosave.png"), log);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=antique: the Shiny Antique Sinistea bot on the Hunt tab, its settings and the question before it starts (portable copies only; touches no console)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "antique" && AppPaths.IsPortable)
            {
                var game = GameCatalog.Get("sw_shield");
                AppSettings.Current.For(game.Id).EncounterRoutine = nameof(EncounterBot.PokeRoutineType.SWSH_AntiqueDen);
                var page = new GamePage(game);
                main.Navigate(() => page, "Pokémon " + game.Title);
                await Settle(2500);
                await Snap(main, Path.Combine(dir, "3_antique.png"), log);
                await Window(new EncounterBotSettingsWindow(game, EncounterBot.PokeRoutineType.SWSH_AntiqueDen), Path.Combine(dir, "6_antique_settings.png"), log);
                var question = page.ConfirmAntiqueDen();
                await Settle(1200);
                if (main.OwnedWindows.LastOrDefault() is { } asked)
                {
                    await Snap(asked, Path.Combine(dir, "6_antique_question.png"), log);
                    asked.Close();
                }
                log.Add("closing the question starts the bot: " + await question);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=sos: the SOS hunt window with the saved setup, and what closing it saves (portable copies only; touches no console)
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "sos" && AppPaths.IsPortable)
            {
                var game = GameCatalog.Get("3ds_umoon");
                string Picks() { var s = Services.ThreeDS.SosHuntSetup.Load(game.Id); return $"Imprison slot {s.ImprisonSlot} moves [{string.Join(",", s.ImprisonKoMoves ?? new[] { -1 })}], knock-out slot {s.KnockerSlot} moves [{string.Join(",", s.KnockerKoMoves ?? new[] { -1 })}]"; }
                var before = Picks();
                await Window(new SosHuntWindow(new GamePage(game), game), Path.Combine(dir, "6_sos.png"), log);
                log.Add($"picks before: {before}");
                log.Add($"picks after:  {Picks()}");
                log.Add(before == Picks() ? "SAME" : "CHANGED");
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            // SHINYFORGE_SHOTS=3dscontroller: only the 3DS controller window, talking to this PC instead of the 3DS
            if (Environment.GetEnvironmentVariable("SHINYFORGE_SHOTS") == "3dscontroller")
            {
                await Window(new ThreeDSControllerWindow("127.0.0.1"), Path.Combine(dir, "6_3ds_controller.png"), log, 3500);
                File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
                desktop.Shutdown();
                return;
            }
            await Snap(main, Path.Combine(dir, "1_home.png"), log);
            main.ShowGames();
            await Settle(1500);
            await Snap(main, Path.Combine(dir, "2_games.png"), log);
            foreach (var id in new[] { "sw_frlg_lg", "sw_shield", "3ds_umoon", "sw_violet", "sw_pla", "nds_black", "gba_emerald", "gbc_crystal", "gb_red" })
            {
                var game = GameCatalog.Get(id);
                main.Navigate(() => new GamePage(game), "Pokémon " + game.Title);
                await Settle(3000);
                await Snap(main, Path.Combine(dir, $"3_game_{id}.png"), log);
            }
            // every tab of a Switch game and of a 3DS game
            foreach (var id in new[] { "sw_shield", "3ds_umoon", "gbc_crystal", "nds_black2" })
            {
                var game = GameCatalog.Get(id);
                var page = new GamePage(game);
                main.Navigate(() => page, "Pokémon " + game.Title);
                for (var t = 1; t <= 4; t++)
                {
                    page.SelectTab(t);
                    await Settle(1200);
                    await Snap(main, Path.Combine(dir, $"3_game_{id}_tab{t}.png"), log);
                }
                page.SelectTab(0);
                // Ultra Sun / Ultra Moon: the Partner Cap Pikachu section (QR code, set-up steps, Start) further down the Hunt tab
                if (id == "3ds_umoon")
                {
                    await Settle(800);
                    var heading = page.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text?.StartsWith("Start Partner Cap Pikachu") == true);
                    heading?.BringIntoView();
                    await Settle(1200);
                    await Snap(main, Path.Combine(dir, "3_game_3ds_umoon_partnercap.png"), log);
                }
            }
            main.Navigate(() => new GamePage(GameCatalog.Home), "Pokémon HOME");
            await Settle(2000);
            await Snap(main, Path.Combine(dir, "3_game_home.png"), log);
            main.ShowAchievements();
            await Settle(2000);
            await Snap(main, Path.Combine(dir, "4_achievements.png"), log);
            // the sidebar pages: Tools & Updates, every Settings section, Hunts and the system check
            main.ShowTools();
            await Settle(2500);
            await Snap(main, Path.Combine(dir, "5_tools.png"), log);
            main.ShowSettings();
            await Settle(800);
            var settings = main.GetVisualDescendants().OfType<SettingsPage>().First();
            for (var i = 0; i < settings.SectionCount; i++)
            {
                settings.Select(i);
                await Settle(800);
                await Snap(main, Path.Combine(dir, $"5_settings_{i + 1}.png"), log);
            }
            settings.Select(0);
            main.ShowTurbo();
            await Settle(800);
            await Snap(main, Path.Combine(dir, "5_turbo.png"), log);
            main.ShowHunts();
            await Settle(2000);
            await Snap(main, Path.Combine(dir, "5_hunts.png"), log);
            main.ShowHome();
            await Settle(500);
            main.ShowHealth();
            await Settle(1500);
            await Snap(main, Path.Combine(dir, "5_health.png"), log);
            main.ShowAchievements("nds_black");
            await Settle(2000);
            await Snap(main, Path.Combine(dir, "4_achievements_retro.png"), log);
            await Window(AchievementToast.Preview(new Services.Achievements.Toast(1, "Masuda's Method", "Own a shiny Pokémon you hatched from an Egg.",
                Services.Achievements.Tier.Gold, "Sword & Shield", DateTime.Now, Points: 90)), Path.Combine(dir, "4_achievement_popup.png"), log);
            // the same pages at the smallest window size, where text and buttons have the least room
            var (w0, h0) = (main.Width, main.Height);
            (main.Width, main.Height) = (main.MinWidth, main.MinHeight);
            foreach (var id in new[] { "sw_frlg_lg", "sw_shield", "3ds_umoon", "sw_violet", "nds_black", "gbc_crystal" })
            {
                var game = GameCatalog.Get(id);
                main.Navigate(() => new GamePage(game), "Pokémon " + game.Title);
                await Settle(2500);
                await Snap(main, Path.Combine(dir, $"3_game_{id}_smallest.png"), log);
            }
            main.ShowAchievements();
            await Settle(2000);
            await Snap(main, Path.Combine(dir, "4_achievements_smallest.png"), log);
            main.ShowGames();
            await Settle(1500);
            await Snap(main, Path.Combine(dir, "2_games_smallest.png"), log);
            main.ShowTools();
            await Settle(2000);
            await Snap(main, Path.Combine(dir, "5_tools_smallest.png"), log);
            main.ShowSettings();
            await Settle(1500);
            await Snap(main, Path.Combine(dir, "5_settings_smallest.png"), log);
            main.ShowTurbo();
            await Settle(800);
            await Snap(main, Path.Combine(dir, "5_turbo_smallest.png"), log);
            main.ShowHunts();
            await Settle(1500);
            await Snap(main, Path.Combine(dir, "5_hunts_smallest.png"), log);
            main.ShowHealth();
            await Settle(1500);
            await Snap(main, Path.Combine(dir, "5_health_smallest.png"), log);
            main.ShowHome();
            await Settle(1500);
            await Snap(main, Path.Combine(dir, "1_home_smallest.png"), log);
            (main.Width, main.Height) = (w0, h0);
            await Window(new HomeSorterWindow(), Path.Combine(dir, "6_home_sorter.png"), log, 2000);
            await Window(new EventTradeWindow("sw_violet"), Path.Combine(dir, "6_event_trade.png"), log, 4000);
            // the same window giving away RoCs-PC Pokémon with touch trades on (the user's own choices are put back after)
            var trade = AppSettings.Current.EventTrade;
            var (give, touch) = (trade.Giveaway, trade.TouchTrade);
            (trade.Giveaway, trade.TouchTrade) = (true, true);
            await Window(new EventTradeWindow("sw_violet"), Path.Combine(dir, "6_trade_giveaways.png"), log, 4000);
            (trade.Giveaway, trade.TouchTrade) = (give, touch);
            AppSettings.Current.Save();
            await Window(new FullDexWindow(GameCatalog.Get("nds_heartgold"), _ => { }), Path.Combine(dir, "6_fulldex.png"), log, 3000);
            await Window(new MgbaWindow(GameCatalog.Get("gbc_crystal"), _ => { }), Path.Combine(dir, "6_mgba.png"), log, 3000);
            await Window(new StreamlabsSetupWindow(new[] { "Game Capture 4K60 Pro MK.2", "USB Video" }), Path.Combine(dir, "6_streamlabs.png"), log);
            await Window(new ThreeDSControllerWindow(AppSettings.Current.ThreeDSIP is { Length: > 0 } ip3 ? ip3 : "127.0.0.1"), Path.Combine(dir, "6_3ds_controller.png"), log, 3500);
            await Window(new HuntOptionsWindow(GameCatalog.Get("sw_frlg_lg"), true), Path.Combine(dir, "5_hunt_options.png"), log);
            await Window(new WhereToFindWindow(GameCatalog.Get("sw_violet"), 1013), Path.Combine(dir, "5_where_to_find.png"), log, 2500);
            await Window(new HuntStatsWindow(), Path.Combine(dir, "5_hunt_stats.png"), log, 2000);
            await Window(new BackupsWindow(), Path.Combine(dir, "5_backups.png"), log);
            await Window(new PokeldnWindow(), Path.Combine(dir, "5_pokeldn.png"), log, 8000);
            await Window(new EncounterViewerWindow(GameCatalog.Get("sw_sword"), () => new DemoEncounters()), Path.Combine(dir, "6_encounter_viewer.png"), log, 2500);
            log.Add("ALL SCREENS RENDERED");
        }
        catch (Exception e) { log.Add("FAILED: " + e); }
        File.WriteAllLines(Path.Combine(dir, "screens.log"), log);
        desktop.Shutdown();
    }

    /// <summary>The Turbo button page with each connection, at the normal and the smallest size (the user's choices are put back).</summary>
    private static async Task TurboShots(MainWindow main, string dir, List<string> log)
    {
        var s = AppSettings.Current;
        var mine = s.Turbo;
        foreach (var (w, h, size) in new[] { (main.Width, main.Height, ""), (main.MinWidth, main.MinHeight, "_smallest") })
        {
            (main.Width, main.Height) = (w, h);
            foreach (var c in new[] { Services.TurboService.Esp32, Services.TurboService.Wifi })
            {
                s.Turbo = new Services.TurboOptions { Connection = c, Buttons = { "A", "ZR" } };
                main.ShowTurbo();
                await Settle(1000);
                await Snap(main, Path.Combine(dir, $"5_turbo_{c}{size}.png"), log);
            }
        }
        s.Turbo = mine;
        s.Save();
    }

    /// <summary>The guide's pictures that show the sidebar. The Collection tab uses a demo OpenHome in Data\OpenHome demo, never the user's own.</summary>
    private static async Task GuideShots(MainWindow main, string dir, List<string> log)
    {
        Task Take(string name) => Snap(main, Path.Combine(dir, name + ".png"), log);
        async Task<GamePage> Open(string id, EncounterBot.PokeRoutineType? bot = null)
        {
            if (bot != null) AppSettings.Current.For(id).EncounterRoutine = bot.ToString()!;
            main.ShowGames();   // (a game page that's already open would be shown again as it is, with its old bot)
            await Settle(500);
            main.OpenGame(GameCatalog.Get(id));
            await Settle(2500);
            return main.GetVisualDescendants().OfType<GamePage>().First();
        }
        async Task Tab(GamePage page, int tab, string name)
        {
            page.SelectTab(tab);
            await Settle(1500);
            await Take(name);
        }
        Services.OpenHome.OpenHomeBanks.TestDataDir = Path.Combine(AppPaths.DataDir, "OpenHome demo");
        Services.OpenHome.OpenHomeBanks.IsOpen = () => false;
        await Services.OpenHome.OpenHomeBanks.FillAsync(GameCatalog.Get("sw_shield"), log.Add);

        // Home as on a PC with every program set up: the ones the demo copy doesn't have aren't listed (Tools & Updates looks again)
        foreach (var d in DependencyService.All.Where(d => d.State == DepState.Missing)) d.State = DepState.Ok;
        AppSettings.Current.RecentGames = new() { "sw_shield", "sw_violet", "3ds_umoon", "sw_frlg_lg" };
        main.ShowHome();
        await Settle(1500);
        await Take("home");
        main.ShowGames();
        await Settle(2000);
        await Take("games");
        await Open("sw_frlg_lg");
        await Take("hunt-frlg");
        var moon = await Open("3ds_umoon");
        await Take("hunt-3ds");
        await Tab(moon, 4, "tab-console-tools-3ds");
        await Open("sw_violet", EncounterBot.PokeRoutineType.SV_EggBot);
        await Take("picnic-eggs");
        await Open("sw_violet", EncounterBot.PokeRoutineType.SV_MiniorBot);
        await Take("shiny-minior");
        await Open("sw_shield", EncounterBot.PokeRoutineType.SWSH_EggBot);
        await Take("egg-boxes");
        await Open("sw_shield", EncounterBot.PokeRoutineType.SWSH_AntiqueDen);
        await Take("antique-sinistea");
        AppSettings.Current.For("sw_shield").EncounterRoutine = "";
        var shield = await Open("sw_shield");
        await Take("hunt-encounter-bot");
        await Tab(shield, 1, "tab-record");
        await Tab(shield, 2, "tab-collection");
        await Tab(shield, 3, "tab-saves");
        await Tab(shield, 4, "tab-console-tools");
        main.ShowGames();
        await Settle(500);
        main.Navigate(() => new GamePage(GameCatalog.Home), "Pokémon HOME");
        await Settle(2000);
        await Take("pokemon-home-page");
        main.ShowHunts();
        await Settle(2000);
        await Take("hunts");
        main.ShowAchievements();
        await Settle(2000);
        await Take("achievements");
        main.ShowAchievements("nds_black");
        await Settle(2000);
        await Take("retroachievements");
        main.ShowTurbo();
        await Settle(1000);
        await Take("turbo");
        main.ShowTools();
        await Settle(2500);
        await Take("tools");
        main.ShowSettings();
        await Settle(1000);
        var settings = main.GetVisualDescendants().OfType<SettingsPage>().First();
        foreach (var (section, name) in new[] { (0, "settings-consoles"), (4, "settings-notifications"), (8, "settings-stream") })
        {
            settings.Select(section);
            await Settle(800);
            await Take(name);
        }
        settings.Select(0);
        main.ShowHome();
        main.ShowHealth();
        await Settle(1500);
        await Take("system-check");
    }

    private static async Task Settle(int ms)
    {
        var end = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < end) await Task.Delay(100);
    }

    private static async Task Window(Window w, string file, List<string> log, int wait = 1200)
    {
        w.Show();
        await Settle(wait);
        await Snap(w, file, log);
        // and at the smallest size the window allows
        if (w.MinWidth > 0 && w.MinWidth < w.Width || w.MinHeight > 0 && w.MinHeight < w.Height)
        {
            if (w.MinWidth > 0) w.Width = Math.Min(w.Width, w.MinWidth);
            if (w.MinHeight > 0) w.Height = Math.Min(w.Height, w.MinHeight);
            await Settle(800);
            await Snap(w, Path.ChangeExtension(file, null) + "_smallest.png", log);
        }
        w.Close();
    }

    private static Task Snap(TopLevel t, string file, List<string> log)
    {
        var size = new PixelSize((int)Math.Max(1, t.Bounds.Width), (int)Math.Max(1, t.Bounds.Height));
        using var rtb = new RenderTargetBitmap(size, new Vector(96, 96));
        rtb.Render(t);
#pragma warning disable CS0618 // the simple PNG save is all a test screenshot needs
        rtb.Save(file);
#pragma warning restore CS0618
        log.Add($"rendered {Path.GetFileName(file)} ({size.Width}x{size.Height})");
        var overlaps = Overlaps(t, out var checkedItems);
        log.Add($"   {checkedItems} texts / controls checked for overlap, {overlaps.Count} overlapping");
        foreach (var o in overlaps) log.Add($"OVERLAP {Path.GetFileName(file)}: {o}");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Text and controls that cover each other: every visible text, button, box, list and tick box, where it really is on
    /// the window (also the parts scrolled out of view), clipped by its scroll areas. Two that overlap - and aren't one
    /// inside the other - are reported, so a label running into a box or two lines on top of each other can't slip by.
    /// </summary>
    public static List<string> Overlaps(TopLevel t, out int checkedItems)
    {
        var items = new List<(Control C, Rect R, string What, ScrollViewer? Page)>();
        var spills = new List<string>();
        foreach (var v in t.GetVisualDescendants())
        {
            if (v is not Control c || !c.IsEffectivelyVisible || c.Bounds.Width < 1 || c.Bounds.Height < 1 || c.Opacity < 0.05) continue;
            string? what = c switch
            {
                TextBlock tb when !string.IsNullOrWhiteSpace(tb.Text) => $"text \"{Short(tb.Text)}\"",
                FancyButton f => $"button \"{Short(f.Text)}\"",
                Button or TextBox or ComboBox or NumericUpDown or CheckBox or RadioButton or ListBox or Slider => c.GetType().Name,
                _ => null,
            };
            if (what == null) continue;
            if (c.TranslatePoint(new Point(0, 0), t) is not { } at) continue;
            var size = c.Bounds.Size;
            // text drawn wider or taller than its box (a fixed width, no wrapping or "...") spills onto what's beside it
            if (c is TextBlock { TextTrimming: var trim } box && trim == TextTrimming.None && box.TextLayout is { } layout)
            {
                var need = new Size(layout.Width + box.Padding.Left + box.Padding.Right, layout.Height + box.Padding.Top + box.Padding.Bottom);
                if (need.Width > size.Width + 3 || need.Height > size.Height + 3)   // (rounding: a pixel or two is no spill)
                    spills.Add($"{what} needs {(int)need.Width}x{(int)need.Height} but has {(int)size.Width}x{(int)size.Height}");
                size = new Size(Math.Max(size.Width, need.Width), Math.Max(size.Height, need.Height));
            }
            var r = new Rect(at, size);
            // cut off: sticking out of its card, or past the window's right edge
            var card = c.GetVisualAncestors().OfType<Card>().FirstOrDefault();
            if (card != null && card.TranslatePoint(new Point(0, 0), t) is { } cp && r.Right > cp.X + card.Bounds.Width + 2)
                spills.Add($"{what} sticks out of its card \"{Short(card.Title)}\" by {(int)(r.Right - cp.X - card.Bounds.Width)} px");
            else if (r.Right > t.Bounds.Width + 2 && r.X < t.Bounds.Width)
                spills.Add($"{what} is cut off by the window's right edge ({(int)(r.Right - t.Bounds.Width)} px)");
            // what is clipped by a panel or an inner scroll area (a list) isn't on screen there; the page's own scroll area
            // (the outermost) is looked through, so the parts of a long page below the window are checked too
            var page = c.GetVisualAncestors().OfType<ScrollViewer>().LastOrDefault();
            foreach (var a in c.GetVisualAncestors().OfType<Control>())
            {
                if (a is Avalonia.Controls.Presenters.ScrollContentPresenter && a.TemplatedParent == page) break;   // the page's own scroll area and above
                if (a.ClipToBounds && a.TranslatePoint(new Point(0, 0), t) is { } ap)
                    r = r.Intersect(new Rect(ap, a.Bounds.Size));
            }
            if (r.Width < 1 || r.Height < 1) continue;
            items.Add((c, r, what, page));
        }
        checkedItems = items.Count;
        var result = spills.Select(s => "SPILLS: " + s).ToList();
        for (var i = 0; i < items.Count; i++)
            for (var j = i + 1; j < items.Count; j++)
            {
                var (a, ra, wa, pa) = items[i];
                var (b, rb, wb, pb) = items[j];
                if (pa != pb) continue;   // a page scrolled under the window's header or status bar isn't on top of it
                var x = ra.Intersect(rb);
                if (x.Width < 2 || x.Height < 2) continue;
                if (a.GetVisualAncestors().Contains(b) || b.GetVisualAncestors().Contains(a)) continue;
                result.Add($"{wa} and {wb} at {(int)x.X},{(int)x.Y} ({(int)x.Width}x{(int)x.Height})");
            }
        return result;
    }

    private static string Short(string? s) { s = (s ?? "").Replace('\n', ' '); return s.Length > 40 ? s[..40] + "..." : s; }
}

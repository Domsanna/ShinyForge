using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>The game page's encounter bot (Sys-EncounterBot built in): Let's Go, Sword/Shield, Brilliant Diamond/Shining Pearl, and ShinyForge's own bots.</summary>
public sealed partial class GamePage
{
    private LogView? _botLog;

    private void BuildEncounterBotHunt(Card card)
    {
        var routines = EncounterBotService.RoutinesFor(_game);
        var picnic = routines.All(r => EncounterBotService.IsPicnicBot(r.Type));     // meets no Pokémon, so it logs no encounters
        card.Body.Children.Add(Info("Reads the game's memory over sys-botbase" + (picnic ? "" : ", logs every encounter and stops on what you set") + ". Open the game where the bot should start, then press Start."));
        var pick = Skin.Combo(routines.Select(r => r.Title), null, 260);
        var saved = routines.ToList().FindIndex(r => r.Type.ToString() == _gs.EncounterRoutine);
        pick.SelectedIndex = saved >= 0 ? saved : 0;
        var about = Info(routines[pick.SelectedIndex].Description);
        var what = Info("", Skin.Gold);
        PokeRoutineType Routine() => routines[Math.Max(0, pick.SelectedIndex)].Type;
        void ShowWhat() => what.Text = "Set to: " + EncounterBotService.Describe(Routine());
        pick.SelectionChanged += (_, _) =>
        {
            if (pick.SelectedIndex < 0) return;
            about.Text = routines[pick.SelectedIndex].Description;
            _gs.EncounterRoutine = Routine().ToString();
            AppSettings.Current.Save();
            ShowWhat();
        };
        ShowWhat();
        card.Body.Children.Add(Skin.Row(Skin.T("Bot", 13, Skin.Text, wrap: false), pick));
        card.Body.Children.Add(about);
        card.Body.Children.Add(what);

        var settings = new FancyButton("Bot settings", Skin.GlyphSettings, Skin.PanelHi);
        settings.Click += async (_, _) =>
        {
            if (EncounterBotService.IsRunning) { await Dialogs.Info(this, "Stop the bot first - it reads its settings when it starts.", "Encounter bot"); return; }
            await new EncounterBotSettingsWindow(_game, Routine()).ShowDialog(Dialogs.Owner(this)!);
            ShowWhat();
        };
        var targets = new FancyButton("Stop targets", Skin.GlyphSettings, Skin.PanelHi);
        targets.Click += async (_, _) => await new HuntOptionsWindow(_game, rngAvailable: false, targetsOnly: true).ShowDialog(Dialogs.Owner(this)!);
        var start = new FancyButton("Start", Skin.GlyphPlay, Skin.Accent);
        var stop = new FancyButton("Stop", Skin.GlyphStop, Skin.StopRed);
        var log = _botLog = Skin.LogBox(220);
        void Say(string s) => Dialogs.Ui(() => Skin.Append(log, $"[{DateTime.Now:HH:mm:ss}] {s}"));
        void Buttons()
        {
            var running = EncounterBotService.IsRunning;
            start.IsEnabled = !running;
            stop.IsEnabled = running && EncounterBotService.RunningGame?.Id == _game.Id;
            pick.IsEnabled = !running;
            targets.IsVisible = !EncounterBotService.IsBoxBot(Routine());
        }

        async Task Run()
        {
            if (EncounterBotService.IsRunning) { Say($"The bot is already running ({EncounterBotService.RunningGame?.Title})."); return; }
            if (HuntService.IsPythonHuntRunning())
            {
                await Dialogs.Info(this, "The Python hunter is running on the Switch - stop it first (sys-botbase has one controller).", "Encounter bot");
                return;
            }
            var s = AppSettings.Current;
            if (EncounterBotService.IsBoardBot(Routine()))
            {
                if (await ConfirmAlcremieBoard()) await StartBot(Routine());
                return;
            }
            if (!await IpPrompt.EnsureSwitch(this)) return;
            if (LdnMitmInstaller.Needed(_game) && !s.SwitchUsb && s.LdnMitmFor == "")
            {
                const string install = "Install ldn_mitm", have = "It's already installed";
                var pick = await Dialogs.Show(this, LdnMitmInstaller.WhyNeeded + "\n\nShinyForge hasn't installed ldn_mitm on this Switch. Install it now? " +
                                                    "(ShinyForge picks the build for your Atmosphère; then you restart the Switch.)",
                                              "Encounter bot - ldn_mitm", Dialogs.Cancel, install, have);
                if (pick == install) { await InstallLdnMitm(); return; }
                if (pick != have) return;
                s.LdnMitmFor = "yours";
                s.Save();
            }
            if (!await EnsureGameOpen()) return;
            var routine = Routine();
            if (EncounterBotService.IsEggBot(routine) && !await ConfirmEggBoxes(routine)) return;
            if (routine == PokeRoutineType.SWSH_AlcremieBot && !await ConfirmAlcremie()) return;
            if (routine == PokeRoutineType.SV_EggBot && !await ConfirmPicnicEggs()) return;
            if (routine == PokeRoutineType.SV_MiniorBot && !await ConfirmMinior()) return;
            if (routine == PokeRoutineType.SWSH_AntiqueDen && !await ConfirmAntiqueDen()) return;
            Say("Connecting to the Switch...");
            await StartBot(routine);
        }
        async Task StartBot(PokeRoutineType routine)
        {
            var s = AppSettings.Current;
            start.IsEnabled = false;
            try
            {
                HuntProfiles.NoteHuntStarted(_game);
                await Task.Run(() => EncounterBotService.Start(_game, routine, s.SwitchIP, s.SwitchPort));
                StartClipBuffer();
                Status($"Encounter bot started: {EncounterBotService.Describe(routine)}.");
            }
            catch (Exception ex)
            {
                Say("Couldn't start: " + ex.Message);
                await Dialogs.Info(this, ex.Message, "Encounter bot");
            }
            Buttons();
        }
        pick.SelectionChanged += (_, _) => Buttons();
        start.Click += async (_, _) => await Run();
        stop.Click += (_, _) => { Say("Stopping..."); EncounterBotService.Stop(); };

        Action<string> logged = Say;
        Action<Game, PKM?, string> found = (g, pk, name) => { if (g.Id == _game.Id) OnFound(name, pk?.IsShiny ?? name.StartsWith("Shiny", StringComparison.Ordinal)); };
        Action<Game, Exception?> stopped = (g, _) => Dialogs.Ui(() => { Buttons(); if (g.Id == _game.Id) _clips.Stop(); });
        EncounterBotService.Logged += logged;
        EncounterBotService.Found += found;
        Action<Game, PKM> kept = (g, pk) => { if (g.Id == _game.Id) OnFound(SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English), true); };
        EncounterBotService.Kept += kept;
        EncounterBotService.Stopped += stopped;
        _poll.Tick += (_, _) => Buttons();
        _botUnsubscribe = () =>
        {
            EncounterBotService.Logged -= logged;
            EncounterBotService.Found -= found;
            EncounterBotService.Kept -= kept;
            EncounterBotService.Stopped -= stopped;
        };
        Buttons();
        if (EncounterBotService.RunningGame?.Id == _game.Id) Say($"The bot is running: {EncounterBotService.Describe(EncounterBotService.RunningRoutine)}.");

        AddHuntRow(card, [start, stop, settings, targets], [ShinyClipsButton()]);
        card.Body.Children.Add(Skin.Section("Bot log", 14));
        card.Body.Children.Add(log);
        var logFile = EncounterBotService.Config.Folder.EncounterLogFile;
        if (!picnic && !string.IsNullOrWhiteSpace(logFile)) card.Body.Children.Add(Info("Every encounter is logged to " + logFile));
    }

    /// <summary>What must be ready before Milcery are evolved. False = don't start.</summary>
    private async Task<bool> ConfirmAlcremie()
    {
        const string go = "Start";
        var c = EncounterBotService.Config.SWSH_Alcremie;
        var n = Math.Clamp(c.HowManyForms, 1, AlcremieForms.Count);
        return await Dialogs.Show(this,
            $"The bot evolves {(n == 1 ? "one" : n)} of the {(c.Milcery switch { MilceryChoice.Shiny_only => "shiny Milcery", MilceryChoice.Plain_only => "Milcery that aren't shiny", _ => "Milcery (shiny ones first)" })} in your boxes into {(n == AlcremieForms.Count ? "all 63 forms" : n == 1 ? "the first form" : $"the first {n} forms")} of Alcremie. That can't be undone, so back up your save first (JKSV on the Switch does that).\n\n" +
            "Before you press Start:\n" +
            "•  The Milcery are in your boxes, not in your party. They hold nothing, or a sweet.\n" +
            (c.Sweets == SweetSource.From_the_Bag
                ? $"•  The sweets are in your Bag{(n == AlcremieForms.Count ? ": 9 of each of the seven" : "")}. The bot counts them first and names any that are missing. No sweets? Set Sweets to In the game memory in Bot settings.\n"
                : "•  You don't need any sweets: they're put on in the game's memory, and none are taken from your Bag.\n") +
            "•  Three boxes next to each other are free (the third only up to slot 3), and so is one slot in your party.\n" +
            "•  You stand outside with some room around you, on foot and not in front of anyone.\n" +
            (c.TimeOfDay == TimeChange.Over_WiFi
                ? "•  On the Switch, Synchronize Clock via Internet is on (System Settings > System > Date and Time), and your PC is in the same time zone. The clock is set right again at the end.\n"
                : "•  Your PC and Switch show the same time. The bot waits for day, night and 7 PM, which takes about a day.\n") +
            "\nThe game is saved after each form. Leave the Switch alone while it runs.",
            "Alcremie forms", Dialogs.Cancel, go) == go;
    }

    /// <summary>What must be ready before the days are skipped. False = don't start.</summary>
    internal async Task<bool> ConfirmAntiqueDen()
    {
        const string go = "Start";
        var c = EncounterBotService.Config.SWSH_AntiqueDen;
        var n = Math.Max(1, c.HowMany);
        return await Dialogs.Show(this,
            "This bot is new: it has caught two on a real Switch so far, a Sinistea and a Polteageist. Watch the first run.\n\n" +
            $"The bot catches {(n == 1 ? "one shiny Antique Sinistea" : $"{n} shiny Antique Sinistea, one after the other")}. It saves the game several times and skips thousands of days, so back up your save first (JKSV on the Switch does that).\n\n" +
            "Before you press Start:\n" +
            $"•  You stand right in front of the den at {AntiqueDens.Name(c.Den)}, off your bike. Another one of the three dens? Pick it in Bot settings. The guide shows where they are.\n" +
            "•  In the game's options, Autosave is OFF and Text Speed is Fast.\n" +
            "•  On the Switch, Synchronize Clock via Internet is ON (System Settings > System > Date and Time). The clock is set right again at the end.\n" +
            (c.UseWishingPieces ? $"•  You have some Wishing Pieces, {n} or more. A den without a beam gets one.\n" : "") +
            (c.FightAndCatch ? "•  A strong Lv. 100 Pokémon is first in your party, with four strong attacks: the bot uses all of them in turn. Dark, Ghost and Steel moves work, Normal and Fighting ones don't.\n" +
                               "•  You have plenty of good Poké Balls, and a free slot in your boxes.\n" : "") +
            "\nLeave the Switch alone while the bot runs.",
            "Shiny Antique Sinistea", Dialogs.Cancel, go) == go;
    }

    /// <summary>The same as for the Alcremie forms, for the bot on the controller board. False = don't start.</summary>
    private async Task<bool> ConfirmAlcremieBoard()
    {
        const string go = "Start";
        var c = EncounterBotService.Config.SWSH_AlcremieBoard;
        var n = Math.Clamp(c.HowManyForms, 1, AlcremieForms.Count);
        return await Dialogs.Show(this,
            $"The bot makes {(n == AlcremieForms.Count ? "all 63 forms" : n == 1 ? "the first form" : $"the first {n} forms")} of Alcremie from the Milcery in your boxes. Evolving can't be undone.\n\n" +
            "Before you press Start:\n" +
            "•  The ESP32-S3 board is plugged into this PC and into the Switch's dock, and your capture card shows the game.\n" +
            "•  The game and the Switch are in English. The Switch is docked.\n" +
            "•  On the Switch, Synchronize Clock via Internet is OFF (System Settings > System > Date and Time). The bot changes the time there and sets it right at the end.\n" +
            $"•  The Milcery are in your boxes without nicknames, and the sweets are in your Bag{(n == AlcremieForms.Count ? ": 9 of each of the seven" : "")}.\n" +
            "•  Every box has its own name. Three boxes next to each other are empty (the third only up to slot 3), and so is at least one slot in your party.\n" +
            "•  You stand outside with some room around you, on foot and not in front of anyone.\n\n" +
            "The game is saved after each group of forms. Leave the Switch alone while the bot runs.",
            "Alcremie forms (ESP32 board)", Dialogs.Cancel, go) == go;
    }

    /// <summary>What must be ready before eggs are collected. False = don't start.</summary>
    private async Task<bool> ConfirmEggBoxes(PokeRoutineType routine)
    {
        const string go = "Start";
        var c = EncounterBotService.EggSettings(routine);
        return await Dialogs.Show(this,
            "The bot only collects eggs. It hatches and releases nothing.\n\nBefore you press Start:\n" +
            "•  Your instant egg cheat is ON in EdiZon. The bot doesn't switch it on or off.\n" +
            "•  Both parents are in the Nursery, and you stand facing " + (routine == PokeRoutineType.SWSH_EggBot ? "the lady at the Route 5 Nursery, on foot.\n" : "the man outside the Nursery.\n") +
            "•  In the game's options: Text Speed Fast, Send to Boxes Automatic.\n\n" +
            (c.MaxEggs > 0 ? $"It collects {c.MaxEggs} eggs" : "It fills every free slot in your boxes with eggs") + (c.SaveTheGame ? ", saves the game" : "") + " and stops. " +
            "Leave the Switch alone while it runs.",
            "Egg boxes", Dialogs.Cancel, go) == go;
    }

    /// <summary>What must be ready before the bot goes to the picnic basket. False = don't start.</summary>
    internal async Task<bool> ConfirmPicnicEggs()
    {
        const string go = "Start";
        var c = EncounterBotService.Config.SV_Eggs;
        return await Dialogs.Show(this,
            "Back up your save first (JKSV on the Switch does that) and watch the first few minutes. " +
            (_game.Id == "sw_scarlet" ? "It filled every box on a real Switch in Scarlet." : "It filled every box on a real Switch in Scarlet, but it hasn't been tried in Violet yet.") + "\n\n" +
            "Before you press Start:\n" +
            "•  The instant egg mod for Pokémon " + _game.Title + " is on the SD card, and you restarted the game after copying it.\n" +
            "•  Two Pokémon in your party can have an egg together, such as any Pokémon and a Ditto.\n" +
            "•  In the game's options, Send to Boxes is Automatic.\n" +
            "•  You're offline and playing alone. The picnic is open, and you stand right in front of the basket, so that A opens it.\n\n" +
            (c.MaxEggs > 0 ? $"It collects {c.MaxEggs} eggs" : "It fills every free slot in your boxes with eggs") + " and stops. It hatches and releases nothing. " +
            "It doesn't save: end the picnic and save the game yourself.\n\nLeave the Switch alone while the bot runs.",
            "Picnic eggs", Dialogs.Cancel, go) == go;
    }

    /// <summary>What must be ready before the bot looks for a shiny Minior. False = don't start.</summary>
    internal async Task<bool> ConfirmMinior()
    {
        const string go = "Start";
        var every = EncounterBotService.Config.SV_Minior.EveryColour;
        var n = Math.Max(1, EncounterBotService.Config.SV_Minior.HowManyShinies);
        return await Dialogs.Show(this,
            "This bot is new and hasn't run on a real Switch yet. The picnic egg bot it's built on has (938 eggs in one run, in Scarlet). Back up your save first (JKSV on the Switch does that) and watch the first few minutes.\n\n" +
            "Before you press Start:\n" +
            "•  The instant egg mod for Pokémon " + _game.Title + " is on the SD card, and you restarted the game after copying it.\n" +
            "•  Your party is a Ditto and one or more Minior, and nothing else that can have eggs. An egg always has the core colour of its own parent, never a random one, so you choose:\n" +
            "     –  One Minior and the Ditto: every egg has that Minior's colour. This takes the fewest eggs for each colour.\n" +
            "     –  Up to five Minior with different cores and the Ditto: the eggs come in all those colours, mixed. " + (every ? "You swap less often, but it takes more eggs.\n" : "The shiny can be any of them.\n") +
            "•  The Ditto is best from a game in another language: that gives far better odds (Masuda Method).\n" +
            "•  You saved the game with that party. The bot reads the parents and your Shiny Charm from the last save to tell you your odds.\n" +
            "•  Your boxes have plenty of room: the average is 512 eggs with the Masuda Method and the Shiny Charm.\n" +
            "•  In the game's options, Send to Boxes is Automatic and Autosave is off.\n" +
            "•  You're offline and playing alone. The picnic is open, and you stand right in front of the basket, so that A opens it.\n\n" +
            (every ? "It looks which core colours you have shiny, and stops when every colour in your party is done. Then it says which Minior to put in your party next, until you have all seven. It also stops when every box is full. It hatches and releases nothing. " :
            $"It stops at {(n == 1 ? "the first shiny Minior egg" : $"{n} shiny Minior eggs")}, or when every box is full. It hatches and releases nothing. ") +
            "It doesn't save: end the picnic and save the game yourself.\n\nLeave the Switch alone while the bot runs.",
            "Shiny Minior", Dialogs.Cancel, go) == go;
    }

    private Action? _botUnsubscribe;
}

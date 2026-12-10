using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>The game page's encounter bot (Sys-EncounterBot built in): Let's Go, Sword/Shield, Brilliant Diamond/Shining Pearl.</summary>
public sealed partial class GamePage
{
    private LogView? _botLog;

    private void BuildEncounterBotHunt(Card card)
    {
        var routines = EncounterBotService.RoutinesFor(_game);
        card.Body.Children.Add(Info("Sys-EncounterBot's bots, built into ShinyForge: they read the game's memory over sys-botbase (WiFi or USB), " +
                                    "log every encounter and stop on what you set. Pick a bot, check its settings, open the game where the bot should start, then press Start."));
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
        AddSwitchTools(card);

        var settings = new FancyButton("Bot settings", Skin.GlyphSettings, Skin.Accent2);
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
        }

        start.Click += async (_, _) =>
        {
            if (EncounterBotService.IsRunning) { Say($"The bot is already running ({EncounterBotService.RunningGame?.Title})."); return; }
            if (HuntService.IsPythonHuntRunning())
            {
                await Dialogs.Info(this, "The Python hunter is running on the Switch - stop it first (sys-botbase has one controller).", "Encounter bot");
                return;
            }
            if (!await IpPrompt.EnsureSwitch(this)) return;
            var s = AppSettings.Current;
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
            start.IsEnabled = false;
            Say("Connecting to the Switch...");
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
        };
        stop.Click += (_, _) => { Say("Stopping..."); EncounterBotService.Stop(); };

        Action<string> logged = Say;
        Action<Game, PKM?, string> found = (g, pk, name) => { if (g.Id == _game.Id) OnFound(name, pk?.IsShiny ?? name.StartsWith("Shiny", StringComparison.Ordinal)); };
        Action<Game, Exception?> stopped = (g, _) => Dialogs.Ui(() => { Buttons(); if (g.Id == _game.Id) _clips.Stop(); });
        EncounterBotService.Logged += logged;
        EncounterBotService.Found += found;
        EncounterBotService.Stopped += stopped;
        _poll.Tick += (_, _) => Buttons();
        _botUnsubscribe = () =>
        {
            EncounterBotService.Logged -= logged;
            EncounterBotService.Found -= found;
            EncounterBotService.Stopped -= stopped;
        };
        Buttons();
        if (EncounterBotService.RunningGame?.Id == _game.Id) Say($"The bot is running: {EncounterBotService.Describe(EncounterBotService.RunningRoutine)}.");

        card.Body.Children.Add(Skin.Wrap(start, stop, settings, targets, ShinyClipsButton()));
        AddHuntProfileRow(card);
        card.Body.Children.Add(log);
        var logFile = EncounterBotService.Config.Folder.EncounterLogFile;
        if (!string.IsNullOrWhiteSpace(logFile)) card.Body.Children.Add(Info("Every encounter is logged to " + logFile));
    }

    private Action? _botUnsubscribe;
}

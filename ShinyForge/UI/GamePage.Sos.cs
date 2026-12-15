using Avalonia.Controls;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.UI;

/// <summary>SOS chaining on Sun / Moon / Ultra Sun / Ultra Moon (part of the 3DS hunt card).</summary>
public partial class GamePage
{
    private CancellationTokenSource? _sos;

    private Control BuildSosChain(Game3DS profile, Action<string> say)
    {
        var setup = Skin.Check("Do the Harvest set-up first (Skill Swap, then Bestow / Trick, then switch to the False Swipe Pokémon)", true);
        var orb = Skin.Check("When no helper comes, use an Adrenaline Orb instead of False Swipe (after the first, an Orb has no effect but passes the turn for free - not used up, no PP)", true);
        var pp = Skin.Check("Use a Max Elixir / Elixir on the Pokémon in battle when False Swipe or the knock-out move gets low on PP", true);
        var hp = Skin.Check("Use a Max Potion on the Pokémon in battle when its HP bar drops to half (so it never faints)", true);
        var ko = Skin.Combo(new[] { "Automatic (first move that isn't False Swipe)", "Move 1", "Move 2", "Move 3", "Move 4" }, null, 300);
        ko.SelectedIndex = 0;
        var max = Skin.Combo(new[] { "No limit (until a shiny)", "31", "50", "70", "100" }, null, 160);
        max.SelectedIndex = 0;
        var start = new FancyButton("Start SOS chain", Skin.GlyphPlay, Skin.Accent);
        var stop = new FancyButton("Stop", Skin.GlyphStop, Skin.StopRed) { IsEnabled = false };
        var help = Info("Before you press Start SOS chain:\n" +
                        "1. In the game, find and start a battle with the Pokémon you want to SOS hunt - the bot doesn't look for it, " +
                        "it chains the one you're already battling.\n" +
                        "2. Use an Adrenaline Orb on the first turn.\n" +
                        "3. Stay on the \"What will ... do?\" menu. 3DS Capture is opened for you if it isn't open (it needs the top and bottom windows).\n" +
                        "Party: slot 1 = Exeggutor or Trevenant with Harvest holding a Leppa Berry (knows Skill Swap and Bestow / Trick); " +
                        "another Pokémon with False Swipe and a move strong enough to knock out a helper in one hit. " +
                        "The bot knocks out every helper, never the caller, and stops as soon as a shiny Pokémon appears, with the game left in the battle. " +
                        $"Touch spots: {SosLayout.FilePath}");

        start.Click += async (_, _) =>
        {
            var ip = await IpPrompt.GetChecked3DS(this);
            if (ip == null) return;
            if (!Capture3DS.Available)
            {
                // the SOS bot watches the screen to know when to pick a move: open 3DS Capture for the user
                say("Opening 3DS Capture...");
                if (!await Launch3DSCapture()) { say("The SOS chain needs 3DS Capture - install it / plug in the 3DS capture board, then press Start SOS chain again."); return; }
                for (int i = 0; i < 40 && !Capture3DS.Available; i++) await Task.Delay(500);
                if (!Capture3DS.Available) { say("3DS Capture didn't show the 3DS within 20 s - check the 3DS is on and plugged in by USB, then press Start SOS chain again."); return; }
                await Task.Delay(1500);
            }
            if (Capture3DS.Bottom() == null)
            {
                say("3DS Capture shows only the top screen - turn on its bottom screen window too (the bot needs both), then press Start SOS chain again.");
                return;
            }
            var shots = Path.Combine(AppPaths.DataDir, "sos_screens");
            Directory.CreateDirectory(shots);
            // pictures before / after every tap of this run (replaced each run)
            var trace = Path.Combine(shots, "trace");
            try { if (Directory.Exists(trace)) Directory.Delete(trace, true); } catch { }
            Directory.CreateDirectory(trace);
            var o = new SosOptions
            {
                Host = ip,
                DoSetup = setup.IsChecked == true,
                UseOrb = orb.IsChecked == true,
                RestorePp = pp.IsChecked == true,
                RestoreHp = hp.IsChecked == true,
                KoMove = ko.SelectedIndex - 1,
                MaxChain = max.SelectedIndex switch { 1 => 31, 2 => 50, 3 => 70, 4 => 100, _ => int.MaxValue },
                Layout = SosLayout.Load(),
                StopRule = StopRuleFor3DS(_game),
                Bottom = Capture3DS.Bottom,
                Top = Capture3DS.Top,
                // the screens are grabbed now (19 ms) and written to disk in the background, so a picture never slows a tap
                SaveScreen = step =>
                {
                    var bottom = Capture3DS.Bottom();
                    var top = step.StartsWith("trace/") ? null : Capture3DS.Top();
                    _ = Task.Run(() =>
                    {
                        try { bottom?.SavePng(Path.Combine(shots, step + ".png")); top?.SavePng(Path.Combine(shots, step + "-top.png")); } catch { }
                    });
                },
            };
            var bot = new SosChain7(o);
            bot.Log += say;
            bot.Warning += w => HealthMonitor.Report($"SOS chain ({_game.Title})", HealthState.Warning, w);
            bot.Encounter += (pk, isStop) =>
            {
                if (!isStop) return;
                var name = SpeciesName.GetSpeciesName(pk.Species, 2);
                OnFound(name, pk.IsShiny);
                // the hunt is over: the Hunts page finishes the game's active hunt (its timer stops, the shiny is noted)
                if (HuntProfiles.OnFound(HuntProfiles.BotGroup(_game), name, pk.IsShiny) is { } hunt)
                    Dialogs.Ui(() => Status($"★ Hunt \"{hunt.Name}\" finished: shiny {name} at chain {bot.Chain} after {HuntProfiles.Format(hunt.Time)} of hunting."));
                if (AppSettings.Current.NotifyShiny)
                    NotifyService.Send((pk.IsShiny ? "✨ Shiny " : "Found ") + name + " in the SOS chain!",
                        $"{_game.Title}: {name} at chain {bot.Chain}. The bot stopped - the game is waiting in the battle.", important: true);
            };
            _sos = new CancellationTokenSource();
            var token = _sos.Token;
            start.IsEnabled = false; stop.IsEnabled = true;
            Interlocked.Increment(ref _3dsHunts);
            HuntProfiles.SetHunting(_game.Id, true, "the SOS chain bot");   // the Hunts page sees the chain (its timer runs, its encounters count)
            StartClipBuffer();   // Settings → Shiny clips: the last minute is saved when the shiny appears
            _ = Task.Run(() =>
            {
                try { bot.Connect(profile.ShinyForgeId); bot.Run(token); }
                catch (Exception ex) { say("SOS chain stopped: " + ex.Message); }
                finally
                {
                    say($"SOS chain ended at {bot.Chain} ({bot.Helpers} helper(s) seen). Log: {Path.Combine(AppPaths.DataDir, "3ds_sos_chain.csv")}");
                    bot.Close();
                    _sos = null;
                    Interlocked.Decrement(ref _3dsHunts);
                    HuntProfiles.SetHunting(_game.Id, false);
                    Dialogs.Ui(() => { start.IsEnabled = true; stop.IsEnabled = false; });
                    // stop the clip buffer a little later, so a shiny clip being saved still gets its last seconds
                    _ = Task.Delay(TimeSpan.FromSeconds(15)).ContinueWith(_ => Dialogs.Ui(() => { if (_sos == null && _hunt3ds == null) _clips.Stop(); }));
                }
            });
        };
        stop.Click += (_, _) => { _sos?.Cancel(); say("Stopping the SOS chain..."); };
        return Skin.Column(4, Skin.Section("SOS chaining (Harvest + Leppa)", 14), help, setup, orb, pp, hp,
            Skin.Row(Skin.T("Knock out helpers with", 13, Skin.Text, wrap: false), ko),
            Skin.Row(Skin.T("Stop at chain", 13, Skin.Text, wrap: false), max),
            Skin.Wrap(start, stop));
    }
}

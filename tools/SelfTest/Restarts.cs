using System.Collections.Concurrent;
using System.Diagnostics;
using PKHeX.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

/// <summary>
/// The Sword / Shield, Brilliant Diamond / Shining Pearl and Let's Go bots that restart the game, on the den test's made-up Shield and ten times as fast: nothing may be sent while the
/// game starts (that can crash a Switch with a cheat file), whatever the Switch asks before it starts it.
/// </summary>
static partial class AntiqueDenTest
{
    /// <summary>Just restarts.</summary>
    private sealed class Restarter : PokeRoutineExecutor8
    {
        private readonly PokeBotHubConfig _c;
        private readonly int _times;
        public readonly List<double> Took = new();
        public Restarter(PokeBotState cfg, PokeBotHubConfig c, int times) : base(cfg) => (_c, _times) = (c, times);
        public override async Task MainLoop(CancellationToken token)
        {
            for (var i = 0; i < _times; i++)
            {
                await CloseGame(_c, token).ConfigureAwait(false);
                var t = Stopwatch.StartNew();
                await StartGame(_c, token).ConfigureAwait(false);
                Took.Add(t.Elapsed.TotalSeconds / EggInput.Speed);
            }
        }
        public override Task HardStop() => Task.CompletedTask;
    }

    /// <summary>The same with the Brilliant Diamond / Shining Pearl bot's restarts: to the title screen (as its RNG bot does), then into the game.</summary>
    private sealed class DiamondRestarter : PokeRoutineExecutor8BS
    {
        private readonly PokeBotHubConfig _c;
        private readonly bool _field;
        private readonly int _times;
        public DiamondRestarter(PokeBotState cfg, PokeBotHubConfig c, bool field, int times) : base(cfg) => (_c, _field, _times) = (c, field, times);
        public override async Task MainLoop(CancellationToken token)
        {
            for (var i = 0; i < _times; i++)
            {
                await ReOpenGame(_field, _c, token).ConfigureAwait(false);
                if (!_field) await ResumeStart(_c, token).ConfigureAwait(false);
            }
        }
        public override Task HardStop() => DetachController(CancellationToken.None);
    }

    public static void Restarts(Action<bool, string> check)
    {
        // RESTART_SPEED=1: at the real speed (takes minutes)
        var (speed, fast) = (EggInput.Speed, Environment.GetEnvironmentVariable("RESTART_SPEED") == "1" ? 1.0 : 0.1);
        EggInput.Speed = fast;
        ushort id = 42000;
        var results = new ConcurrentQueue<(bool, string)>();
        var work = new List<Task>();
        void Case(string name, int loads, Action<Sim, PokeBotHubConfig> prepare, Func<PokeBotState, PokeBotHub<PK8>, PokeRoutineExecutorBase> make, bool stopWhileStarting = false,
                  Func<PokeRoutineExecutorBase, bool>? also = null, string expect = "")
        {
            var tid = id++;
            work.Add(Task.Run(async () =>
            {
                using var sim = new Sim(tid) { NoDen = true, TitleScreen = 1 };
                var c = new PokeBotHubConfig { ScreenDetection = ScreenDetectionMode.ConsoleLanguageSpecific, ConsoleLanguage = ConsoleLanguageParameter.English };
                c.Folder.EncounterLogFile = "";
                c.StopConditions.ShinyTarget = TargetShinyType.AnyShiny;
                prepare(sim, c);
                sim.Saved = sim.G.Copy();
                var lines = new List<string>();
                using var session = new SysBotSession("127.0.0.1", sim.Port);
                var bot = make(new PokeBotState(new BotConnection(session, "Switch"), PokeRoutineType.SWSH_EncounterBot, l => { lock (lines) lines.Add(l); }), new PokeBotHub<PK8>(c));
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(fast < 1 ? 50 : 300));
                var error = "";
                var run = bot.RunAsync(stop.Token);
                if (stopWhileStarting) while (sim.State.Name != "Loading" && !run.IsCompleted) await Task.Delay(20);
                else while (sim.Loads < loads && !run.IsCompleted) await Task.Delay(50);
                if (stopWhileStarting && sim.State.Name != "Loading") sim.Bad.Add("never got to the start");
                if (!stopWhileStarting && loads > 0) await Task.Delay(bot is Restarter or DiamondRestarter ? 0 : 1500);
                if (bot is not (Restarter or DiamondRestarter) || stopWhileStarting) stop.Cancel();
                try { await run; } catch (OperationCanceledException) { } catch (Exception e) { error = e.Message; }
                await Task.Delay(300);
                var ok = sim.Bad.Count == 0 && (expect == "" ? error == "" : error.Contains(expect)) && sim.Loads == loads && (also == null || also(bot));
                var times = bot is Restarter r ? ", starting took " + string.Join(", ", r.Took.Select(t => t.ToString("0"))) + " s" : "";
                results.Enqueue((ok, $"{name}: {sim.Loads} restarts{times}{(error != "" ? $" [{error}]" : "")}{(sim.Bad.Count > 0 ? " WRONG: " + string.Join(", ", sim.Bad.Distinct()) : "")}"));
                if (!ok) Console.WriteLine($"   --- {name}, at {sim.State.Name}\n   " + string.Join("\n   ", lines.TakeLast(15)));
            }));
        }
        Func<PokeBotState, PokeBotHub<PK8>, PokeRoutineExecutor8> Just(int times) => (s, h) => new Restarter(s, h.Config, times);
        // the real bots, until they have restarted the game often enough
        Case("Encounter bot, soft resets", 3, (s, c) => { s.Wild = s.Mon(144, 1, false); c.SWSH_Encounter.EncounteringType = EncounterMode.StrongSpawn; }, (s, h) => new EncounterBotReset(s, h));
        Case("Encounter bot, Keldeo", 2, (_, _) => { }, (s, h) => new EncounterBotKeldeo(s, h));
        Case("Encounter bot, fossils", 2, (s, _) => s.Treasures = new[] { 1105, 1106, 1107, 1108 }.SelectMany(i => BitConverter.GetBytes((uint)i | 5u << 15)).Concat(new byte[64]).ToArray(), (s, h) => new EncounterBotFossil(s, h));
        // what a Switch can ask first
        Case("asks for the user", 3, (_, _) => { }, Just(3), also: b => ((Restarter)b).Took[2] < ((Restarter)b).Took[0] - 7);
        Case("starts right away", 3, (s, _) => s.AsksUser = false, Just(3));
        Case("DLC can't be used", 3, (s, _) => s.AsksDlc = true, Just(3));
        Case("an update waits, user", 2, (s, c) => (s.AsksUpdate, c.Timings.AvoidSystemUpdate) = (true, true), Just(2));
        Case("an update waits, no user", 3, (s, c) => (s.AsksUpdate, s.AsksUser, c.Timings.AvoidSystemUpdate) = (true, false, true), Just(3));
        Case("avoids updates, none waits, no user", 3, (s, c) => (s.AsksUser, c.Timings.AvoidSystemUpdate) = (false, true), Just(3));
        // the real Let's Go bot
        PokeRoutineExecutorBase Pika(PokeBotState s, PokeBotHub<PK8> h) { h.Config.LGPE_Encounter.EncounteringType = LetsGoMode.Stationary; return new EncounterBot7B(s, h); }
        void Lg(Sim s) => (s.Pikachu, s.TitleScreen) = (true, 2);
        Case("Let's Go: asks for the user", 3, (s, _) => Lg(s), Pika);
        Case("Let's Go: starts right away", 3, (s, _) => { Lg(s); s.AsksUser = false; }, Pika);
        Case("Let's Go: an update waits", 2, (s, c) => { Lg(s); (s.AsksUpdate, c.Timings.AvoidSystemUpdate) = (true, true); }, Pika);
        Case("Let's Go: an error message while starting", 2, (s, _) => { Lg(s); s.Crashes = 1; }, Pika);
        Case("Let's Go: stopped while the game starts", 0, (s, _) => Lg(s), Pika, stopWhileStarting: true);
        Case("an error message while starting", 2, (s, _) => s.Crashes = 1, Just(2));
        Case("an error message every time", 0, (s, _) => s.Crashes = 99, Just(1), expect: "keeps closing");
        Case("the first two A's get lost", 3, (s, _) => (s.AsksUser, s.LoseLaunch) = (false, 2), Just(3));
        void Bd(Sim s) => (s.Diamond, s.TitleScreen) = (true, 1);
        Case("Diamond: asks for the user", 3, (s, _) => Bd(s), (s, h) => new DiamondRestarter(s, h.Config, true, 3));
        Case("Diamond: starts right away", 3, (s, _) => { Bd(s); s.AsksUser = false; }, (s, h) => new DiamondRestarter(s, h.Config, true, 3));
        Case("Diamond: to the title screen, then on", 3, (s, _) => Bd(s), (s, h) => new DiamondRestarter(s, h.Config, false, 3));
        Case("Diamond: to the title screen, no user", 3, (s, _) => { Bd(s); s.AsksUser = false; }, (s, h) => new DiamondRestarter(s, h.Config, false, 3));
        Case("Diamond: an update waits", 2, (s, c) => { Bd(s); (s.AsksUpdate, c.Timings.AvoidSystemUpdate) = (true, true); }, (s, h) => new DiamondRestarter(s, h.Config, true, 2));
        Case("Diamond: an error message while starting", 1, (s, _) => { Bd(s); s.AsksUser = false; s.Crashes = 1; }, (s, h) => new DiamondRestarter(s, h.Config, true, 1));
        Case("Diamond: the same after the title screen", 1, (s, _) => { Bd(s); s.Crashes = 1; }, (s, h) => new DiamondRestarter(s, h.Config, false, 1));
        Case("Diamond: stopped while the game starts", 0, (s, _) => Bd(s), (s, h) => new DiamondRestarter(s, h.Config, true, 9), stopWhileStarting: true);
        Case("stopped while the game starts", 0, (_, _) => { }, (s, h) => { h.Config.SWSH_Encounter.EncounteringType = EncounterMode.StrongSpawn; return new EncounterBotReset(s, h); }, stopWhileStarting: true);
        var t = Stopwatch.StartNew();
        Task.WaitAll(work.ToArray());
        EggInput.Speed = speed;
        foreach (var (ok, what) in results.OrderBy(r => r.Item2)) check(ok, what);
        check(results.Count == work.Count, $"all {work.Count} cases ended ({t.Elapsed.TotalSeconds:0} s)");
    }
}

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

/// <summary>The picnic egg bot against a made-up Switch: Scarlet or Violet 4.0.0's boxes in memory and a basket the instant egg mod fills.</summary>
static class PicnicEggTest
{
    /// <summary>PICNIC_PART=1..4 runs one part, so the parts can run at the same time; each plays as a trainer of its own.</summary>
    private static readonly int Part = int.TryParse(Environment.GetEnvironmentVariable("PICNIC_PART"), out var n) ? n : 0;
    private static ushort Tid => (ushort)(23456 + Part);
    private static bool Runs(int part) => Part == 0 || Part == part;
    // parts that run at the same time share one settings file
    private static void Shared(Action a) { for (var i = 0; ; i++) try { a(); return; } catch (IOException) when (Part > 0 && i < 40) { Thread.Sleep(25 + 13 * Part); } }
    private const ulong O = 0x2100000000, Boxes = O + 0x100000;
    private const int Stride = 0x158;

    private sealed class Sim : IDisposable
    {
        public readonly PKM?[] Slot = new PKM?[960];
        public readonly List<string> Bad = new();
        public readonly int Port;
        public string Version = "4.0.0";
        public bool Mod = true, Violet;
        /// <summary>Eggs that go to the party, where the bot can't see them; the box the game fills first; every so many presses one gets lost.</summary>
        public int PartyRoom, OpenBox, LoseEvery, DropAfter = -1, ShinyEvery = 9;
        public int Given, Opened, MaxPeek;
        private int _basket, _text, _presses;
        private bool _open;
        private readonly Stopwatch _closed = Stopwatch.StartNew();
        private readonly Random _r = new(3);
        private readonly TcpListener _l = new(IPAddress.Loopback, 0);
        private readonly ConcurrentBag<TcpClient> _clients = new();
        private readonly object _lock = new();
        private readonly SAV9SV _sav = new() { OT = "Tester", Language = 2, TID16 = Tid, SID16 = 54321 };

        public Sim()
        {
            _l.Start();
            Port = ((IPEndPoint)_l.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient c;
                    try { c = await _l.AcceptTcpClientAsync(); } catch { return; }
                    c.NoDelay = true;
                    _clients.Add(c);
                    _ = Task.Run(() => Serve(c));
                }
            });
        }

        public void Dispose() { _l.Stop(); Drop(); }
        private void Drop() { foreach (var c in _clients) try { c.Client.LingerState = new(true, 0); c.Close(); } catch { } _clients.Clear(); }

        public PKM Make(bool egg, bool shiny = false)
        {
            var p = new PK9 { Species = egg ? (ushort)Species.Fidough : (ushort)Species.Pikachu, TID16 = Tid, SID16 = 54321, EncryptionConstant = (uint)_r.NextInt64(1, uint.MaxValue) };
            do p.PID = (uint)_r.NextInt64(1, uint.MaxValue); while (p.IsShiny);
            if (shiny) CommonEdits.SetShiny(p);
            p.CurrentLevel = 1;
            p.OriginalTrainerName = "Tester";
            p.IsEgg = egg;
            p.RefreshChecksum();
            return p;
        }

        private void Press(string b)
        {
            if (b is not ("A" or "B")) Bad.Add("pressed " + b);
            if (LoseEvery > 0 && ++_presses % LoseEvery == 0) return;
            if (!_open)
            {
                if (b != "A") return;
                // the basket only fills while it's closed
                if (Mod && _closed.Elapsed.TotalMilliseconds > 900 * EggInput.Speed) _basket = 10;
                (_open, _text) = (true, 2);
                Opened++;
                return;
            }
            if (--_text > 0) return;
            if (b == "A" && _basket > 0) { _basket--; Give(); _text = 2; return; }
            _open = false;
            _closed.Restart();
        }

        private void Give()
        {
            if (PartyRoom > 0) { PartyRoom--; return; }
            for (var i = 0; i < 960; i++)
            {
                var at = (OpenBox * 30 + i) % 960;
                if (Slot[at] != null) continue;
                Slot[at] = Make(true, ++Given % ShinyEvery == 0);
                if (Given == DropAfter) _ = Task.Run(Drop);
                return;
            }
            Bad.Add("took an egg with full boxes");
        }

        private static void Show(ulong a, byte[] b, ulong at, byte[] d)
        {
            for (var i = 0; i < b.Length; i++) if (a + (ulong)i >= at && a + (ulong)i < at + (ulong)d.Length) d[a + (ulong)i - at] = b[i];
        }

        private byte[] Absolute(ulong at, int n)
        {
            MaxPeek = Math.Max(MaxPeek, n);
            var d = new byte[n];
            void Ptr(ulong a, ulong to) => Show(a, BitConverter.GetBytes(to), at, d);
            Ptr(O + 0xD8, O + 0x1000); Ptr(O + 0x1008, O + 0x2000); Ptr(O + 0x20B8, O + 0x3000);
            Ptr(O + 0x3030, O + 0x4000); Ptr(O + 0x49D0, Boxes);
            Ptr(O + 0x3000, O + 0x5000);
            Show(O + 0x5040, _sav.MyStatus.Data.ToArray(), at, d);
            if (at >= Boxes)
                for (var i = (int)(at - Boxes) / Stride; i < 960 && Boxes + (ulong)(i * Stride) < at + (ulong)n; i++)
                {
                    var b = new byte[(Slot[i] ?? new PK9()).SIZE_PARTY];
                    (Slot[i] ?? new PK9()).WriteEncryptedDataParty(b);
                    Show(Boxes + (ulong)(i * Stride), b[..0x148], at, d);
                }
            return d;
        }

        private byte[] Main(ulong at, int n)
        {
            var d = new byte[n];
            Show(0x47350D8, BitConverter.GetBytes(O), at, d);
            return d;
        }

        private void Serve(TcpClient c)
        {
            try
            {
                using var st = c.GetStream();
                using var r = new StreamReader(st);
                void W(string s) { var b = Encoding.ASCII.GetBytes(s + "\n"); st.Write(b, 0, b.Length); }
                static ulong Hex(string s) => Convert.ToUInt64(s[2..], 16);
                while (r.ReadLine() is { } line)
                {
                    var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length == 0) continue;
                    lock (_lock)
                        switch (p[0])
                        {
                            case "getTitleID": W(Violet ? "01008F6008C5E000" : "0100A3D008C5C000"); break;
                            case "getVersion": W("2.5"); break;
                            case "game": W(Version); break;
                            case "press" or "click": Press(p[1]); break;
                            case "release" or "detachController" or "configure": break;
                            case "peekMain": W(Convert.ToHexString(Main(Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekAbsolute": W(Convert.ToHexString(Absolute(Hex(p[1]), int.Parse(p[2])))); break;
                            case "setStick" when p[2] == "0" && p[3] == "0": break;     // let go of
                            default: Bad.Add(line); break;      // a write, a stick, raw pixels...
                        }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        }
    }

    public static void Run(Action<bool, string> check)
    {
        var s = AppSettings.Current;
        var c = EncounterBotService.Config;
        var (notify, was, speed) = (s.NotifyShiny, c.SV_Eggs, EggInput.Speed);
        s.NotifyShiny = false;
        s.SwitchConnection = "WiFi";
        EggInput.Speed = 0.05;
        var scarlet = GameCatalog.All.First(g => g.Id == "sw_scarlet");
        var violet = GameCatalog.All.First(g => g.Id == "sw_violet");
        var lines = new ConcurrentQueue<string>();
        void Logged(string l) { lines.Enqueue(l); Console.WriteLine("   bot: " + l); }
        Exception? failure = null;
        void Stopped(Game g, Exception? e) => failure = e;
        EncounterBotService.Logged += Logged;
        EncounterBotService.Stopped += Stopped;
        void Forget() { if (Directory.Exists(EggSession.Folder)) foreach (var f in Directory.GetFiles(EggSession.Folder, $"*-{Tid}54321.json")) File.Delete(f); }

        Exception? Go(Sim sim, int max, Func<bool>? stopWhen = null)
        {
            lines.Clear();
            failure = null;
            c.SV_Eggs = new PicnicEggSettings { MaxEggs = max };
            try { Shared(() => EncounterBotService.Start(sim.Violet ? violet : scarlet, PokeRoutineType.SV_EggBot, "127.0.0.1", sim.Port)); }
            catch (Exception e) { return e; }
            var t = Stopwatch.StartNew();
            while (EncounterBotService.IsRunning && t.Elapsed.TotalSeconds < 50 && stopWhen?.Invoke() != true) Thread.Sleep(5);
            if (EncounterBotService.IsRunning) { EncounterBotService.Stop(wait: true); if (stopWhen == null) return new TimeoutException("test timeout"); }
            return failure;
        }

        void Finished(string name, Sim sim, PKM?[] own, Exception? e, int eggs)
        {
            check(e == null && lines.Any(l => l.StartsWith($"Finished: {eggs} eggs collected")), $"{name}: finishes with {eggs} eggs ({e?.Message ?? lines.LastOrDefault(l => l.StartsWith("Finished"))})");
            check(own.Select((p, i) => p == null || sim.Slot[i] == p).All(x => x), $"{name}: the user's own Pokémon are where they were");
            check(sim.Bad.Count == 0 && sim.MaxPeek <= 0x4000, $"{name}: only A and B, nothing written, no read over 0x4000 bytes (largest 0x{sim.MaxPeek:X}) {string.Join(", ", sim.Bad.Distinct())}");
        }

        try
        {
            check(EncounterBotService.RoutinesFor(scarlet).Single().Type == PokeRoutineType.SV_EggBot && EncounterBotService.RoutinesFor(violet).Count == 1
                  && EncounterBotService.RoutinesFor(GameCatalog.All.First(g => g.Id == "sw_za")).Count == 0, "Scarlet and Violet have the picnic egg bot, Z-A doesn't");

            // Violet: a number of eggs over several baskets, stopped in between, eggs that land in another box and in the party
            Forget();
            if (Runs(1)) using (var sim = new Sim { Violet = true, OpenBox = 7, PartyRoom = 4, LoseEvery = 13 })
            {
                for (var i = 0; i < 40; i++) sim.Slot[i] = sim.Make(false);
                sim.Slot[41] = sim.Make(true);          // the user's own egg isn't counted
                sim.Slot[7 * 30 + 3] = sim.Make(false, true);
                var own = sim.Slot.ToArray();
                Go(sim, 35, () => sim.Given >= 12);
                var e = Go(sim, 35);
                check(lines.Any(l => l.StartsWith("Going on collecting")), "Violet: goes on after a stop");
                Finished("Violet, 35 eggs", sim, own, e, 35);
                check(sim.Given == 35 && sim.Opened >= 4, $"Violet: took no more than asked ({sim.Given}), from {sim.Opened} baskets");
                check(lines.Any(l => l.Contains("of them shiny")) && lines.Any(l => l.StartsWith("A SHINY egg: Fidough in box 8")), "Violet: shiny eggs are named with their place");
                own = sim.Slot.ToArray();
                Finished("Violet, a new run after that", sim, own, Go(sim, 5), 5);
            }

            // Scarlet: empty boxes and a dropped connection
            Forget();
            if (Runs(2)) using (var sim = new Sim { DropAfter = 14 })
            {
                var e = Go(sim, 25);
                check(lines.Any(l => l.StartsWith("Reconnected")), "Scarlet: goes on after a dropped connection");
                Finished("Scarlet, from empty boxes", sim, new PKM?[960], e, 25);
            }

            // Scarlet: until every box is full
            Forget();
            if (Runs(3)) using (var sim = new Sim())
            {
                for (var i = 0; i < 960; i++) if (i is < 100 or > 112 and not 959) sim.Slot[i] = sim.Make(false);
                var own = sim.Slot.ToArray();
                Finished("Scarlet, all boxes", sim, own, Go(sim, 0), 14);
                check(sim.Slot.All(p => p != null), "Scarlet: every slot is taken");
                check(Go(sim, 0) is EggStopException f && f.Message.StartsWith("Every box is full already"), "Scarlet: full boxes are noticed");
            }

            // no mod, and another update
            Forget();
            if (Runs(4)) using (var sim = new Sim { Mod = false })
                check(Go(sim, 5) is EggStopException e && e.Message.StartsWith("No egg came in"), "a game without the mod is noticed");
            if (Runs(4)) using (var sim = new Sim { Version = "3.0.1" })
                check(Go(sim, 5) is InvalidOperationException e && e.Message.Contains("4.0.0") && sim.Opened == 0, "another game update is refused, nothing pressed");
        }
        finally
        {
            Forget();
            EggInput.Speed = speed;
            EncounterBotService.Logged -= Logged;
            EncounterBotService.Stopped -= Stopped;
            (c.SV_Eggs, s.NotifyShiny) = (was, notify);
            Shared(EncounterBotService.Save);
        }
    }
}

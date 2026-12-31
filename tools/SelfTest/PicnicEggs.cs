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
    /// <summary>PICNIC_PART=1..6 runs one part, so the parts can run at the same time; each plays as a trainer of its own.</summary>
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
        public int PartyRoom, OpenBox, LoseEvery, DropAfter = -1, ShinyEvery = 9, ShinyAt;
        public int Given, Opened, MaxPeek;
        /// <summary>Minior eggs: one core colour, some of them other species; the party and Bag of the last save (null = not there).</summary>
        public bool Miniors, Charm;
        public int OtherEvery;
        public byte[] Cores = [4];      // blue
        public PKM[]? Party;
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

        public static PK9 Parent(Species species, LanguageID language, byte form = 0)
        {
            var p = new PK9 { Species = (ushort)species, Form = form, Language = (int)language, EncryptionConstant = 77u + (uint)species + form, PID = 99, OriginalTrainerName = "Tester" };
            p.RefreshChecksum();
            return p;
        }

        /// <summary>The save data the game keeps in memory: a sorted list of blocks, each encrypted with its key.</summary>
        private void ShowSave(ulong at, byte[] d)
        {
            if (Party == null) return;
            void Ptr(ulong a, ulong to) => Show(a, BitConverter.GetBytes(to), at, d);
            Ptr(O + 0x1000, O + 0x6000); Ptr(O + 0x6000, O + 0x7000); Ptr(O + 0x7030, O + 0x8000);
            Ptr(O + 0x8008, O + 0x9000); Ptr(O + 0x8010, O + 0x9000 + 2 * 48);
            var bag = new byte[0xBB80];
            if (Charm) (bag[632 * 16], bag[632 * 16 + 4]) = (4, 1);
            var party = new byte[0x814];
            for (var i = 0; i < Party.Length; i++)
            {
                var b = new byte[Party[i].SIZE_PARTY];
                Party[i].WriteEncryptedDataParty(b);
                b.CopyTo(party, i * Stride);
            }
            party[6 * Stride] = (byte)Party.Length;
            Block(0, 0x21C9BD44, bag, O + 0x20000);
            Block(1, 0x3AA1A9AD, party, O + 0x10000);
            void Block(int n, uint key, byte[] data, ulong where)
            {
                Show(O + 0x9000 + (ulong)(n * 48), BitConverter.GetBytes(key), at, d);
                Ptr(O + 0x9008 + (ulong)(n * 48), where);
                byte[] all = [4, .. BitConverter.GetBytes(data.Length), .. data];
                var rng = new SCXorShift32(key);
                for (var i = 0; i < all.Length; i++) all[i] ^= (byte)rng.Next();
                Show(where, all, at, d);
            }
        }

        public PKM Make(bool egg, bool shiny = false)
        {
            var p = new PK9 { Species = egg ? (ushort)Species.Fidough : (ushort)Species.Pikachu, TID16 = Tid, SID16 = 54321, EncryptionConstant = (uint)_r.NextInt64(1, uint.MaxValue) };
            if (egg && Miniors && !(OtherEvery > 0 && Given % OtherEvery == 0)) (p.Species, p.Form) = ((ushort)Species.Minior, (byte)(7 + Cores[Given % Cores.Length]));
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
                Slot[at] = Make(true, ++Given % ShinyEvery == 0 || Given == ShinyAt);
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
            ShowSave(at, d);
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
        var (notify, was, wasMinior, speed) = (s.NotifyShiny, c.SV_Eggs, c.SV_Minior, EggInput.Speed);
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
        void Forget() { if (Directory.Exists(EggSession.Folder)) foreach (var f in Directory.GetFiles(EggSession.Folder, $"*-{Tid}54321*.json")) File.Delete(f); }

        MiniorSettings? every = null;
        Exception? Go(Sim sim, int max, Func<bool>? stopWhen = null, PokeRoutineType bot = PokeRoutineType.SV_EggBot)
        {
            lines.Clear();
            failure = null;
            if (bot == PokeRoutineType.SV_MiniorBot) c.SV_Minior = every ?? new MiniorSettings { HowManyShinies = max };
            else c.SV_Eggs = new PicnicEggSettings { MaxEggs = max };
            try { Shared(() => EncounterBotService.Start(sim.Violet ? violet : scarlet, bot, "127.0.0.1", sim.Port)); }
            catch (Exception e) { return e; }
            var t = Stopwatch.StartNew();
            while (EncounterBotService.IsRunning && t.Elapsed.TotalSeconds < 50 && stopWhen?.Invoke() != true) Thread.Sleep(5);
            if (EncounterBotService.IsRunning) { EncounterBotService.Stop(wait: true); if (stopWhen == null) return new TimeoutException("test timeout"); }
            return failure;
        }

        void Minior()
        {
            const PokeRoutineType bot = PokeRoutineType.SV_MiniorBot;
            var finds = new ConcurrentQueue<PKM?>();
            var kept = new ConcurrentQueue<PKM>();
            void Found(Game g, PKM? p, string name) => finds.Enqueue(p);
            void Kept(Game g, PKM p) => kept.Enqueue(p);
            bool Said(string part) => lines.Any(l => l.Contains(part));
            void Clean(string name, Sim sim) => check(sim.Bad.Count == 0 && sim.MaxPeek <= 0x4000, $"{name}: only A and B, nothing written, no big reads {string.Join(", ", sim.Bad.Distinct())}");
            EncounterBotService.Found += Found;
            EncounterBotService.Kept += Kept;
            try
            {
                check(MiniorBotSV.Rolls(true, true) == 8 && MiniorBotSV.Rolls(false, true) == 6 && MiniorBotSV.Rolls(true, false) == 3 && MiniorBotSV.Rolls(false, false) == 1
                      && Math.Abs(MiniorBotSV.Chance(8, 512) - 0.632) < 0.002, "Minior: the odds");
                PKM[] good = [Sim.Parent(Species.Minior, LanguageID.English, 4), Sim.Parent(Species.Ditto, LanguageID.Japanese)];

                if (Runs(5)) OneColour();
                if (Runs(6)) EveryColour();

                void OneColour()
                {
                // Masuda Method and Shiny Charm; a shiny of another species doesn't stop it; the connection drops on the way
                Forget();
                using (var sim = new Sim { Miniors = true, Charm = true, Party = good, OtherEvery = 7, ShinyEvery = 21, OpenBox = 3, DropAfter = 9 })
                {
                    for (var i = 0; i < 40; i++) sim.Slot[i] = sim.Make(false);
                    sim.Slot[95] = sim.Make(false, true);
                    var own = sim.Slot.ToArray();
                    sim.ShinyAt = 50;
                    var e = Go(sim, 1, null, bot);
                    check(e == null && finds.Count == 1 && finds.First() is { Species: (ushort)Species.Minior, Form: 11, IsShiny: true, IsEgg: true }, $"Minior: stops at the shiny one, announced once ({finds.Count}) {e?.Message}");
                    check(sim.Given == 50 && Said("A SHINY egg: Fidough"), $"Minior: goes on after a shiny of another species, takes nothing after the find ({sim.Given})");
                    check(Said("Blue core and Ditto") && Said("Masuda Method), and you have the Shiny Charm: about 1 in 512"), "Minior: parents, core and odds from the save data");
                    check(Said("The first Minior egg has a Blue core"), "Minior: the first egg's core is named");
                    var at = Array.FindIndex(sim.Slot, p => p is { IsEgg: true, IsShiny: true, Species: (ushort)Species.Minior });
                    check(Said($"A SHINY Minior egg: Blue core, in box {at / 30 + 1}, slot {at % 30 + 1}."), "Minior: the right box and slot are named");
                    check(own.Select((p, i) => p == null || sim.Slot[i] == p).All(x => x), "Minior: the user's own Pokémon are where they were");
                    Clean("Minior", sim);
                    // the next hunt doesn't stop at the old find
                    (finds, sim.ShinyAt) = (new(), sim.Given + 12);
                    e = Go(sim, 1, null, bot);
                    check(e == null && finds.Count == 1 && sim.Given == sim.ShinyAt, "Minior: the next hunt looks for a new one");
                }

                // two shinies with a stop between them; same language, no charm
                Forget();
                (finds, kept) = (new(), new());
                using (var sim = new Sim { Violet = true, Miniors = true, Party = [Sim.Parent(Species.Minior, LanguageID.English, 7), Sim.Parent(Species.Ditto, LanguageID.English), Sim.Parent(Species.Pikachu, LanguageID.English)], ShinyEvery = 15 })
                {
                    Go(sim, 2, () => sim.Given >= 20, bot);
                    check(Said("no Masuda Method") && Said("no Shiny Charm in your Bag: about 1 in 4096") && Said("Other Pokémon in your party"), "Minior: worse odds and another parent are pointed out");
                    check(kept.Count == 1 && finds.IsEmpty, "Minior: the first of two is kept, and it goes on");
                    var e = Go(sim, 2, null, bot);
                    check(e == null && finds.Count == 1 && kept.Count == 1 && sim.Given == 30, $"Minior: after a stop the first one still counts ({sim.Given} eggs)");
                    Clean("Minior, two", sim);
                }

                // full boxes without a shiny, then an emptied game
                Forget();
                finds = new();
                using (var sim = new Sim { Miniors = true, ShinyEvery = 100000 })
                {
                    for (var i = 0; i < 945; i++) sim.Slot[i] = sim.Make(false);
                    var e = Go(sim, 1, null, bot);
                    check(e == null && finds.IsEmpty && Said("Every box is full: 15 eggs, and no shiny Minior yet") && Said("odds aren't known"), $"Minior: full boxes, and an unreadable party isn't in the way {e?.Message}");
                    for (var i = 945; i < 960; i++) sim.Slot[i] = null;
                    sim.ShinyEvery = 3;
                    sim.Given = 0;
                    check(Go(sim, 1, null, bot) == null && finds.Count == 1 && Said("after 3 eggs"), "Minior: the game closed without saving starts afresh");
                }


                // the wrong parents
                Forget();
                using (var sim = new Sim { Party = [Sim.Parent(Species.Fidough, LanguageID.English), Sim.Parent(Species.Ditto, LanguageID.Japanese)] })
                    check(Go(sim, 1, null, bot) is EggStopException e && e.Message.Contains("none is a Minior") && Said("there was no Minior in your party") && sim.Given == 10, $"Minior: wrong parents are noticed after {sim.Given} eggs");
                }

                void EveryColour()
                {
                // every colour: what's in the boxes, in the party and ticked counts; one colour a round
                Forget();
                (finds, kept) = (new(), new());
                every = new MiniorSettings { EveryColour = true, ShinyElsewhere = new MiniorColours { Violet = true } };
                using (var sim = new Sim { Miniors = true, Charm = true, Party = good, ShinyEvery = 12 })
                {
                    PK9 Mon(byte core, bool shiny) { var p = Sim.Parent(Species.Minior, LanguageID.English, core); if (shiny) CommonEdits.SetShiny(p); p.RefreshChecksum(); return p; }
                    (sim.Slot[40], sim.Slot[41], sim.Slot[65]) = (Mon(0, true), Mon(8, true), Mon(2, false));       // red (shell on), orange; a plain yellow, green and indigo
                    (sim.Slot[66], sim.Slot[67]) = (Mon(10, false), Mon(5, false));
                    var e = Go(sim, 0, null, bot);
                    check(e == null && Said("you have 3 of 7 shiny (Red, Orange, Violet). Missing: Yellow, Green, Blue, Indigo."), $"Every colour: knows what the user has {e?.Message}");
                    check(finds.Count == 1 && sim.Given == 12 && Said("That's 4 of 7 colours; missing: Yellow, Green, Indigo."), "Every colour: stops once the party's colour is done");
                    check(Said("put your Yellow Minior from box 3, slot 6 in your party") && Said("or the shiny is lost") && Said("hunt several colours at once: Green (box 3, slot 7), Indigo (box 3, slot 8)."), "Every colour: says which Minior is next, where it is, and which can go in with it");
                    check(Said("never a random one") && Said("a Ditto and up to five Minior"), "Every colour: says that eggs have their parent's colour, and both ways to fill the party");

                    // the same party again: nothing more to get from it
                    finds = new();
                    e = Go(sim, 0, null, bot);
                    check(e == null && finds.IsEmpty && sim.Given <= 14 && Said("you have its colour shiny already"), $"Every colour: a finished colour isn't hunted again ({sim.Given - 12} eggs)");

                    // swapped without saving: the party still reads blue, the eggs are yellow
                    sim.Cores = [2];
                    var from = sim.Given;
                    e = Go(sim, 0, null, bot);
                    check(e == null && finds.Count == 1 && finds.First()!.Form == 9 && Said("That's 5 of 7"), "Every colour: the eggs decide, not an old party");

                    // two colours in one party; a second shiny of one of them doesn't end it
                    (finds, kept) = (new(), new());
                    sim.Party = [Mon(3, false), Mon(5, false), good[1]];
                    sim.Cores = [5, .. Enumerable.Repeat((byte)3, 29)];       // every third shiny is indigo
                    sim.Given = 0;
                    sim.ShinyEvery = 10;
                    e = Go(sim, 0, null, bot);
                    var all = sim.Slot.Where(p => p is { Species: (ushort)Species.Minior, IsShiny: true }).Select(p => p!.Form % 7).ToList();
                    check(e == null && finds.Count == 1 && all.Distinct().Count() == 6 && Said("a shiny Minior of every core colour"), $"Every colour: ends with all seven ({string.Join(",", all.Order())} and Violet elsewhere) {e?.Message}");
                    check(Said("Your party has 2 core colours (Green, Indigo)") && Said("fewer swaps, but more eggs"), "Every colour: several Minior are fine, with what that costs");
                    check(kept.Count >= 1 && Said("You have that colour already"), $"Every colour: extra shinies are kept, and it goes on ({kept.Count})");
                    from = sim.Given;
                    check(Go(sim, 0, null, bot) == null && sim.Given == from && Said("a shiny Minior of every core colour"), "Every colour: with all seven it takes no egg");
                    Clean("Every colour", sim);
                }

                // the party can't be read: the eggs alone show the colours; boxes that fill up on the way
                Forget();
                finds = new();
                every = new MiniorSettings { EveryColour = true };
                using (var sim = new Sim { Miniors = true, ShinyEvery = 1000, ShinyAt = 5 })
                {
                    var e = Go(sim, 0, null, bot);
                    check(e == null && sim.Given == 40 && Said("1 of 7 colours"), $"Every colour: without a readable party it's sure after 40 eggs ({sim.Given})");
                    for (var i = 0; i < 950; i++) sim.Slot[i] ??= sim.Make(false);
                    (sim.Cores, sim.ShinyAt) = ([0], 0);
                    e = Go(sim, 0, null, bot);
                    check(e == null && Said("Every box is full") && Said("missing: Red, Orange, Yellow, Green, Indigo, Violet"), $"Every colour: full boxes say what's missing {e?.Message}");
                }
                every = null;
                }
            }
            finally { EncounterBotService.Found -= Found; EncounterBotService.Kept -= Kept; }
        }

        void Finished(string name, Sim sim, PKM?[] own, Exception? e, int eggs)
        {
            check(e == null && lines.Any(l => l.StartsWith($"Finished: {eggs} eggs collected")), $"{name}: finishes with {eggs} eggs ({e?.Message ?? lines.LastOrDefault(l => l.StartsWith("Finished"))})");
            check(own.Select((p, i) => p == null || sim.Slot[i] == p).All(x => x), $"{name}: the user's own Pokémon are where they were");
            check(sim.Bad.Count == 0 && sim.MaxPeek <= 0x4000, $"{name}: only A and B, nothing written, no read over 0x4000 bytes (largest 0x{sim.MaxPeek:X}) {string.Join(", ", sim.Bad.Distinct())}");
        }

        try
        {
            check(EncounterBotService.RoutinesFor(scarlet).Select(r => r.Type).SequenceEqual([PokeRoutineType.SV_EggBot, PokeRoutineType.SV_MiniorBot]) && EncounterBotService.RoutinesFor(violet).Count == 2
                  && EncounterBotService.RoutinesFor(GameCatalog.All.First(g => g.Id == "sw_za")).Count == 0, "Scarlet and Violet have the picnic egg bot and the shiny Minior bot, Z-A doesn't");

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

            if (Runs(5) || Runs(6)) Minior();
        }
        finally
        {
            Forget();
            EggInput.Speed = speed;
            EncounterBotService.Logged -= Logged;
            EncounterBotService.Stopped -= Stopped;
            (c.SV_Eggs, c.SV_Minior, s.NotifyShiny) = (was, wasMinior, notify);
            Shared(EncounterBotService.Save);
        }
    }
}

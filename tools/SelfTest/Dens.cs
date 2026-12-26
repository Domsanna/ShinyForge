using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using PKHeX.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

/// <summary>The shiny Antique Sinistea bot against a made-up Shield: dens, days, saves, restarts and raids. The cases run side by side.</summary>
static class AntiqueDenTest
{
    private enum At { Field, Menu, SaveAsk, Saving, Ask, Den, Invite, Wait, Battle, Catch, Result, Home, CloseAsk, Closed, Loading }

    private sealed class Dens
    {
        public ulong[] Seed = new ulong[3];
        public (int Stars, int Roll, int Type)[][] Days = new (int, int, int)[3][];      // today and the two days that are decided
        public int[] Flags = new int[3];
        public DateTime Date;
        public List<PK8> Party = new();
        public PK8?[] Box = new PK8?[30];
        public int Pieces;
        public Dens Copy() => new()
        {
            Seed = Seed.ToArray(), Days = Days.Select(d => d.ToArray()).ToArray(), Flags = Flags.ToArray(), Date = Date,
            Party = Party.Select(p => (PK8)p.Clone()).ToList(), Box = Box.Select(p => (PK8?)p?.Clone()).ToArray(), Pieces = Pieces,
        };
    }

    private sealed class Sim : IDisposable
    {
        public readonly int Port;
        public readonly ushort Tid;
        public int Here = 1, AntiqueEvery = 3, Rolls, Lose, Break, Saves, Loads, Raids, Days, DropInRaid, DropWhileSkipping, Thrown;
        /// <summary>Seen on a real Switch (2026-12-23): after a Wishing Piece the days don't count at first, then all of them at once, each measured from the same day.</summary>
        public Hold AfterPiece;
        public enum Hold { No, AWhile, UntilClockBack, Forever }
        /// <summary>Once, the game counts several days for one: when the shiny day is this near.</summary>
        public int JumpWhen, JumpDays;
        private bool _held;
        private int _heldReads, _owed;
        public bool Autosave, ClockStuck, SameRaid, RareBeam, Dark;
        public long Clock = DateTimeOffset.Now.ToUnixTimeSeconds();
        public readonly List<string> Bad = new();
        public Dens G = new(), Saved;
        private readonly TcpListener _l = new(IPAddress.Loopback, 0);
        private readonly ConcurrentBag<TcpClient> _clients = new();
        private readonly object _lock = new();
        private readonly Random _r;
        private readonly SAV8SWSH _sav;
        private At _at = At.Field;
        private int _n, _cursor;
        public static readonly int[] Slot = { 14, 33, 79 };

        public Sim(ushort tid)
        {
            Tid = tid;
            _r = new Random(tid);
            _sav = new SAV8SWSH { OT = "Tester", Language = 2, TID16 = tid, SID16 = 54321, Version = GameVersion.SH };
            for (var i = 0; i < 3; i++) (G.Seed[i], G.Days[i]) = (Near(), new[] { Any(), Any(), Any() });
            G.Date = Today;
            G.Pieces = 3;
            G.Party.Add(Mon(888, 0, false));
            Saved = G.Copy();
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
                    _ = Task.Factory.StartNew(() => Serve(c), TaskCreationOptions.LongRunning);
                }
            });
        }

        public void Dispose() { _l.Stop(); Drop(); }
        private void Drop() { foreach (var c in _clients) try { c.Client.LingerState = new(true, 0); c.Close(); } catch { } _clients.Clear(); }
        private DateTime Today => DateTimeOffset.FromUnixTimeSeconds(Clock).LocalDateTime.Date;
        public At_ State => new(_at.ToString());
        public record At_(string Name);

        /// <summary>A seed whose next shiny day isn't far, so that the test doesn't take long.</summary>
        public ulong Near() { while (true) { var s = (ulong)_r.NextInt64(); if (AntiqueDens.DaysToShiny(s, 4) is > 20 and < 120) return s; } }
        private (int, int, int) Any() => Dark ? (0, 1, 0) : (2 + _r.Next(3), 1 + _r.Next(60), RareBeam ? 2 : 1);

        public PK8 Mon(ushort species, byte form, bool shiny)
        {
            var p = new PK8 { Species = species, Form = form, TID16 = Tid, SID16 = 54321, EncryptionConstant = (uint)_r.NextInt64(1, uint.MaxValue), OriginalTrainerName = "Tester" };
            do p.PID = (uint)_r.NextInt64(1, uint.MaxValue); while (p.IsShiny);
            if (shiny) CommonEdits.SetShiny(p);
            p.CurrentLevel = 40;
            p.RefreshChecksum();
            return p;
        }

        private void NextDay()
        {
            Days++;
            for (var i = 0; i < 3; i++)
            {
                G.Seed[i] = AntiqueDens.Later(G.Seed[i], 1);
                var d = Any();
                // the third day from now is decided now
                if (i == Here && !Dark && AntiqueDens.IsShiny(AntiqueDens.Later(G.Seed[i], 2)))
                    d = SameRaid ? (3, 20, 1) : ++Rolls % AntiqueEvery == 0 ? RareBeam ? (3, 95, 2) : (3, 98, 1) : d;
                G.Days[i] = new[] { G.Days[i][1], G.Days[i][2], d };
                G.Flags[i] = 0;
            }
            if (DropWhileSkipping > 0 && Days == DropWhileSkipping) _ = Task.Run(Drop);
        }

        private void SetClock(long to)
        {
            if (ClockStuck) return;
            Clock = to;
            // back does nothing; any later day counts as one day while the game runs
            if (_at is At.Closed or At.Home or At.CloseAsk) return;
            if (_held)
            {
                if (Today > G.Date) _owed += (Today - G.Date).Days;
                else if (AfterPiece == Hold.UntilClockBack && _owed > 0) LetGo();
                return;
            }
            var days = Today > G.Date ? 1 : 0;
            if (days > 0 && JumpWhen > 0 && AntiqueDens.IsShiny(AntiqueDens.Later(G.Seed[Here], JumpWhen))) (days, JumpWhen) = (JumpDays, 0);
            while (days-- > 0) NextDay();
            G.Date = Today;
        }

        private void LetGo()
        {
            for (_held = false; _owed > 0; _owed--) NextDay();
            G.Date = Today;
        }

        private void Save() { Saved = G.Copy(); Saves++; }

        private void Load()
        {
            G = Saved.Copy();
            Loads++;
            if (Today > G.Date) { NextDay(); Bad.Add("the clock was ahead of the save"); }
            G.Date = Today;
        }

        private void Press(string b)
        {
            var den = G.Days[Here][0];
            switch (_at)
            {
                case At.Field:
                    if (b == "X") _at = At.Menu;
                    else if (b == "HOME") _at = At.Home;
                    else if (b == "A" && den.Type == 0) (_at, _n) = (At.Ask, 2);
                    else if (b == "A") { if (G.Flags[Here] == 0) G.Flags[Here] = 1; (_at, _cursor) = (At.Den, 0); }
                    break;
                case At.Ask:
                    if (b == "B") _at = At.Field;
                    else if (b == "A" && --_n == 0)
                    {
                        _at = At.Field;
                        if (G.Pieces == 0) break;
                        G.Pieces--; Thrown++; Dark = false;
                        G.Seed[Here] = Near();
                        G.Days[Here] = new[] { Any(), Any(), Any() };
                        G.Flags[Here] = 1;
                        (_held, _heldReads, _owed) = (AfterPiece != Hold.No, 0, 0);
                        Save();
                    }
                    break;
                case At.Menu:
                    if (b is "B" or "X") _at = At.Field; else if (b == "R") _at = At.SaveAsk; else if (b == "HOME") _at = At.Home;
                    break;
                case At.SaveAsk: if (b == "A") { Save(); _at = At.Field; } else if (b == "B") _at = At.Menu; break;
                case At.Den:
                    if (b == "B") _at = At.Field;
                    else if (b is "DUP" or "DDOWN") _cursor = (_cursor + (b == "DDOWN" ? 1 : 3)) % 4;
                    else if (b == "A" && _cursor == 1) StartRaid();
                    else if (b == "A" && _cursor == 0) (_at, _cursor) = (At.Invite, 1);
                    else if (b == "A") Bad.Add("den entry " + _cursor);
                    break;
                case At.Invite: if (b == "DUP") _cursor = 0; else if (b == "A" && _cursor == 0) StartRaid(); break;
                case At.Battle:
                    if (b == "A" && --_n <= 0) { if (Lose > 0) { Lose--; _at = At.Field; } else _at = At.Catch; }
                    if (DropInRaid > 0 && --DropInRaid == 0) _ = Task.Run(Drop);
                    break;
                case At.Catch:
                    if (b != "A") break;
                    if (Break > 0) Break--;
                    else
                    {
                        var got = Mon((ushort)(Antique(den) == Species.Polteageist ? 855 : 854), (byte)(Antique(den) == Species.None ? 0 : 1), AntiqueDens.IsShiny(G.Seed[Here]));
                        if (G.Party.Count < 6) G.Party.Add(got); else G.Box[Array.IndexOf(G.Box, null)] = got;
                    }
                    G.Days[Here][0].Type = 0;
                    (_at, _n) = (At.Result, 3);
                    break;
                case At.Result: if (b is "A" or "B" && --_n <= 0) { _at = At.Field; if (Autosave) Save(); } break;
                case At.Home: _at = b == "X" ? At.CloseAsk : b is "A" or "HOME" ? At.Field : _at; break;
                case At.CloseAsk: if (b == "A") _at = At.Closed; else if (b == "B") _at = At.Home; break;
                case At.Closed: if (b == "A") (_at, _n) = (At.Loading, 5); break;
                case At.Loading: if (b == "A" && --_n <= 0) { Load(); _at = At.Field; } break;
            }
            if (Autosave && _at == At.Field && Days % 7 == 3) Saved = G.Copy();
        }
        private Species Antique((int Stars, int Roll, int Type) d) => AntiqueDens.Antique(new DenState(0, d.Stars, d.Roll, d.Type, 0));
        private void StartRaid() { Raids++; (_at, _n) = (At.Battle, 12); if (!AntiqueDens.IsShiny(G.Seed[Here]) || Antique(G.Days[Here][0]) == Species.None) Bad.Add("fought another raid"); }

        // ---------------------------------------------------------------- memory
        private static byte[] Raw(PKM? pk) { var b = new byte[0x158]; (pk ?? new PK8()).WriteEncryptedDataParty(b); return b; }
        private static void Copy(byte[] part, ulong partAt, byte[] to, ulong toAt)
        {
            for (var i = 0; i < part.Length; i++)
                if (partAt + (ulong)i >= toAt && partAt + (ulong)i < toAt + (ulong)to.Length) to[partAt + (ulong)i - toAt] = part[i];
        }
        private static readonly byte[] Empty = Raw(null);
        private byte[] Heap(ulong at, int n)
        {
            if (_held && AfterPiece == Hold.AWhile && _owed > 0 && n == 0x18 && ++_heldReads > 45) LetGo();
            var d = new byte[n];
            const uint boxes = 0x45075880;
            if (at >= boxes && at < boxes + 960 * 0x158)
                for (var i = 0; i < n / 0x158; i++) { var s = (int)(at - boxes) / 0x158 + i; (s < 30 && G.Box[s] != null ? Raw(G.Box[s]) : Empty).CopyTo(d, i * 0x158); }
            Copy(_sav.MyStatus.Data.ToArray(), PokeDataOffsets.TrainerDataOffset, d, at);
            Copy(new byte[] { 2 }, PokeDataOffsets.TextSpeedOffset, d, at);
            Copy(new[] { (byte)(_at == At.Field ? 1 : 0) }, PokeDataOffsets.OverworldOffset, d, at);
            Copy(new[] { (byte)(_at is At.Battle or At.Catch ? 0x40 : 0) }, PokeDataOffsets.InBattleRaidOffsetSH, d, at);
            for (var i = 0; i < 3; i++)
            {
                var b = new byte[0x18];
                BitConverter.GetBytes(G.Seed[i]).CopyTo(b, 8);
                var t = G.Days[i][0];
                (b[0x10], b[0x11], b[0x12], b[0x13]) = ((byte)t.Stars, (byte)t.Roll, (byte)t.Type, (byte)G.Flags[i]);
                Copy(b, 0x450C9F40 + (ulong)Slot[i] * 0x18, d, at);
            }
            return d;
        }
        private const ulong O = 0x2100000000;
        private byte[] Absolute(ulong at, int n)
        {
            var d = new byte[n];
            void Ptr(ulong a, ulong to) => Copy(BitConverter.GetBytes(to), a, d, at);
            Ptr(O + 0x390, O + 0x20000);
            Copy(BitConverter.GetBytes(G.Party.Count), O + 0x20088, d, at);
            for (ulong i = 0; i < 6; i++)
            {
                var o = O + 0x21000 + i * 0x1000;
                Ptr(O + 0x20058 + 8 * i, o); Ptr(o + 0x58, o + 0xD0);
                if (at >= o && at < o + 0x1000 && (int)i < G.Party.Count) Copy(Raw(G.Party[(int)i])[..0x148], o + 0xD0, d, at);
            }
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
                            case "getTitleID": W("01008DB008C2C000"); break;
                            case "isProgramRunning": W("01"); break;
                            case "getVersion": W("3.33"); break;
                            case "game": W("1.3.2"); break;
                            case "press" or "click": Press(p[1]); break;
                            case "peek": W(Convert.ToHexString(Heap(Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekMain": var m = new byte[int.Parse(p[2])]; Copy(BitConverter.GetBytes(O), 0x28ED6C8, m, Hex(p[1])); W(Convert.ToHexString(m)); break;
                            case "peekAbsolute": W(Convert.ToHexString(Absolute(Hex(p[1]), int.Parse(p[2])))); break;
                            case "getSwitchTime": W(Convert.ToHexString(BitConverter.GetBytes(Clock))); break;
                            case "setSwitchTime": SetClock(long.Parse(p[1])); W("01"); break;
                            case "poke" or "pokeAbsolute" or "pokeMain": Bad.Add("wrote into the game's memory"); break;
                        }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        }
    }

    /// <summary>A seed's shininess the long way, with PKHeX's own raid generator.</summary>
    private static bool ShinyByPkhex(ulong seed)
    {
        var enc = Nest(GameVersion.SW).First(e => e.Species == 854 && e.Form == 1);
        var tr = new SimpleTrainerInfo(GameVersion.SW) { TID16 = 111, SID16 = 222 };
        var pk = new PK8 { Species = 854, Form = 1, TID16 = 111, SID16 = 222 };
        enc.GetType().GetMethod("GenerateSeed64")!.Invoke(enc, new object[] { pk, tr, seed });
        return pk.IsShiny;
    }

    private static List<IEncounterable> Nest(GameVersion v)
    {
        var f = typeof(PKM).Assembly.GetType("PKHeX.Core.Encounters8Nest")!.GetField(v == GameVersion.SW ? "Nest_SW" : "Nest_SH", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!;
        return ((Array)f.GetValue(null)!).Cast<IEncounterable>().ToList();
    }

    private static (AntiqueDenBot Bot, SysBotSession Session) Make(Sim sim, PokeBotHub<PK8> hub, Action<string> say)
    {
        var session = new SysBotSession("127.0.0.1", sim.Port);
        return (new AntiqueDenBot(new PokeBotState(new BotConnection(session, "Switch"), PokeRoutineType.SWSH_AntiqueDen, say), hub), session);
    }

    private sealed record Result(Exception? Error, List<string> Lines, int Found, int Kept, string? Done);

    private static async Task<Result> Play(Sim sim, Action<AntiqueDenSettings>? set = null, int seconds = 50)
    {
        var hub = new PokeBotHub<PK8>(new PokeBotHubConfig { ScreenDetection = ScreenDetectionMode.ConsoleLanguageSpecific, ConsoleLanguage = ConsoleLanguageParameter.English });
        hub.Config.Folder.EncounterLogFile = "";
        set?.Invoke(hub.Config.SWSH_AntiqueDen);
        var lines = new List<string>();
        var (found, kept, drops) = (0, 0, 0);
        string? done = null;
        Exception? error = null;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        while (true)
        {
            var (bot, session) = Make(sim, hub, l => { lock (lines) lines.Add(l); });
            bot.Found += (_, _) => found++;
            bot.Kept += _ => kept++;
            bot.Done += s => done = s;
            error = null;
            try { await bot.RunAsync(stop.Token); }
            catch (Exception e) when (e is IOException or SocketException && drops++ < 3) { session.Dispose(); await Task.Delay(300); continue; }
            catch (Exception e) { error = e; }
            try { session.Dispose(); } catch { }
            return new(error, lines, found, kept, done);
        }
    }

    public static void Run(Action<bool, string> check)
    {
        // ---- the rules
        foreach (var v in new[] { GameVersion.SW, GameVersion.SH })
        {
            var antique = Nest(v).Where(e => e.Species is 854 or 855 && e.Form == 1).ToList();
            check(antique.Count == 3 && antique.Count(e => e.Species == 855) == 1, $"{v}: PKHeX has the same Antique raids (two Sinistea, one Polteageist)");
        }
        int Chance(int type, int stars) => Enumerable.Range(1, 100).Count(r => AntiqueDens.Antique(new DenState(0, stars, r, type, 0)) != Species.None);
        check(string.Join(",", Enumerable.Range(0, 5).Select(s => Chance(1, s))) == "0,0,3,4,5", "normal beam: 0, 0, 3, 4 and 5 % by stars");
        check(string.Join(",", Enumerable.Range(0, 5).Select(s => Chance(2, s))) == "1,3,5,7,9", "purple beam: 1, 3, 5, 7 and 9 % by stars");
        check(AntiqueDens.Offset(AntiqueDenPlace.Giants_Bed) == 0x450CA090 && AntiqueDens.Offset(AntiqueDenPlace.Old_Cemetery) == 0x450CA258 && AntiqueDens.Offset(AntiqueDenPlace.Ballimere_Lake) == 0x450CA6A8, "the three dens' places in memory");
        var rnd = new Random(7);
        var (same, shiny, sum) = (0, 0, 0L);
        for (var i = 0; i < 300; i++)
        {
            var s = (ulong)rnd.NextInt64();
            var days = AntiqueDens.DaysToShiny(s, 0);
            sum += days;
            var at = AntiqueDens.Later(s, days);
            if (ShinyByPkhex(at)) shiny++;
            if (days == 0 || !ShinyByPkhex(AntiqueDens.Later(s, days - 1))) same++;
        }
        check(shiny == 300 && same == 300, $"shiny days agree with PKHeX's raid generator ({shiny} and {same} of 300)");
        check(sum / 300 is > 3400 and < 4900, $"a shiny day is about {sum / 300:N0} days away");

        // ---- whole hunts, side by side
        var speed = EggInput.Speed;
        EggInput.Speed = 0.004;
        ushort id = 41000;
        var cases = new List<(string Name, Task Work)>();
        var results = new ConcurrentQueue<(bool, string)>();
        void Case(string name, Action<Sim> prepare, Action<AntiqueDenSettings>? set, Func<Sim, Result, (bool Ok, string More)> verify, Func<Sim, Task>? before = null)
        {
            var tid = id++;
            cases.Add((name, Task.Run(async () =>
            {
                using var sim = new Sim(tid);
                foreach (var f in Directory.Exists(AntiqueDenSession.Folder) ? Directory.GetFiles(AntiqueDenSession.Folder, $"*-{tid}54321.json") : Array.Empty<string>()) File.Delete(f);
                prepare(sim);
                sim.Saved = sim.G.Copy();
                if (before != null) await before(sim);
                var r = await Play(sim, set);
                var (ok, more) = verify(sim, r);
                var good = ok && sim.Bad.Count == 0;
                results.Enqueue((good, $"{name}: {more}{(r.Error != null ? $" [{r.Error.GetType().Name}: {r.Error.Message}]" : "")}{(sim.Bad.Count > 0 ? " WRONG: " + string.Join(", ", sim.Bad.Distinct()) : "")}" +
                                       $" ({sim.Days} days, {sim.Loads} restarts, {sim.Raids} raids, {sim.Saves} saves)"));
                if (!good) Console.WriteLine($"   --- {name}, at {sim.State.Name}\n   " + string.Join("\n   ", r.Lines.TakeLast(25)));
            })));
        }
        static List<PK8> Caught(Sim s) => s.G.Party.Concat(s.G.Box.OfType<PK8>()).Where(p => p.IsShiny && AntiqueDens.IsAntique(p)).ToList();
        static (bool, string) Two(Sim s, Result r) => (r.Error == null && Caught(s).Count == 2 && Caught(s.SavedAs()).Count == 2 && r is { Found: 1, Kept: 1, Done: not null } && Math.Abs(s.Clock - DateTimeOffset.Now.ToUnixTimeSeconds()) < 60,
                                                       $"{Caught(s).Count} caught, {Caught(s.SavedAs()).Count} in the save, clock set right");
        Case("two in a row", _ => { }, null, Two);
        Case("purple beam", s => { s.RareBeam = true; for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++) s.G.Days[i][j] = (3, 5, 2); }, null, Two);
        Case("another of the three dens", s => s.Here = 2, null, (s, r) => { var (ok, m) = Two(s, r); return (ok && r.Lines.Any(l => l.Contains("Using this one")), m); });
        Case("a full party", s => { while (s.G.Party.Count < 6) s.G.Party.Add(s.Mon(25, 0, false)); }, null, Two);
        Case("no beam at the start", s => { s.Dark = true; s.G.Days[1] = new (int, int, int)[3]; }, null, (s, r) => { var (ok, m) = Two(s, r); return (ok && s.Thrown >= 1, m + $", {s.Thrown} Wishing Pieces"); });
        void Dark(Sim s) { s.Dark = true; s.G.Days[1] = new (int, int, int)[3]; }
        Case("days counted late after a Wishing Piece", s => { Dark(s); s.AfterPiece = Sim.Hold.AWhile; }, null, Two);
        Case("days counted once the clock went back", s => { Dark(s); s.AfterPiece = Sim.Hold.UntilClockBack; }, null, Two);
        Case("days never counted after a Wishing Piece", s => { Dark(s); s.AfterPiece = Sim.Hold.Forever; }, null, (s, r) =>
            (r.Error is InvalidOperationException && r.Error.Message.Contains("clock works") && !r.Error.Message.Contains("Synchronize"), "stops and doesn't blame the clock"));
        Case("more days than skipped, past the shiny one", s => (s.JumpWhen, s.JumpDays) = (4, 9), c => c.HowMany = 1, (s, r) => (r.Error == null && Caught(s).Count == 1 && r.Lines.Any(l => l.Contains("more days")), $"{Caught(s).Count} caught"));
        Case("more days than skipped while rolling", s => (s.JumpWhen, s.JumpDays) = (2, 4), null, Two);
        Case("lost, then broke out", s => (s.Lose, s.Break) = (1, 2), null, Two);
        Case("dropped in the raid", s => s.DropInRaid = 6, null, Two);
        Case("dropped while skipping", s => s.DropWhileSkipping = 9, null, Two);
        Case("own shiny Antique ones don't count", s => { s.G.Box[0] = s.Mon(854, 1, true); s.G.Box[1] = s.Mon(854, 1, true); }, c => c.HowMany = 1, (s, r) => (r.Error == null && Caught(s).Count == 3 && r.Found == 1, $"{Caught(s).Count} there"));
        Case("clock doesn't change", s => s.ClockStuck = true, null, (s, r) => (r.Error is InvalidOperationException && r.Error.Message.Contains("Synchronize Clock") && s.Saves == 0, "stops and says why, nothing saved"));
        Case("same raid every time", s => s.SameRaid = true, null, (s, r) => (r.Error is InvalidOperationException && r.Error.Message.Contains("same raid"), "stops and says so"));
        Case("no Wishing Piece", s => { s.Dark = true; s.G.Pieces = 0; s.G.Days[1] = new (int, int, int)[3]; }, null, (s, r) => (r.Error is InvalidOperationException && r.Error.Message.Contains("Wishing Piece"), "stops and says so"));
        Case("catch it yourself", _ => { }, c => { c.FightAndCatch = false; c.HowMany = 1; }, (s, r) =>
            (r.Error == null && s.Raids == 0 && r.Done != null && AntiqueDens.IsShiny(s.Saved.Seed[1]) && s.Saved.Days[1][0] == (3, 98, 1), "saved in front of the raid"));
        Case("stopped, then started again", _ => { }, null, Two, async s =>
        {
            var hub = new PokeBotHub<PK8>(new PokeBotHubConfig());
            var (bot, session) = Make(s, hub, _ => { });
            using var stop = new CancellationTokenSource();
            var run = bot.RunAsync(stop.Token);
            while (s.Loads < 1 && !run.IsCompleted) await Task.Delay(5);
            stop.Cancel();
            try { await run; } catch (OperationCanceledException) { }
            session.Dispose();
        });
        var t = Stopwatch.StartNew();
        Task.WaitAll(cases.Select(c => c.Work).ToArray());
        EggInput.Speed = speed;
        foreach (var (ok, what) in results.OrderBy(r => r.Item2)) check(ok, what);
        check(results.Count == cases.Count, $"all {cases.Count} hunts ended ({t.Elapsed.TotalSeconds:0} s)");
        foreach (var f in Directory.GetFiles(AntiqueDenSession.Folder)) if (f.EndsWith("54321.json") && Path.GetFileName(f).Contains("-41")) File.Delete(f);
    }

    private static Sim SavedAs(this Sim s) { var view = (Sim)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Sim)); view.G = s.Saved; return view; }
}

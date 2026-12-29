using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using PKHeX.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

/// <summary>The shiny Antique Sinistea bot against a made-up Shield: dens, days, saves, restarts and raids. The cases run side by side.</summary>
static partial class AntiqueDenTest
{
    private enum At { Field, Menu, SaveAsk, Saving, Ask, Den, Invite, Wait, Battle, Catch, Result, Home, CloseAsk, Closed, Error, Update, User, NoDlc, Loading, Bag }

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

    /// <summary>A raid's Fight / Pokémon / Bag / Run with each entry selected, drawn like the real one, and the battle without it.</summary>
    private static readonly byte[][] MenuPictures = Enumerable.Range(0, 4).Select(i => DrawMenu(i)).ToArray();
    private static readonly byte[] NoMenu = DrawMenu(-1);
    private static byte[] DrawMenu(int selected)
    {
        using var b = new System.Drawing.Bitmap(1280, 720, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = System.Drawing.Graphics.FromImage(b))
        {
            g.ScaleTransform(2 / 3f, 2 / 3f);
            g.Clear(System.Drawing.Color.FromArgb(165, 105, 155));
            using var font = new System.Drawing.Font("Arial", 28);
            for (var i = 0; selected >= 0 && i < 4; i++)
            {
                g.FillRectangle(i == selected ? System.Drawing.Brushes.Black : System.Drawing.Brushes.White, 1565, 608 + 119 * i, 340, 96);
                g.DrawString(new[] { "Fight", "Pokémon", "Bag", "Run" }[i], font, i == selected ? System.Drawing.Brushes.White : System.Drawing.Brushes.Black, 1590, 632 + 119 * i);
            }
        }
        using var m = new MemoryStream();
        b.Save(m, System.Drawing.Imaging.ImageFormat.Jpeg);
        return m.ToArray();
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
        /// <summary>Seen on a real Switch (2026-12-29): HOME did nothing, X opened the game's menu, and every A went into the Bag.</summary>
        public bool LoseFirstPress, HomeDead, OvershootOnLoad;
        /// <summary>So many presses of HOME, or of A on the closed game, do nothing.</summary>
        public int LoseHome, LoseLaunch;
        /// <summary>What this Switch asks before it starts the game, and how many A's the title screen takes.</summary>
        public bool AsksUpdate, AsksUser = true, AsksDlc;
        public int TitleScreen = 5;
        /// <summary>The other Sword / Shield bots: A does nothing in the overworld, and this one is always met.</summary>
        public bool NoDen, Diamond, Pikachu;
        /// <summary>So many starts end in an error message on the HOME menu.</summary>
        public int Crashes;
        public PK8? Wild;
        /// <summary>The app's own game opener: the game is closed at the start, and this is what the screen shows.</summary>
        public string Version = "3.33";
        public Func<string, byte[]>? Screen;
        public int UserAt = 1;
        public byte[] Picture() { lock (_lock) return Screen!(_at.ToString()); }
        public void CloseIt() => _at = At.Closed;
        public byte[]? Treasures;
        public double SinceStart => Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
        private void Launch() => (_at, _n, _started) = (At.Loading, TitleScreen, Stopwatch.GetTimestamp());
        private bool _lost;
        /// <summary>When the game was started. A command soon after it can crash a Switch with a cheat file (2026-12-29).</summary>
        private long _started;
        private At _under;      // what the game shows behind the HOME menu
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
        public void OpenBag() => _at = At.Bag;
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
            if (_lost) { _lost = false; return; }
            if (b == "HOME" && (HomeDead || LoseHome > 0)) { LoseHome--; return; }
            if (b == "HOME" && _at is not (At.Home or At.CloseAsk or At.Closed or At.Error or At.Update or At.User or At.NoDlc or At.Loading)) { (_under, _at) = (_at, At.Home); return; }
            switch (_at)
            {
                case At.Field:
                    if (b == "X") _at = At.Menu;
                    else if (NoDen) break;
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
                    if (b is "B" or "X") _at = At.Field; else if (b == "R") _at = At.SaveAsk; else if (b == "A") _at = At.Bag;
                    break;
                case At.Bag: if (b == "B") _at = At.Menu; else if (b == "A") Bad.Add("used something in the Bag"); break;
                case At.SaveAsk: if (b == "A") { Save(); _at = At.Field; } else if (b == "B") _at = At.Menu; break;
                case At.Den:
                    if (b == "B") _at = At.Field;
                    else if (b is "DUP" or "DDOWN") _cursor = (_cursor + (b == "DDOWN" ? 1 : 3)) % 4;
                    else if (b == "A" && _cursor == 1) StartRaid();
                    else if (b == "A" && _cursor == 0) (_at, _cursor) = (At.Invite, 1);
                    else if (b == "A") Bad.Add("den entry " + _cursor);
                    break;
                case At.Invite: if (b == "B") _at = At.Den; else if (b == "DUP") _cursor = 0; else if (b == "A" && _cursor == 0) StartRaid(); break;
                case At.Battle:
                    Fight(b);
                    if (DropInRaid > 0 && --DropInRaid == 0) _ = Task.Run(Drop);
                    break;
                case At.Catch:
                    if (b is "DUP" or "DDOWN") _cursor = 1 - _cursor;
                    if (b != "A") break;
                    if (_cursor == 1) Bad.Add("said Don't catch");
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
                case At.Home: _at = b == "X" ? At.CloseAsk : b is "A" or "HOME" ? _under : _at; break;
                case At.CloseAsk: if (b == "A") _at = At.Closed; else if (b == "B") _at = At.Home; break;
                case At.Closed: if (b == "A" && LoseLaunch > 0) LoseLaunch--; else if (b == "A") { _cursor = 0; if (AsksUpdate) _at = At.Update; else if (AsksUser) _at = At.User; else Launch(); } break;
                case At.Error: if (b == "A") _at = At.Closed; break;
                case At.Update:
                    if (b == "DUP") _cursor = 1;
                    else if (b == "A" && _cursor == 0) Bad.Add("said yes to the update");
                    else if (b == "A") { _cursor = 0; if (AsksUser) _at = At.User; else Launch(); }
                    break;
                case At.User when b == "DLEFT": UserAt = Math.Max(0, UserAt - 1); break;
                case At.User when b == "DRIGHT": UserAt++; break;
                case At.User: if (b == "A") { _cursor = 0; if (AsksDlc) _at = At.NoDlc; else Launch(); } break;
                case At.NoDlc: if (b == "DUP") _cursor = 1; else if (b == "A" && _cursor == 1) Launch(); break;
                case At.Loading when Crashes > 0: if (b == "A") { Crashes--; _at = At.Error; } break;
                case At.Loading: if (b == "A" && --_n <= 0) { Load(); _at = OvershootOnLoad && G.Days[Here][0].Type != 0 ? At.Den : At.Field; _cursor = 0; } break;
            }
            if (Autosave && _at == At.Field && Days % 7 == 3) Saved = G.Copy();
        }
        /// <summary>How a raid's menus work: which of it the bot can see, and what isn't known about the real game.</summary>
        public bool SeesMenu, MenuInMemory, StuckMemory, ForgetsMove, NoWrap, CursedBody;
        public int LoseA;
        public double RaidSpeed;
        public readonly List<int> Used = new();
        public int Refused;
        private enum Part { Choice, Moves, Other }
        private Part _in;
        private int _last, _off;
        private long _busy;
        private bool Waits => _at == At.Battle && Stopwatch.GetTimestamp() >= _busy;
        private void Rest(int ms) => _busy = Stopwatch.GetTimestamp() + (long)(ms * EggInput.Speed * Stopwatch.Frequency / 1000);
        private void Fight(string b)
        {
            if (!Waits) return;
            var step = b == "DDOWN" ? 1 : b == "DUP" ? 3 : 0;
            switch (_in)
            {
                case Part.Choice when b == "A" && LoseA > 0: LoseA--; break;
                case Part.Choice when b == "A" && _cursor == 0: (_in, _cursor) = (Part.Moves, ForgetsMove ? 0 : _last); break;
                case Part.Choice when b == "A": Bad.Add("opened " + new[] { "", "Pokémon", "the Bag", "Run" }[_cursor]); _in = Part.Other; break;
                case Part.Choice: _cursor = (_cursor + step) % 4; break;
                case Part.Moves when b == "B": (_in, _cursor) = (Part.Choice, 0); break;
                case Part.Moves when b == "A" && _cursor == _off: Refused++; (_in, _cursor) = (Part.Choice, 0); Rest(2500); break;
                case Part.Moves when b == "A":
                    Used.Add(_last = _cursor);
                    _off = CursedBody ? _last : -1;
                    (_in, _cursor) = (Part.Choice, 0);
                    Rest(RaidSpeed > 0 ? 45000 : 12000);
                    if (--_n <= 0) { if (Lose > 0) { Lose--; _at = At.Field; } else _at = At.Catch; }
                    break;
                case Part.Moves: _cursor = NoWrap ? Math.Clamp(_cursor + (step == 3 ? -1 : step), 0, 3) : (_cursor + step) % 4; break;
                case Part.Other when b == "B": _in = Part.Choice; break;
            }
        }
        /// <summary>What the capture card shows in a raid.</summary>
        public byte[]? RaidPicture() { lock (_lock) return !SeesMenu ? null : Waits && _in == Part.Choice ? MenuPictures[_cursor] : NoMenu; }

        private Species Antique((int Stars, int Roll, int Type) d) => AntiqueDens.Antique(new DenState(0, d.Stars, d.Roll, d.Type, 0));
        private void StartRaid() { Raids++; if (RaidSpeed > 0) EggInput.Speed = RaidSpeed; (_at, _n, _in, _last, _off, _busy, _cursor) = (At.Battle, 7, Part.Choice, 0, -1, 0, 0); if (!AntiqueDens.IsShiny(G.Seed[Here]) || Antique(G.Days[Here][0]) == Species.None) Bad.Add("fought another raid"); }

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
            if (Pikachu) Copy(new byte[] { (byte)TextSpeed.Fast }, PokeDataOffsets7B.TextSpeedOffset, d, at);
            if (Wild != null) Copy(Raw(Wild), PokeDataOffsets.WildPokemonOffset, d, at);
            if (Treasures != null) Copy(Treasures, PokeDataOffsets.ItemTreasureAddress, d, at);
            Copy(new[] { (byte)((_at is At.Home or At.CloseAsk ? _under : _at) == At.Field ? 1 : 0) }, PokeDataOffsets.OverworldOffset, d, at);
            Copy(new[] { (byte)(_at is At.Battle or At.Catch ? 0x40 : 0) }, PokeDataOffsets.InBattleRaidOffsetSH, d, at);
            if (StuckMemory || MenuInMemory && Waits && _in == Part.Choice) Copy(new byte[] { 0, 0, 0, 255 }, PokeDataOffsets.BattleMenuOffset, d, at);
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
                    {
                        // letting go of the A that starts the game comes before the game is there
                        if (_at == At.Loading && (p[0] != "release" || SinceStart > 1000) && Stopwatch.GetElapsedTime(_started).TotalMilliseconds < 6000 * EggInput.Speed)
                            Bad.Add($"sent {p[0]} while the game was starting");
                        switch (p[0])
                        {
                            case "getTitleID" when Version[0] != '3' && _at is At.Closed or At.User: W("0000000000000000"); break;
                            case "getTitleID": W(Pikachu ? "010003F003A34000" : Diamond ? "0100000011D90000" : "01008DB008C2C000"); break;
                            case "isProgramRunning": W(_at is At.Closed or At.Error or At.Update or At.User or At.NoDlc ? "00" : "01"); break;
                            case "detachController": _lost = LoseFirstPress; break;
                            case "getVersion": W(Version); break;
                            case "pixelPeek" when Screen != null: W(Convert.ToHexString(Screen(_at.ToString()))); break;
                            case "pointerAll" when Diamond && p[1] == "80059216": W("0000003300000000"); break;      // which scene is shown
                            case "pointerAll" or "getHeapBase" or "getMainNsoBase": W("0000000000000000"); break;
                            case "game": W("1.3.2"); break;
                            case "press" or "click": Press(p[1]); break;
                            case "peek": W(Convert.ToHexString(Heap(Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekMain" when Pikachu:       // 1 once the title screen is gone; a battle right away
                                var on = new byte[int.Parse(p[2])];
                                foreach (var flag in new[] { PokeDataOffsets7B.IsInTitleScreen, PokeDataOffsets7B.IsInBattleScenario }) Copy(new[] { (byte)(_at == At.Field ? 1 : 0) }, flag, on, Hex(p[1]));
                                W(Convert.ToHexString(on)); break;
                            case "peekMain": var m = new byte[int.Parse(p[2])]; Copy(BitConverter.GetBytes(O), 0x28ED6C8, m, Hex(p[1])); if (NoDen) Copy(new byte[] { 1 }, PokeDataOffsets.GiftFound, m, Hex(p[1])); W(Convert.ToHexString(m)); break;
                            case "peekAbsolute" when Hex(p[1]) == 0x3300000000: W(Convert.ToHexString(Enumerable.Repeat((byte)(_at == At.Field ? 0 : 1), int.Parse(p[2])).ToArray())); break;
                            case "peekAbsolute": W(Convert.ToHexString(Absolute(Hex(p[1]), int.Parse(p[2])))); break;
                            case "getSwitchTime": W(Convert.ToHexString(BitConverter.GetBytes(Clock))); break;
                            case "setSwitchTime": SetClock(long.Parse(p[1])); W("01"); break;
                            case "poke" or "pokeAbsolute" or "pokeMain": Bad.Add("wrote into the game's memory"); break;
                        }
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
        return (new AntiqueDenBot(new PokeBotState(new BotConnection(session, "Switch"), PokeRoutineType.SWSH_AntiqueDen, say), hub) { Picture = sim.RaidPicture }, session);
    }

    private sealed record Result(Exception? Error, List<string> Lines, int Found, int Kept, string? Done);

    private static async Task<Result> Play(Sim sim, Action<AntiqueDenSettings>? set = null, int seconds = 75)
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
        Rules(check);
        Hunts(check, 41000, 0.004, Whole);
    }

    /// <summary>The raids' moves, at a pace where the animations are longer than a press. May run next to the others.</summary>
    public static void RaidMoves(Action<bool, string> check) => Hunts(check, 45000, 0.004, Raids);

    private delegate void Add(string name, Action<Sim> prepare, Action<AntiqueDenSettings>? set, Func<Sim, Result, (bool Ok, string More)> verify, Func<Sim, Task>? before = null);

    private static void Rules(Action<bool, string> check)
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

    }

    /// <summary>Whole hunts, side by side.</summary>
    private static void Hunts(Action<bool, string> check, ushort first, double pace, Action<Add, Action<bool, string>> list)
    {
        var speed = EggInput.Speed;
        EggInput.Speed = pace;
        var id = first;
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
        list(Case, check);
        var t = Stopwatch.StartNew();
        Task.WaitAll(cases.Select(c => c.Work).ToArray());
        EggInput.Speed = speed;
        foreach (var (ok, what) in results.OrderBy(r => r.Item2)) check(ok, what);
        check(results.Count == cases.Count, $"all {cases.Count} hunts ended ({t.Elapsed.TotalSeconds:0} s)");
        foreach (var f in Directory.GetFiles(AntiqueDenSession.Folder)) if (f.EndsWith("54321.json") && Path.GetFileName(f).Contains($"-{first / 1000}")) File.Delete(f);
    }

    private static List<PK8> Caught(Sim s) => s.G.Party.Concat(s.G.Box.OfType<PK8>()).Where(p => p.IsShiny && AntiqueDens.IsAntique(p)).ToList();
    private static (bool, string) Two(Sim s, Result r) => (r.Error == null && Caught(s).Count == 2 && Caught(s.SavedAs()).Count == 2 && r is { Found: 1, Kept: 1, Done: not null } && Math.Abs(s.Clock - DateTimeOffset.Now.ToUnixTimeSeconds()) < 60,
                                                   $"{Caught(s).Count} caught, {Caught(s.SavedAs()).Count} in the save, clock set right");

    private static void Whole(Add Case, Action<bool, string> check)
    {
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
        // ---- the real run of 2026-12-29: the notes say "in the raid", but another bot has saved the game since
        static Task Notes(Sim s, ulong seed)
        {
            var old = AntiqueDenSession.Open($"01008DB008C2C000-{s.Tid:00000}54321");
            (old.InRaid, old.SavedSeed, old.Target, old.SavedTime) = (true, seed, seed, s.Clock + 86_400L * 3650);
            old.Save();
            return Task.CompletedTask;
        }
        // the clock is put forward to the noted time, so the first load counts a day: right for these cases
        static (bool, string) Over(Sim s, Result r) { s.Bad.RemoveAll(b => b.StartsWith("the clock was ahead")); var (ok, m) = Two(s, r); return (ok && r.Lines.Any(l => l.Contains("isn't in your save any more")), m + ", old raid dropped"); }
        Case("the first press gets lost", s => s.LoseFirstPress = true, null, Two);
        Case("HOME gets lost twice", s => s.LoseHome = 2, null, (s, r) => { var (ok, m) = Two(s, r); return (ok && s.LoseHome <= 0, m); });
        Case("HOME never works", s => s.HomeDead = true, null, (s, r) => (r.Error is InvalidOperationException && r.Error.Message.Contains("couldn't close the game") && s.Loads == 0, "stops and says so"));
        Case("the game doesn't open at first", s => s.LoseLaunch = 4, null, Two);
        Case("an A too many after loading", s => s.OvershootOnLoad = true, null, Two);
        Case("the raid isn't in the save any more", _ => { }, null, Over, s => Notes(s, AntiqueDens.Later(s.G.Seed[1], -6)));
        Case("the same, HOME lost and the Bag open", s => { s.LoseFirstPress = true; s.OpenBag(); }, null, Over, s => Notes(s, AntiqueDens.Later(s.G.Seed[1], -6)));
        Case("the saved raid is over", s => s.G.Days[1][0].Type = 0, null, Over, s => Notes(s, AntiqueDens.Later(s.G.Seed[1], 1)));
        // 2026-12-29: an unfinished hunt, and a Polteageist it didn't know that was caught since
        static List<PK8> Teas(Sim s) => Caught(s).Where(p => p.Species == 854).ToList();
        static (bool, string) OnlyTea(Sim s, Result r) => (r.Error == null && Teas(s).Count == 1 && Caught(s).Count - Teas(s).Count <= 1 && r is { Found: 1, Kept: 0 }, $"{Teas(s).Count} Sinistea caught, {Caught(s).Count - Teas(s).Count} Polteageist there");
        static void Clock(Sim s) => s.Bad.RemoveAll(b => b.StartsWith("the clock was ahead"));
        Case("an old hunt and a Polteageist caught since", s => s.G.Box[0] = s.Mon(855, 1, true), c => c.HowMany = 1, (s, r) => { Clock(s); return OnlyTea(s, r); }, s => Notes(s, AntiqueDens.Later(s.G.Seed[1], -6)));
        Case("the same with Polteageist Too on", s => s.G.Box[0] = s.Mon(855, 1, true), c => (c.HowMany, c.PolteageistToo) = (1, true), (s, r) => (r.Error == null && Caught(s).Count == 1 && r.Found == 1 && s.Raids == 0, "it counts"), s => Notes(s, AntiqueDens.Later(s.G.Seed[1], -6)));
        Case("the saved raid is a Polteageist, not wanted now", s => { while (!AntiqueDens.IsShiny(s.G.Seed[1])) s.G.Seed[1] = AntiqueDens.Later(s.G.Seed[1], 1); for (var j = 0; j < 3; j++) s.G.Days[1][j] = (4, Enumerable.Range(1, 100).First(n => AntiqueDens.Antique(new DenState(0, 4, n, 2, 0)) == Species.Polteageist), 2); }, c => c.HowMany = 1,
             (s, r) => { Clock(s); var (ok, m) = OnlyTea(s, r); return (ok && Caught(s).Count == 1 && r.Lines.Any(l => l.Contains("Polteageist Too is off")), m); }, s => Notes(s, s.G.Seed[1]));
        Case("the Bag is open at the start", s => s.OpenBag(), null, Two);
        Case("something else saves meanwhile", s => s.Autosave = true, null, (s, r) => (r.Error is InvalidOperationException && r.Error.Message.Contains("Autosave"), "stops and says so"));
    }

    private static void Raids(Add Case, Action<bool, string> check)
    {
        // the raid itself: 7 turns, so all four moves have to come up. Polteageist's Cursed Body turns off the move just used.
        check(MenuPictures.Select(p => RaidMenu.Selected(Images.DecodeScreen(p)!)).SequenceEqual(new int?[] { 0, 1, 2, 3 }) && RaidMenu.Selected(Images.DecodeScreen(NoMenu)!) == null, "the raid's menu is recognised, with the selected entry");
        if (Environment.GetEnvironmentVariable("RAID_SHOTS") is { } shots)
        {
            var seen = Directory.GetFiles(shots, "*.jpg").Where(f => RaidMenu.Selected(Images.DecodeScreen(File.ReadAllBytes(f))!) != null).Select(Path.GetFileNameWithoutExtension).ToList();
            check(true, $"the menu is on these real pictures: {string.Join(", ", seen)}");
        }
        static (bool, string) Moves(Sim s, Result r) => (r.Error == null && Caught(s).Count == 1 && s.Raids == 1 && s.Used.Take(5).Distinct().Count() == 4, $"used moves {string.Join(" ", s.Used.Select(m => m + 1))}, refused {s.Refused} times");
        foreach (var how in new[] { "capture card", "memory" })
            foreach (var forgets in new[] { false, true })
                foreach (var cursed in new[] { false, true })
                    Case($"four moves by {how}{(forgets ? ", list opens at the first move" : ", list opens at the last move")}{(cursed ? ", used move disabled" : "")}",
                         s => (s.SeesMenu, s.MenuInMemory, s.ForgetsMove, s.CursedBody, s.RaidSpeed) = (how == "capture card", how == "memory", forgets, cursed, 0.03), c => c.HowMany = 1, Moves);
        Case("four moves, list doesn't go round", s => (s.SeesMenu, s.NoWrap, s.RaidSpeed) = (true, true, 0.03), c => c.HowMany = 1, (s, r) => { var (_, m) = Moves(s, r); return (r.Error == null && Caught(s).Count == 1 && s.Used.Distinct().Count() >= 3, m); });
        Case("four moves, an A gets lost at the menu", s => (s.SeesMenu, s.LoseA, s.RaidSpeed) = (true, 3, 0.03), c => c.HowMany = 1, Moves);
        Case("a disabled move without seeing the menu", s => (s.CursedBody, s.RaidSpeed) = (true, 0.03), c => c.HowMany = 1, (s, r) => { var (_, m) = Moves(s, r); return (r.Error == null && Caught(s).Count == 1 && s.Used.Distinct().Count() > 1, m); });
        Case("the memory always says menu", s => (s.StuckMemory, s.CursedBody, s.RaidSpeed) = (true, true, 0.03), c => c.HowMany = 1, (s, r) => { var (_, m) = Moves(s, r); return (r.Error == null && Caught(s).Count == 1, m); });
    }

    private static Sim SavedAs(this Sim s) { var view = (Sim)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Sim)); view.G = s.Saved; return view; }
}

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

/// <summary>
/// The egg box program against a made-up Switch: a sys-botbase that plays the menus of Sword / Shield or Brilliant Diamond /
/// Shining Pearl, the Nursery with an instant egg cheat, and EdiZon's overlay, and shows it all in the game's memory layout.
/// </summary>
static partial class EggTest
{
    /// <summary>EGG_PART=1..5, 8..11 or 14 runs one part, so the parts can run at the same time; each plays as a trainer of its own.</summary>
    private static readonly int Part = int.TryParse(Environment.GetEnvironmentVariable("EGG_PART"), out var n) ? n : 0;
    private static ushort Tid => (ushort)(12345 + Part);
    private static bool Runs(int part) => Part == 0 || Part == part;

    private enum At { Field, Talk, Hatch, Evolve, Menu, List, Boxes, Choice, Sure, Bye, SaveAsk, App, Camp, CampAsk, Pokemon, HeldMenu, Bag, BagItem, BagSaid }

    private sealed partial class Sim : IDisposable
    {
        public readonly bool Bd;
        public readonly List<PKM> Party = new();
        public readonly PKM?[][] Box;
        public readonly List<PKM> Released = new();
        public readonly List<string> Bad = new();
        public readonly bool[] Cheats = new bool[8];
        public readonly int Port;
        public int Messages = 2, OpenBox, Saves, ShinyEvery = 7, Given;
        /// <summary>The console's clock, and what the last spin was: how long, which way.</summary>
        public DateTime Clock = DateTime.Now;
        public bool ClockStuck, WrongZone;
        /// <summary>A clock that runs by itself, faster than the real one.</summary>
        public Func<DateTime>? Time;
        public int EggSpecies = 4, Spins, IgnoreSpins, Clocks;
        private double? _angle;
        private double _turned;
        private readonly Stopwatch _spinTime = new();
        private PKM? _evolving;
        public bool SameEgg, WritesFlag = true, WrongCode;
        /// <summary>Eggs go to the boxes even while the party has room.</summary>
        public bool ToBoxes;
        public int DropAfterHatched = -1, Hatched;

        private readonly TcpListener _l = new(IPAddress.Loopback, 0);
        private readonly object _lock = new();
        private readonly ConcurrentBag<TcpClient> _clients = new();
        private readonly HashSet<string> _down = new();
        private readonly Random _r = new(5);
        private At _at = At.Field;
        private int _n, _choice;
        private bool _atNursery = true, _inParty;
        private int _row, _col;
        private (bool Party, int Box, int Slot)? _held;
        // the PC's cursor: 0 = menu, 1 = change places, 2 = several; a group being marked, and one being held
        private int _mode;
        private (bool Party, int Row, int Col)? _mark;
        private List<(bool Party, int Box, int Slot)>? _group;
        private int _presses;
        /// <summary>Every so many presses at the PC, one of the D-pad gets lost.</summary>
        public int LoseEvery;
        /// <summary>The X menu's cursor, two rows of five: Pokémon is 1, the Pokémon Camp 6.</summary>
        public int MenuAt = 1;
        /// <summary>Whole columns moved to the party and back, and the ones released right in a box.</summary>
        public int Grabs, Returns, InBox;
        /// <summary>A hatching egg left the character a few steps beside the lady; only a long walk to the right leads back.</summary>
        private bool _away;
        private readonly Stopwatch _walk = new();
        public int Aways;
        private byte _flag = 1;
        private PKM? _first;
        public readonly SAV8SWSH Sw = new() { OT = "Tester", Language = 2, TID16 = Tid, SID16 = 54321, Version = GameVersion.SH };

        public Sim(bool bd)
        {
            Bd = bd;
            Box = Enumerable.Range(0, bd ? 40 : 32).Select(_ => new PKM?[30]).ToArray();
            if (!bd) _flag = 0; // Sword / Shield: an egg turns up after a step
            Party.Add(Make(false, false));
            FillBag();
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

        public PKM Make(bool egg, bool shiny)
        {
            PKM p = Bd ? new PB8() : new PK8();
            p.Species = egg ? (ushort)EggSpecies : (ushort)25;
            p.TID16 = Tid; p.SID16 = 54321;
            p.EncryptionConstant = (uint)_r.NextInt64(1, uint.MaxValue);
            do p.PID = (uint)_r.NextInt64(1, uint.MaxValue); while (p.IsShiny);
            if (shiny) CommonEdits.SetShiny(p);
            p.CurrentLevel = 1;
            p.OriginalTrainerName = "Tester";
            p.IsEgg = egg;
            if (egg) p.OriginalTrainerFriendship = 3;
            p.RefreshChecksum();
            return p;
        }

        // ---------------------------------------------------------------- buttons
        private void Press(string b)
        {
            _down.Add(b);
            if (_down.IsSupersetOf(new[] { "ZL", "ZR", "DDOWN" })) Bad.Add("opened the overlay");
            switch (_at)
            {
                case At.Field:
                    if (b == "X") _at = At.Menu;
                    else if (b == "A" && _atNursery && !_away)
                    {
                        if (EggOn) (_at, _n) = (At.Talk, Bd ? 1 : _flag == 1 ? 4 : 2);
                        else Bad.Add("A at the Nursery with the cheat off");
                    }
                    break;
                case At.Talk:
                    if (b is "A" or "B" && --_n <= 0) { _at = At.Field; if (b == "A" && (Bd || _flag == 1)) { GiveEgg(); if (!Bd) _flag = 0; } }
                    break;
                case At.Hatch:
                    if (b is "A" or "B" && --_n <= 0) _at = At.Field;
                    break;
                case At.Evolve:
                    if (b == "B" && _evolving != null) { Bad.Add("B stopped the evolution"); _evolving = null; _at = At.Field; }
                    else if (b == "A" && --_n <= 0)
                    {
                        if (_evolving == null) { _at = At.Field; break; }
                        Evolve(_evolving);
                        (_evolving, _n) = (null, 3);     // congratulations, Decorate
                    }
                    break;
                case At.Menu:
                    if (b is "DLEFT" or "DRIGHT") MenuAt = MenuAt / 5 * 5 + (MenuAt + (b == "DRIGHT" ? 1 : 4)) % 5;
                    else if (b is "DUP" or "DDOWN") MenuAt = (MenuAt + 5) % 10;
                    _at = b switch { "A" => MenuAt switch { 1 => ToParty(), 6 => At.Camp, _ => At.App }, "B" or "X" => At.Field, "R" => At.SaveAsk, _ => _at };
                    break;
                case At.App:
                    if (b == "B") _at = At.Menu;
                    break;
                case At.Camp:
                    if (b == "B") _at = At.CampAsk;
                    break;
                case At.CampAsk:
                    if (b == "B") _at = At.Camp; else if (b == "A") _at = At.Field;
                    break;
                case At.SaveAsk:
                    if (b == "A") { Saves++; _at = At.Field; } else if (b == "B") _at = At.Menu;
                    break;
                case At.List:
                    if (b == "R") { _at = At.Boxes; (_inParty, _row, _col, _mode, _mark, _group) = (false, 0, 0, 0, null, null); }
                    else if (b == "B") _at = At.Menu;
                    else if (b is "DUP" or "DDOWN") _who = (_who + (b == "DDOWN" ? 1 : Party.Count - 1)) % Party.Count;
                    else if (b == "A") (_at, _entry) = (At.Pokemon, 0);
                    break;
                case At.Pokemon:
                    if (b is "DUP" or "DDOWN") _entry = (_entry + (b == "DDOWN" ? 1 : 4)) % 5;
                    else if (b == "B" || b == "A" && _entry == 4) _at = At.List;
                    else if (b == "A" && _entry == 3) (_at, _entry) = (At.HeldMenu, 0);
                    else if (b == "A") Bad.Add("picked entry " + _entry + " of a party Pokémon");
                    break;
                case At.HeldMenu:
                    // Open your Bag, (with an item: Put it back, Give an item,) Back
                    var holds = Party[_who].HeldItem;
                    if (b is "DUP" or "DDOWN") _entry = (_entry + (b == "DDOWN" ? 1 : holds != 0 ? 3 : 1)) % (holds != 0 ? 4 : 2);
                    else if (b == "B" || b == "A" && _entry == (holds != 0 ? 3 : 1)) _at = At.List;
                    else if (b == "A" && _entry == 0) _at = At.Bag;
                    else if (b == "A" && _entry == 1) (_at, _afterSaid, _said) = (At.BagSaid, At.List, () => { Change(holds, 1); Party[_who].HeldItem = 0; Party[_who].RefreshChecksum(); });
                    else if (b == "A") Bad.Add("give an item to another one");
                    break;
                case At.Bag: InBag(b); break;
                case At.BagItem:
                    var item = Pouch[BagTab][BagAt[BagTab]].Item;
                    var words = BagTab is 5 or 8 ? new[] { "Use", "Cancel" } : BagTab == 0 || BagTab == 3 && item < 151 || item is 645 or 1606 or 1231 or 80 ? new[] { "Use", "Give", "Cancel" } : new[] { "Give", "Cancel" };
                    if (b is "DUP" or "DDOWN") _entry = (_entry + (b == "DDOWN" ? 1 : words.Length - 1)) % words.Length;
                    else if (b == "B" || b == "A" && words[_entry] == "Cancel") _at = At.Bag;
                    else if (b == "A" && words[_entry] == "Use") Bad.Add("used item " + item);
                    else if (b == "A") { if (Party[_who].HeldItem != 0) Bad.Add("swapped"); Give(); }
                    break;
                case At.BagSaid:
                    // as in the game: memory changes when the message is closed
                    if (b is "A" or "B") { _said?.Invoke(); (_said, _at) = (null, _afterSaid); }
                    break;
                case At.Boxes: if (ByEye) EyeBoxes(b); else Boxes(b); break;
                case At.Choice:
                    if (b == "DUP") _choice = (_choice + 5) % 6;
                    else if (b == "DDOWN") _choice = (_choice + 1) % 6;
                    else if (b == "B" || b == "A" && _choice == 5) _at = At.Boxes;
                    else if (b == "A" && _choice == 0) { _held = Here; _at = At.Boxes; }
                    else if (b == "A" && _choice == 4) (_at, _choice) = (At.Sure, 1);
                    else if (b == "A") Bad.Add("picked menu entry " + _choice);
                    break;
                case At.Sure:
                    if (b is "DUP" or "DDOWN") _choice ^= 1;
                    else if (b == "B" || b == "A" && _choice == 1) _at = At.Boxes;
                    else if (b == "A")
                    {
                        Released.Add(Get(Here)!);
                        if (!_inParty) InBox++;
                        Put(Here, null);
                        (_at, _n) = (At.Bye, Messages);
                    }
                    break;
                case At.Bye:
                    if (b is "A" or "B" && --_n <= 0) _at = At.Boxes;
                    break;
            }
        }

        // the Bag, opened from a party Pokémon's own menu. Every pouch remembers its place, and the Bag its pouch
        public readonly List<(int Item, int Count)>[] Pouch = Enumerable.Range(0, 9).Select(_ => new List<(int, int)>()).ToArray();
        public int BagTab, LoseInBag, Gives, WrongGives, Writes;
        public readonly int[] BagAt = new int[9];
        private int _who, _entry;
        private Action? _said;
        private At _afterSaid;
        private void FillBag()
        {
            void Add(int tab, params int[] items) => Pouch[tab].AddRange(items.Select(i => (i, 50)));
            Add(0, 17, 18, 19); Add(1, 1, 2, 3); Add(2, 55, 56); Add(3, 149, 150, 151, 152); Add(5, 328, 329); Add(6, 86, 87); Add(8, 78);
            Add(4, 645, 1606, 545, 1231, 135, 846, 541, 223, 1588, 640, 1111, 296, 1112, 50, 1113, 1110, 80, 1115, 1114, 1109, 276);
        }
        public int BagCount(int item) => Pouch.Sum(p => p.Where(x => x.Item == item).Sum(x => x.Count));
        private void Change(int item, int by)
        {
            var p = Pouch.First(q => q.Any(x => x.Item == item));
            var i = p.FindIndex(x => x.Item == item);
            p[i] = (item, p[i].Count + by);
            if (p[i].Count == 0) p.RemoveAt(i);
        }
        private void Give()
        {
            var (pk, item) = (Party[_who], Pouch[BagTab][BagAt[BagTab]].Item);
            Gives++;
            if (!AlcremieForms.IsSweet(item)) WrongGives++;
            if (pk.Species != (int)Species.Milcery) Bad.Add("an item given to another Pokémon");
            (_at, _afterSaid, _said) = (At.BagSaid, At.Bag, () =>
            {
                if (pk.HeldItem != 0) Change(pk.HeldItem, 1);
                Change(item, -1);
                pk.HeldItem = item; pk.RefreshChecksum();
                BagAt[BagTab] = Math.Clamp(BagAt[BagTab], 0, Math.Max(0, Pouch[BagTab].Count - 1));
            });
        }
        private void InBag(string b)
        {
            if (LoseInBag > 0 && b[0] == 'D' && ++_presses % LoseInBag == 0) return;
            var n = Pouch[BagTab].Count;
            switch (b)
            {
                case "DLEFT" or "DRIGHT": BagTab = (BagTab + (b == "DRIGHT" ? 1 : 8)) % 9; break;
                case "DUP" or "DDOWN" when n > 0: BagAt[BagTab] = (BagAt[BagTab] + (b == "DDOWN" ? 1 : n - 1)) % n; break;
                case "B": _at = At.List; break;
                case "A" when n > 0: (_at, _entry) = (At.BagItem, 0); break;
                case "X" or "Y": Bad.Add(b + " in the Bag"); break;
            }
        }

        private (bool Party, int Box, int Slot) Here => _inParty ? (true, 0, _row) : (false, OpenBox, _row * 6 + _col);
        private PKM? Get((bool Party, int Box, int Slot) p) => !p.Party ? Box[p.Box][p.Slot] : p.Slot < Party.Count ? Party[p.Slot] : null;
        private void Put((bool Party, int Box, int Slot) p, PKM? pk)
        {
            if (!p.Party) Box[p.Box][p.Slot] = pk;
            else if (pk == null) Party.RemoveAt(p.Slot);
            else if (p.Slot < Party.Count) Party[p.Slot] = pk;
            else Party.Add(pk);
        }

        private At ToParty() { _who = 0; return At.List; }

        private void Boxes(string b)
        {
            if (LoseEvery > 0 && b[0] == 'D' && ++_presses % LoseEvery == 0) return;
            switch (b)
            {
                case "Y" when _held == null && _group == null && _mark == null: _mode = (_mode + 1) % 3; break;
                case "Y": Bad.Add("Y while holding something"); break;
                case "DLEFT" or "DRIGHT" or "L" or "R" when _mark != null: Bad.Add("sideways while marking"); break;
                case "B" when _mark != null || _group != null: (_mark, _group) = (null, null); break;
                case "A" when _mark is { } m:
                    var (top, bottom) = (Math.Min(m.Row, _row), Math.Max(m.Row, _row));
                    _group = Enumerable.Range(top, bottom - top + 1).Select(r => _inParty ? (true, 0, r) : (false, OpenBox, r * 6 + _col)).Where(p => Get(p) != null).ToList();
                    (_mark, _row) = (null, top);
                    if (_group.Count == 0) _group = null;
                    break;
                case "A" when _group is { } g:
                    // a group needs free places in the same shape; the party has no gaps
                    var items = g.Select(p => Get(p)!).ToList();
                    var shift = _row - (g[0].Party ? g[0].Slot : g[0].Slot / 6);
                    var places = g.Select(p => (p.Party ? p.Slot : p.Slot / 6) + shift).Select(r => _inParty ? (true, 0, r) : (false, OpenBox, r * 6 + _col)).ToList();
                    if (_inParty && g[0].Party || g[0].Party && Party.Count == g.Count || places.Any(p => p.Item3 >= (_inParty ? 6 : 30) || Get(p) != null) || _inParty && places[0].Item3 > Party.Count) break;
                    if (g[0].Party) Party.RemoveRange(g[0].Slot, g.Count); else foreach (var p in g) Put(p, null);
                    for (var i = 0; i < items.Count; i++) Put(places[i], items[i]);
                    if (g.Count == 5) { if (_inParty) Grabs++; else Returns++; }
                    _group = null;
                    break;
                case "A" when _mode == 2: if (Get(Here) != null) _mark = (_inParty, _row, _col); break;
                case "A" when _mode == 1: Bad.Add("A in the change places mode"); break;
                case "DUP": if (_row == 0) Bad.Add("above the first row"); else _row--; break;
                case "DDOWN": if (_row == (_inParty ? 5 : 4)) Bad.Add("below the last row"); else _row++; break;
                case "DLEFT" or "DRIGHT":
                    var c = b == "DRIGHT" ? 1 : -1;
                    if (_inParty) (_inParty, _col, _row) = (false, c > 0 ? 0 : 5, Math.Min(_row, 4));
                    else if (_col + c is < 0 or > 5) (_inParty, _col) = (true, 0);
                    else _col += c;
                    break;
                case "R": OpenBox = (OpenBox + 1) % Box.Length; break;
                case "L": OpenBox = (OpenBox + Box.Length - 1) % Box.Length; break;
                case "B":
                    if (_held != null) _held = null; else _at = At.List;
                    break;
                case "A" when _held is { } from:
                    var (moving, there) = (Get(from)!, Get(Here));
                    if (from.Party && there == null && Party.Count == 1) { Bad.Add("the last party Pokémon"); break; }
                    if (there != null) { Put(Here, moving); Put(from, there); }
                    else { var to = Here; if (from.Party && to.Party) Bad.Add("party to an empty party slot"); Put(from, null); Put(to, moving); }
                    _held = null;
                    break;
                case "A" when Get(Here) != null: (_at, _choice) = (At.Choice, 0); break;
            }
        }

        private void GiveEgg()
        {
            if ((ToBoxes || Party.Count >= 6) && Box.All(b => b.All(p => p != null))) return;
            var egg = SameEgg && _first != null ? _first.Clone() : Make(true, ++Given % ShinyEvery == 0);
            _first ??= egg.Clone();
            if (SameEgg) Given++;
            if (Party.Count < 6 && !ToBoxes) { Party.Add(egg); return; }
            for (var i = 0; i < Box.Length; i++)
            {
                var b = Box[(OpenBox + i) % Box.Length];
                if (Array.IndexOf(b, null) is >= 0 and var s) { b[s] = egg; return; }
            }
        }

        private bool EggOn => Cheats[3];

        // the left stick going round, one position after another
        private void Spin(int x, int y)
        {
            if (x == 0 && y == 0)
            {
                var (turned, seconds) = (_turned, _spinTime.Elapsed.TotalSeconds / EggInput.SpinSpeed);
                (_angle, _turned) = (null, 0);
                if (_at != At.Field || Math.Abs(turned) < 4 * Math.PI) return;
                Spins++;
                if (IgnoreSpins-- > 0) return;
                var ready = Party.Where(p => p.Species == (int)Species.Milcery && !p.IsEgg && AlcremieForms.IsSweet(p.HeldItem)).ToList();
                if (ready.Count > 1) Bad.Add("two Milcery with a sweet");
                if (ready.Count == 0) return;
                (_evolving, _at, _n, _cw, _long) = (ready[0], At.Evolve, 4, turned > 0, seconds);
                _hour = (Time?.Invoke() ?? (WrongZone ? Clock.AddHours(12) : Clock)).Hour;
                return;
            }
            var a = Math.Atan2(x, y);
            if (_angle is { } was) _turned += Math.IEEERemainder(a - was, 2 * Math.PI);
            else _spinTime.Restart();
            _angle = a;
        }

        private bool _cw;
        private double _long;
        private int _hour;

        /// <summary>The game's rules, written down here a second time.</summary>
        private void Evolve(PKM p)
        {
            var h = _hour;
            var day = h is >= 6 and < 19;
            var form = !_cw && _long > 10 && h == 19 ? 8
                : day ? _long < 5 ? _cw ? 0 : 1 : _cw ? 7 : 6
                : _long < 5 ? _cw ? 2 : 5 : _cw ? 4 : 3;
            var sweet = GameInfo.GetStrings("en").itemlist[p.HeldItem];
            p.Species = (ushort)Species.Alcremie;
            p.Form = (byte)form;
            ((IFormArgument)p).FormArgument = (uint)Array.IndexOf(new[] { "Strawberry Sweet", "Berry Sweet", "Love Sweet", "Star Sweet", "Clover Sweet", "Flower Sweet", "Ribbon Sweet" }, sweet);
            p.HeldItem = 0;
            p.RefreshChecksum();
        }

        private void Stick(string stick, int x, int y)
        {
            if (stick == "LEFT") Spin(x, y);
            if (x > 0 && y > 0) _walk.Restart();
            else { if (x == 0 && y == 0 && _walk.IsRunning && _walk.Elapsed.TotalSeconds / EggInput.Speed > 1.4) _away = false; _walk.Reset(); }
            if (stick != "LEFT" || x == 0 && y == 0) return;
            if (_at != At.Field) return;
            if (Party.Any(p => p.Species == (int)Species.Milcery && !p.IsEgg && p.HeldItem > 0)) _atNursery = false;
            if (Bd) _atNursery = false; // Sword / Shield: walks beside the counter
            else if (EggOn && !WrongCode) _flag = 1;
            foreach (var p in Party.Where(p => p.IsEgg))
            {
                if (_r.Next(3) == 0) continue;
                if (p.OriginalTrainerFriendship > 0) { p.OriginalTrainerFriendship--; p.RefreshChecksum(); continue; }
                p.IsEgg = false;
                p.RefreshChecksum();
                (_at, _n) = (At.Hatch, 3);
                if (!Bd) { _away = true; Aways++; }
                if (++Hatched == DropAfterHatched) _ = Task.Run(Drop);
                break;
            }
        }

        // ---------------------------------------------------------------- memory
        private static byte[] Raw(PKM? pk, bool bd)
        {
            pk ??= bd ? new PB8() : new PK8();
            var b = new byte[pk.SIZE_PARTY];
            pk.WriteEncryptedDataParty(b);
            return b;
        }

        private static void Copy(byte[] part, ulong partAt, byte[] to, ulong toAt)
        {
            for (var i = 0; i < part.Length; i++)
                if (partAt + (ulong)i >= toAt && partAt + (ulong)i < toAt + (ulong)to.Length) to[partAt + (ulong)i - toAt] = part[i];
        }

        private const uint BoxStart = 0x45075880, PartyStart = BoxStart + 32 * 30 * 0x158 + 0x1000;
        private static bool Overlap(ulong a, int n, ulong b, int m) => a < b + (ulong)m && b < a + (ulong)n;

        private byte[] Heap(ulong at, int n)
        {
            var d = new byte[n];
            void Show(uint a, byte[] b) { if (Overlap(a, b.Length, at, n)) Copy(b, a, d, at); }
            if (at >= BoxStart && at < PartyStart)
                for (var i = (int)(at - BoxStart) / 0x158; i < 960 && BoxStart + (uint)i * 0x158 < at + (ulong)n; i++) Show(BoxStart + (uint)i * 0x158, Raw(Box[i / 30][i % 30], false));
            foreach (var (tab, start) in new[] { (0, 0x45067A98u), (1, 0x45067B88u), (2, 0x45067C00u), (3, 0x45067C50u), (4, 0x45067D90u), (5, 0x45068628u), (6, 0x45068970u) })
                Show(start, Pouch[tab].SelectMany(x => BitConverter.GetBytes((uint)(x.Item | x.Count << 15))).ToArray());
            Show(PokeDataOffsets.TrainerDataOffset, Sw.MyStatus.Data.ToArray());
            Show(PokeDataOffsets.TextSpeedOffset, new byte[] { 2 });
            Show(PokeDataOffsets.CurrentBoxOffset, new[] { (byte)OpenBox });
            Show(PokeDataOffsets.OverworldOffset, new[] { (byte)(_at == At.Field ? 1 : 0) });
            Show(PokeDataOffsets.GetDaycareEggIsReadyOffset(SwordShieldDaycare.Route5), new[] { Flag });
            return d;
        }

        private byte Flag => Bd && EggOn && WritesFlag ? _flag = 1 : _flag;

        // Brilliant Diamond: objects at made-up addresses, linked the way the game links them
        private const ulong O = 0x2100000000;
        private byte[] Absolute(ulong at, int n)
        {
            var d = new byte[n];
            void Ptr(ulong a, ulong to) { if (Overlap(a, 8, at, n)) Copy(BitConverter.GetBytes(to), a, d, at); }
            void Show(ulong a, byte[] b) { if (Overlap(a, b.Length, at, n)) Copy(b, a, d, at); }
            if (!Bd)
            {
                // Sword / Shield's live party: six pointers and their count
                Ptr(O + 0x390, O + 0x20000);
                Show(O + 0x20088, BitConverter.GetBytes(Party.Count));
                for (ulong i = 0; i < 6; i++)
                {
                    var o = O + 0x21000 + i * 0x1000;
                    Ptr(O + 0x20058 + 8 * i, o); Ptr(o + 0x58, o + 0xD0);
                    if (Overlap(o + 0xD0, 0x148, at, n)) Show(o + 0xD0, Raw((int)i < Party.Count ? Party[(int)i] : null, false)[..0x148]);
                }
                return d;
            }
            Ptr(O + 0xB8, O + 0x1000); Ptr(O + 0x1000 + 0x10, O + 0x2000);
            var save = O + 0x2000;
            Ptr(save + 0x808, O + 0x4000); Ptr(O + 0x4000 + 0x10, O + 0x5000);
            Ptr(save + 0xA0, O + 0x6000);
            Ptr(save + 0xE0, O + 0x7000);
            Show(O + 0x7000 + 0x10, BitConverter.GetBytes(6)); Show(O + 0x7000 + 0x14, Encoding.Unicode.GetBytes("Tester"));
            Show(save + 0xE8, BitConverter.GetBytes((uint)(Tid | 54321 << 16)));
            Show(save + 0xA8, new byte[] { 2 }); Show(save + 0xAC, new byte[] { 2 });
            Show(save + 0x460, new byte[] { Flag, 7, 7, 7, 7, 7, 7, 7 });
            Ptr(O + 0x8000 + 0xB8, O + 0x9000);
            Show(O + 0x9000 + 0x18, new[] { (byte)(_at == At.Hatch ? 9 : 0) });
            for (ulong i = 0; i < 6; i++)
            {
                var m = O + 0x10000 + i * 0x1000;
                Ptr(O + 0x5000 + 0x20 + 8 * i, m); Ptr(m + 0x20, m + 0x100); Ptr(m + 0x100 + 0x18, m + 0x200);
                if (Overlap(m + 0x220, 0x148, at, n)) Show(m + 0x220, Raw((int)i < Party.Count ? Party[(int)i] : null, true)[..0x148]);
            }
            for (ulong b = 0; b < 40; b++)
            {
                Ptr(O + 0x6000 + 0x20 + 8 * b, O + 0x100000 + b * 0x10000);
                if (!Overlap(O + 0x100000 + b * 0x10000, 0x10000, at, n)) continue;
                for (ulong s = 0; s < 30; s++)
                {
                    var slot = O + 0x100000 + b * 0x10000 + 0x1000 + s * 0x400;
                    Ptr(O + 0x100000 + b * 0x10000 + 0x20 + 8 * s, slot);
                    if (Overlap(slot + 0x20, 0x148, at, n)) Show(slot + 0x20, Raw(Box[b][s], true)[..0x148]);
                }
            }
            return d;
        }

        private byte[] Main(ulong at, int n)
        {
            var d = new byte[n];
            if (!Bd) Copy(BitConverter.GetBytes(EggOn && WritesFlag ? 0xD503201Fu : 0x7102D53F), 0x14015C4, d, at);
            if (!Bd) Copy(BitConverter.GetBytes(O), 0x28ED6C8, d, at);
            Copy(BitConverter.GetBytes(O), 0x4C64DC0, d, at);
            Copy(BitConverter.GetBytes(O + 0x8000), 0x4C59B50, d, at);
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
                            case "getTitleID": W(Bd ? "0100000011D90000" : "01008DB008C2C000"); break;
                            case "getVersion": W("2.5"); break;
                            case "game": W(Bd ? "1.3.0" : "1.3.2"); break;
                            case "press": Press(p[1]); break;
                            case "release": _down.Remove(p[1]); break;
                            case "click": Press(p[1]); _down.Remove(p[1]); break;
                            case "detachController": _down.Clear(); break;
                            case "setStick": Stick(p[1], int.Parse(p[2]), int.Parse(p[3])); break;
                            case "peek": W(Convert.ToHexString(Heap(Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekMain": W(Convert.ToHexString(Main(Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekAbsolute": W(Convert.ToHexString(Absolute(Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekAbsoluteMulti":
                                W(string.Concat(Enumerable.Range(0, p.Length / 2).Select(i => Convert.ToHexString(Absolute(Hex(p[1 + 2 * i]), int.Parse(p[2 + 2 * i])))))); break;
                            case "getSwitchTime": W(Convert.ToHexString(BitConverter.GetBytes(new DateTimeOffset(Clock).ToUnixTimeSeconds()))); break;
                            case "setSwitchTime":
                                Clocks++;
                                if (!ClockStuck) Clock = DateTimeOffset.FromUnixTimeSeconds(long.Parse(p[1])).LocalDateTime;
                                W("01"); break;
                            case "poke" when Hex(p[1]) is >= BoxStart and < PartyStart and var to:
                                var (n, data) = ((int)(to - BoxStart) / 0x158, Convert.FromHexString(p[2][2..]));
                                Writes++;
                                if ((to - BoxStart) % 0x158 != 0 || data.Length != 0x148) Bad.Add("a write across box slots");
                                else if (_at != At.Field) Bad.Add("a box written while something is open");
                                else
                                {
                                    var now = new PK8(data.ToArray());
                                    if (Box[n / 30][n % 30] is not { } had || EggSession.Key(had) != EggSession.Key(now) || !now.ChecksumValid) Bad.Add("another Pokémon written into a box");
                                    else { had.HeldItem = now.HeldItem; had.RefreshChecksum(); if (Raw(had, false)[..0x148] is var r2 && !r2.SequenceEqual(data)) Bad.Add("more than the item was changed: " + string.Join(" ", Enumerable.Range(0, 0x148).Where(i => new PK8(r2.ToArray()).Data[i] != now.Data[i]).Select(i => $"{i:X}"))); }
                                }
                                break;
                            case "poke": if (Hex(p[1]) == PokeDataOffsets.GetDaycareEggIsReadyOffset(SwordShieldDaycare.Route5)) _flag = Convert.FromHexString(p[2][2..])[0]; break;
                            case "pokeAbsolute": if (Hex(p[1]) == O + 0x2460) _flag = Convert.FromHexString(p[2][2..])[0]; break;
                            case "pointerAll":
                                var j = p.Skip(1).Select(long.Parse).ToArray();
                                var a = BinaryPrimitives.ReadUInt64LittleEndian(Main((ulong)j[0], 8));
                                for (var i = 1; i < j.Length - 1; i++) a = BinaryPrimitives.ReadUInt64LittleEndian(Absolute(a + (ulong)j[i], 8));
                                W((a + (ulong)j[^1]).ToString("X16")); break;
                        }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        }

        public void Fill(int box, int upTo = 30) { for (var i = 0; i < upTo; i++) Box[box][i] = Make(false, false); }
    }

    /// <summary>Reads a real Switch's open game the way the egg box program does. No button, no write.</summary>
    public static async Task Read(Action<bool, string> check)
    {
        using var session = new SysBotSession(Environment.GetEnvironmentVariable("EGG_IP")!, 6000, controller: false);
        var title = session.TitleId();
        Console.WriteLine($"   open: {title ?? "no game"}, update {session.GameVersionText()}");
        var bd = title is "0100000011D90000" or "010018E011D92000";
        if (!bd && title is not ("0100ABF008968000" or "01008DB008C2C000")) { Console.WriteLine("   not Sword/Shield or BD/SP - nothing to check"); return; }
        var state = new PokeBotState(new BotConnection(session, "Switch"), bd ? PokeRoutineType.BDSP_EggBot : PokeRoutineType.SWSH_EggBot, l => { });
        var hub = new PokeBotHub<PK8>(new PokeBotHubConfig());
        PokeRoutineExecutorBase bot = bd ? new EggBoxBotBDSP(state, hub) : new EggBoxBotSWSH(state, hub);
        if (bot is EggBoxBotBDSP b) await b.IdentifyTrainer(default); else await ((EggBoxBotSWSH)bot).IdentifyTrainer(default);
        var game = (IEggGame)bot;
        var t = Stopwatch.StartNew();
        var party = await game.ReadParty(default);
        check(party.Count is >= 1 and <= 6, $"party: {string.Join(", ", party.Select(p => (p.IsEgg ? "Egg of " : "") + (Species)p.Species))} ({t.ElapsedMilliseconds} ms)");
        t.Restart();
        await game.ReadParty(default);
        Console.WriteLine($"   party again: {t.ElapsedMilliseconds} ms");
        t.Restart();
        var n = 0;
        var eggs = new List<string>();
        for (var i = 0; i < game.Boxes; i++)
        {
            var box = await game.ReadBox(i, default);
            n += box.Count(p => p != null);
            for (var j = 0; j < 30; j++) if (box[j] is { IsEgg: true } e) eggs.Add($"   egg in box {i + 1}, slot {j + 1}: species {e.Species}, {e.OriginalTrainerFriendship} cycles{(e.IsShiny ? ", SHINY" : "")}, {EggSession.Key(e):X16}");
        }
        check(true, $"{game.Boxes} boxes: {n} Pokémon and eggs ({t.ElapsedMilliseconds} ms)");
        for (var i = 0; n <= 100 && i < game.Boxes; i++)
            foreach (var (p, j) in (await game.ReadBox(i, default)).Select((p, j) => (p, j)))
                if (p is { IsEgg: false }) Console.WriteLine($"   box {i + 1}, slot {j + 1}: {(Species)p.Species}{(p.IsShiny ? " SHINY" : "")}, Lv. {p.CurrentLevel}, met as egg: {p.WasEgg}, {EggSession.Key(p):X16}");
        foreach (var e in eggs) Console.WriteLine(e);
        foreach (var p in await game.ReadParty(default)) Console.WriteLine($"   in the party: species {p.Species}, egg {p.IsEgg}, {p.OriginalTrainerFriendship} cycles, {EggSession.Key(p):X16}, PID {p.PID:X8}, holds {p.HeldItem}");
        Console.WriteLine($"   open box: {(await game.CurrentBox(default) is { } o ? o + 1 : "unknown")}, overworld: {await game.InOverworld(default)}");
    }

    /// <summary>The real thing on the Switch at EGG_IP: the first ALC_FORMS forms from plain Milcery. Only with the user's OK.</summary>
    public static async Task Evolve(Action<bool, string> check)
    {
        var said = Stopwatch.StartNew();
        void Say(string l) => Console.WriteLine($"   {said.Elapsed.TotalSeconds,6:0.0} s  {l}");
        using var session = new SysBotSession(Environment.GetEnvironmentVariable("EGG_IP")!, 6000);
        var hub = new PokeBotHub<PK8>(new PokeBotHubConfig());
        hub.Config.Folder.EncounterLogFile = "";
        hub.Config.SWSH_Alcremie = new AlcremieSettings { Milcery = MilceryChoice.Plain_only, HowManyForms = int.Parse(Environment.GetEnvironmentVariable("ALC_FORMS") ?? "1") };
        var bot = new EggBoxBotSWSH(new PokeBotState(new BotConnection(session, "Switch"), PokeRoutineType.SWSH_AlcremieBot, Say), hub, evolve: true);
        string? summary = null;
        bot.Done += x => summary = x;
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        try { await bot.MainLoop(stop.Token); }
        catch (Exception e) { Say($"STOPPED: {e.GetType().Name}: {e.Message}"); }
        check(summary != null, "finished: " + summary);
        if (session.GetTime() is { } t) check(Math.Abs(t - DateTimeOffset.Now.ToUnixTimeSeconds()) < 120, $"the Switch's clock: {DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime}");
    }

    public static void Run(Action<bool, string> check)
    {
        var s = AppSettings.Current;
        var c = EncounterBotService.Config;
        var notify = s.NotifyShiny;
        s.NotifyShiny = false;
        s.SwitchConnection = "WiFi";
        (EggInput.Speed, EggInput.SpinSpeed) = (0.02, 0.1);
        var (sw, bd, alc, lang) = (c.SWSH_Eggs, c.BDSP_Eggs, c.SWSH_Alcremie, (c.ScreenDetection, c.ConsoleLanguage));
        (c.ScreenDetection, c.ConsoleLanguage) = (ScreenDetectionMode.ConsoleLanguageSpecific, ConsoleLanguageParameter.English);
        var tally = Path.Combine(EncounterBotService.Folder, "hunt_encounters.csv");
        var tallyWas = File.Exists(tally) ? File.ReadAllBytes(tally) : null;
        var csv = c.Folder.EncounterLogFile;
        c.Folder.EncounterLogFile = "";
        var shield = GameCatalog.All.First(g => g.Id == "sw_shield");
        var diamond = GameCatalog.All.First(g => g.Id == "sw_bd");
        var lines = new ConcurrentQueue<string>();
        void Logged(string l) { lines.Enqueue(l); Console.WriteLine("   bot: " + l); }
        Exception? failure = null;
        var clock = Stopwatch.StartNew();
        void Stopped(Game g, Exception? e) => failure = e;
        EncounterBotService.Logged += Logged;
        EncounterBotService.Stopped += Stopped;
        void Forget() { if (Directory.Exists(EggSession.Folder)) foreach (var f in Directory.GetFiles(EggSession.Folder, $"*-{Tid}54321.json")) File.Delete(f); }

        // the parts that run at the same time share one settings file
        static void Shared(Action a) { for (var i = 0; ; i++) try { a(); return; } catch (IOException) when (Part > 0 && i < 40) { Thread.Sleep(25 + 13 * Part); } }

        Exception? Go(Sim sim, int seconds = 240, Func<bool>? stopWhen = null, bool evolve = false)
        {
            lines.Clear();
            failure = null;
            Shared(() => EncounterBotService.Start(sim.Bd ? diamond : shield, sim.Bd ? PokeRoutineType.BDSP_EggBot : evolve ? PokeRoutineType.SWSH_AlcremieBot : PokeRoutineType.SWSH_EggBot, "127.0.0.1", sim.Port));
            var t = Stopwatch.StartNew();
            while (EncounterBotService.IsRunning && t.Elapsed.TotalSeconds < seconds && stopWhen?.Invoke() != true) Thread.Sleep(20);
            if (EncounterBotService.IsRunning) { EncounterBotService.Stop(wait: true); if (stopWhen == null) failure = new TimeoutException("test timeout"); }
            return failure;
        }

        // what must be true after every finished run
        void Finished(string name, Sim sim, List<PKM> own, Exception? e, int eggs, int given = 0)
        {
            var all = Own(sim);
            Console.WriteLine($"   {name}: {clock.Elapsed.TotalSeconds:0.0} s so far");
            check(e == null && lines.Any(l => l.StartsWith($"Finished: {eggs} eggs collected")), $"{name}: finishes ({e?.Message ?? lines.LastOrDefault(l => l.StartsWith("Finished"))})");
            check(sim.Given == (given == 0 ? eggs : given), $"{name}: collected as many as it should ({sim.Given})");
            check(own.All(all.Contains) && all.Count == own.Count + eggs, $"{name}: all the eggs and the user's own Pokémon are there ({all.Count})");
            check(sim.Released.Count == 0 && sim.Saves > 0 && sim.Cheats[3], $"{name}: nothing released, the game saved, the cheat left alone");
            check(sim.Bad.Count == 0, $"{name}: no wrong button" + (sim.Bad.Count > 0 ? ": " + string.Join(", ", sim.Bad.Distinct()) : ""));
        }
        static List<PKM> Own(Sim sim) => sim.Party.Concat(sim.Box.SelectMany(b => b).OfType<PKM>()).ToList();
        static string Placement(Sim sim, List<PKM> own) => string.Join(",", own.Select(p => Array.FindIndex(sim.Box, b => b.Contains(p)) + ":" + Array.FindIndex(sim.Box, b => b.Contains(p)) switch { var b and >= 0 => Array.IndexOf(sim.Box[b], p), _ => -1 }));

        try
        {
            // ---- Shield: until every box is full
            Forget();
            if (Runs(1))
            {
            c.SWSH_Eggs = new EggBoxSettings();
            using (var sim = new Sim(false) { OpenBox = 30, ToBoxes = true, MenuAt = 3 })
            {
                for (var b = 0; b < 32; b++) sim.Fill(b, b == 30 ? 14 : b == 31 ? 21 : 30);
                sim.Box[3][4] = sim.Make(true, false);                    // the user's own egg stays an egg
                sim.Box[31][2] = sim.Make(false, true);
                sim.Cheats[3] = true;
                var own = Own(sim);
                var e = Go(sim);
                Finished("Shield, all boxes", sim, own, e, 25);
            }
            }

            // ---- Shield: a number of eggs, once more, and full boxes
            Forget();
            if (Runs(2))
            {
            c.SWSH_Eggs = new EggBoxSettings { MaxEggs = 8 };
            using (var sim = new Sim(false) { ShinyEvery = 6 })
            {
                sim.Cheats[3] = true;
                var own = Own(sim);
                Finished("Shield, 8 eggs", sim, own, Go(sim), 8);
                var got = sim.Make(true, true);
                sim.Box[20][0] = got;
                own = Own(sim);
                Finished("Shield, 8 more", sim, own, Go(sim), 8, 16);
                // stopped, and gone on with
                own = Own(sim);
                c.SWSH_Eggs.MaxEggs = 12;
                Go(sim, stopWhen: () => sim.Given >= 21);
                var e = Go(sim);
                check(lines.Any(l => l.StartsWith("Going on collecting")), "Shield: goes on after a stop");
                Finished("Shield, stopped in between", sim, own, e, 12, 28);
                for (var b = 0; b < 32; b++) for (var i = 0; i < 30; i++) if (sim.Box[b][i] == null) sim.Box[b][i] = sim.Make(false, false);
                own = Own(sim);
                e = Go(sim);
                check(e is EggStopException && e.Message.StartsWith("Every box is full already") && sim.Given == 28 && Placement(sim, own) == Placement(sim, Own(sim)), "Shield: full boxes are left as they are");
            }
            // a run saved by a version that also hatched, stopped while hatching: a new one starts
            Forget();
            using (var sim = new Sim(false))
            {
                sim.Cheats[3] = true;
                var old = sim.Make(true, false);
                sim.Box[0][0] = old;
                Directory.CreateDirectory(EggSession.Folder);
                File.WriteAllText(Path.Combine(EggSession.Folder, $"01008DB008C2C000-{Tid:00000}54321.json"),
                    $"{{\"At\":2,\"Started\":\"2026-12-22T17:20:00\",\"Before\":[1],\"Mine\":[{EggSession.Key(old)}],\"Collected\":950,\"Hatched\":40,\"Homes\":[{{\"Key\":5,\"Box\":1,\"Slot\":2}}],\"HatchCheatOn\":true}}");
                c.SWSH_Eggs.MaxEggs = 3;
                Finished("Shield, after an older version's run", sim, Own(sim), Go(sim), 3);
            }
            }

            // ---- eggs that hatch in the party while others are collected, and a dropped connection
            Forget();
            if (Runs(3))
            {
            c.SWSH_Eggs = new EggBoxSettings { MaxEggs = 25 };
            using (var sim = new Sim(false) { ShinyEvery = 6, DropAfterHatched = 2 })
            {
                sim.Cheats[3] = true;
                Finished("Shield, hatching while collecting", sim, Own(sim), Go(sim), 25);
                check(sim.Hatched > 0 && lines.Count(l => l.StartsWith("An egg in your party hatched")) == sim.Hatched, $"Shield: the {sim.Hatched} that hatched from the walking are named, each once");
                check(lines.Any(l => l.StartsWith("Nobody answers")), "Shield: walks back to the lady after an egg hatched in the party");
                check(lines.Any(l => l.StartsWith("Reconnected")), "Shield: goes on after a dropped connection");
            }
            }

            // ---- mistakes in the setup
            Forget();
            if (Runs(5))
            {
            using (var sim = new Sim(false) { SameEgg = true })
            {
                c.SWSH_Eggs = new EggBoxSettings();
                sim.Cheats[3] = true;
                var e = Go(sim);
                check(e is EggStopException && e.Message.Contains("same egg"), "a cheat that copies one egg is noticed");
            }
            Forget();
            using (var sim = new Sim(false))
            {
                check(Go(sim, 60) is EggStopException e2 && e2.Message.Contains("never had an egg ready"), "a cheat that's off is noticed");
            }
            Forget();
            using (var sim = new Sim(false) { WrongCode = true, WritesFlag = false })
            {
                sim.Cheats[3] = true;
                check(Go(sim, 60) is EggStopException e && e.Message.Contains("wrong for your game") && sim.Given == 0, "a cheat with the wrong addresses is noticed");
            }
            }

            // ---- Brilliant Diamond
            Forget();
            if (Runs(4))
            {
            c.BDSP_Eggs = new EggBoxSettings { MaxEggs = 23 };
            using (var sim = new Sim(true) { OpenBox = 5 })
            {
                for (var b = 0; b < 5; b++) sim.Fill(b);
                sim.Fill(5, 25);
                sim.Cheats[3] = true;
                var own = Own(sim);
                var e = Go(sim);
                // counted after each talk, and this made-up man hands out many eggs in one
                check(sim.Given is >= 23 and < 40, $"Brilliant Diamond: stops soon after 23 ({sim.Given})");
                Finished("Brilliant Diamond", sim, own, e, sim.Given);
            }
            }

            // ---- the Alcremie forms bot
            static string Order(Sim sim, int box) => string.Join(" ", Enumerable.Range(0, 63).Select(i => sim.Box[box + i / 30][i % 30] is { IsShiny: true } p && AlcremieForms.Of(p) == i ? "ok" : (i + 1) + "?").Distinct());
            if (Runs(8))
            {
            check(AlcremieForms.Count == 63 && Enumerable.Range(0, 7).Select(AlcremieForms.Item).Distinct().Count() == 7,
                "Alcremie: 63 forms, seven different sweets: " + string.Join(", ", Enumerable.Range(0, 7).Select(i => $"{AlcremieForms.Sweets[i]} {AlcremieForms.Item(i)}")));
            check(Enumerable.Range(0, 7).All(i => new SAV8SWSH().Inventory.Pouches.Single(p => p.Type == InventoryType.Items).GetAllItems().Contains((ushort)AlcremieForms.Item(i))), "Alcremie: the sweets belong to Other Items");
            // too few for all 63, then the first one, then seven, with sweets from the game's memory
            c.SWSH_Alcremie = new AlcremieSettings { Milcery = MilceryChoice.Shiny_only, Sweets = SweetSource.In_the_game_memory };
            using (var sim = new Sim(false) { EggSpecies = (int)Species.Milcery })
            {
                sim.Fill(0, 20);
                sim.Box[1][3] = sim.Make(false, true);
                var own = Own(sim);
                for (var i = 0; i < 7; i++) { var p = sim.Make(true, true); p.IsEgg = false; p.RefreshChecksum(); sim.Box[1][10 + i] = p; }
                var few = Go(sim, evolve: true);
                check(few is EggStopException && few.Message.Contains("There are 7 shiny Milcery") && few.Message.Contains("63 are needed") && sim.Spins == 0 && sim.Clocks == 0, $"Alcremie: too few Milcery, nothing done ({few?.Message})");
                c.SWSH_Alcremie.HowManyForms = 1;
                var e = Go(sim, evolve: true);
                check(e == null && sim.Spins == 1, $"Alcremie: just one form ({e?.Message ?? lines.LastOrDefault(l => l.StartsWith("Finished"))})");
                c.SWSH_Alcremie.HowManyForms = 7;
                e = Go(sim, evolve: true);
                var at = Array.FindIndex(sim.Box, b => b.Any(p => p?.Species == (int)Species.Alcremie));
                check(e == null && sim.Spins == 7 && Enumerable.Range(0, 7).All(i => AlcremieForms.Of(sim.Box[at][i]) == i), $"Alcremie: the one from before was recognized, seven forms are in box {at + 1} ({e?.Message ?? lines.LastOrDefault(l => l.StartsWith("Finished"))})");
                check(own.All(p => Own(sim).Contains(p)) && own.All(p => p.HeldItem == 0) && sim.Gives == 0 && sim.Writes == 7 && sim.Bad.Count == 0, "Alcremie: sweets from memory, the Bag never opened; the user's own Pokémon are untouched, no wrong button " + string.Join(", ", sim.Bad.Distinct()));
            }
            }
            foreach (var third in new[] { 0, 1, 2 }.Where(t => Runs(9 + t)))
            {
            // all 63 (a third in each part, the others finished before), shinies all over the boxes, a full set of the user's own around them, stopped in between
            c.SWSH_Alcremie = new AlcremieSettings { Milcery = MilceryChoice.Shiny_only };
            using (var sim = new Sim(false) { EggSpecies = (int)Species.Milcery, OpenBox = 6, IgnoreSpins = 1, MenuAt = 8, BagTab = new[] { 0, 5, 3 }[third], LoseInBag = third == 1 ? 40 : 0 })
            {
                if (third == 1) sim.Pouch[6].Clear();
                var before = sim.Pouch.Select(p => p.ToArray()).ToArray();
                PKM Shiny() { var p = sim.Make(true, true); p.IsEgg = false; p.RefreshChecksum(); return p; }
                sim.Fill(0, 12);
                sim.Party.Add(sim.Make(false, false));
                sim.Box[2][29] = sim.Make(false, true);
                sim.Box[4][3] = sim.Make(true, true);        // a shiny egg isn't touched
                var own = Own(sim);
                // not shiny, and one that holds something of its own: neither is touched
                var plain = sim.Make(true, false); (plain.IsEgg, plain.Species) = (false, (ushort)Species.Milcery); plain.RefreshChecksum(); sim.Box[3][0] = plain; own.Add(plain);
                var holds = Shiny(); holds.HeldItem = 50; holds.RefreshChecksum(); sim.Box[3][1] = holds; own.Add(holds);
                for (var i = 0; i < 63; i++)
                {
                    if (i / 21 == third) continue;
                    var p = Shiny();
                    (p.Species, p.Form, ((IFormArgument)p).FormArgument) = ((ushort)Species.Alcremie, (byte)(i / 7), (uint)(i % 7));
                    p.RefreshChecksum();
                    sim.Box[5 + i / 30][i % 30] = p;
                }
                for (var i = 0; i < 22; i++) { var (b, at) = (5 + i % 7, i * 11 % 30); if (sim.Box[b].All(p => p != null)) b = 9; while (sim.Box[b][at] != null) at = (at + 1) % 30; sim.Box[b][at] = Shiny(); }
                var was = Placement(sim, own);
                Go(sim, stopWhen: () => sim.Spins == 5, evolve: true);
                var e = Go(sim, 100, evolve: true);
                check(e == null && lines.Any(l => l.StartsWith("Finished: all 63")), $"Alcremie: finishes after a stop in the middle ({e?.Message ?? lines.LastOrDefault(l => l.StartsWith("Finished"))})");
                check(Order(sim, 5) == "ok", "Alcremie: all 63 forms are in boxes 6 to 8, in Serebii's order " + Order(sim, 5));
                check(sim.Box.SelectMany(b => b).Count(p => p?.Species == (int)Species.Milcery && !p.IsEgg) == 3, "Alcremie: one Milcery is left");
                check(Placement(sim, own) == was && own.All(p => p.HeldItem == (p == holds ? 50 : 0)), "Alcremie: the user's own Pokémon, a plain Milcery and one that holds something are as they were");
                check(Math.Abs((sim.Clock - DateTime.Now).TotalMinutes) < 5, "Alcremie: the clock is right again");
                check(before.SelectMany(p => p).All(x => sim.BagCount(x.Item) == x.Count - (AlcremieForms.IsSweet(x.Item) ? 3 : 0)) && sim.Writes == 0,
                    $"Alcremie: three of each sweet came from the Bag, everything else is back in it, nothing written in memory ({sim.Gives} given, {sim.WrongGives} wrong at first)");
                check(sim.Bad.Count == 0, "Alcremie: no wrong button " + string.Join(", ", sim.Bad.Distinct()));
                check(lines.ToList().FindIndex(l => l.StartsWith($"Next is form {21 * third + 21} of 63: {new[] { "Matcha Cream", "Salted Cream", "Rainbow Swirl" }[third]}, Ribbon Sweet")) is >= 0 and var said && said < lines.ToList().FindIndex(l => l.StartsWith($"Form {21 * third + 21} of 63 done")), "Alcremie: each form is named before the spin");
            }
            // the clock doesn't change; the console is in another time zone
            if (third == 0) foreach (var (stuck, words) in new[] { (true, "clock couldn't be changed"), (false, "instead of Vanilla Cream, Strawberry Sweet") })
            {
                    c.SWSH_Alcremie = new AlcremieSettings { Milcery = MilceryChoice.Shiny_only, HowManyForms = 1 };
                using var sim = new Sim(false) { EggSpecies = (int)Species.Milcery, ClockStuck = stuck, WrongZone = !stuck, Clock = DateTime.Now.AddHours(-30) };
                var p = sim.Make(true, true); p.IsEgg = false; p.RefreshChecksum();
                sim.Box[0][0] = p;
                var e = Go(sim, evolve: true);
                check(e is EggStopException && e.Message.Contains(words) && sim.Saves == 1, $"Alcremie: stops without saving: {e?.Message}");
            }
            }
            if (Runs(14))
            {
            // sweets that are missing in the Bag are named before anything happens
            c.SWSH_Alcremie = new AlcremieSettings { HowManyForms = 9 };
            using (var sim = new Sim(false) { EggSpecies = (int)Species.Milcery })
            {
                for (var i = 0; i < 9; i++) { var p = sim.Make(true, false); p.IsEgg = false; p.RefreshChecksum(); sim.Box[0][i] = p; }
                sim.Pouch[4].RemoveAll(x => x.Item == AlcremieForms.Item(2));
                var i1 = sim.Pouch[4].FindIndex(x => x.Item == AlcremieForms.Item(1));
                sim.Pouch[4][i1] = (AlcremieForms.Item(1), 1);
                var e = Go(sim, evolve: true);
                check(e is EggStopException && e.Message.Contains("1 Berry Sweet") && e.Message.Contains("1 Love Sweet") && !e.Message.Contains("Strawberry") && sim.Saves == 0 && sim.Gives == 0, $"Alcremie: missing sweets are named ({e?.Message})");
            }
            // the user's own Switch before the first real test: a full party with three plain Milcery, three shinies and an egg in box 1
            c.SWSH_Alcremie = new AlcremieSettings { Milcery = MilceryChoice.Plain_only, HowManyForms = 1 };
            using (var sim = new Sim(false) { EggSpecies = (int)Species.Milcery })
            {
                PKM Hatched(bool shiny) { var p = sim.Make(true, shiny); p.IsEgg = false; p.RefreshChecksum(); return p; }
                sim.Party.Add(sim.Make(false, false)); sim.Party.Add(sim.Make(false, false));
                for (var i = 0; i < 3; i++) { sim.Party.Add(Hatched(false)); sim.Box[0][i] = Hatched(true); }
                sim.Box[0][3] = sim.Make(true, false);
                var box1 = sim.Box[0].ToArray();
                var party = sim.Party.Take(3).ToArray();
                var e = Go(sim, evolve: true);
                check(e == null && sim.Spins == 1 && AlcremieForms.Of(sim.Box[1][0]) == 0 && sim.Box[1][0]!.IsShiny == false, $"Alcremie: plain only, from a full party ({e?.Message ?? lines.LastOrDefault(l => l.StartsWith("Finished"))})");
                check(sim.Box[0].SequenceEqual(box1) && box1.All(p => p is null || p.HeldItem == 0) && sim.Party.Take(3).SequenceEqual(party) && sim.Bad.Count == 0, "Alcremie: the shinies, the egg and the party are as they were " + string.Join(", ", sim.Bad.Distinct()));
            }
            // the clock is left alone: each form when its time comes, Milcery that aren't shiny, and still sorted right
            c.SWSH_Alcremie = new AlcremieSettings { TimeOfDay = TimeChange.Wait_for_real_time, HowManyForms = 16 };
            using (var sim = new Sim(false) { EggSpecies = (int)Species.Milcery })
            {
                PKM Plain() { var p = sim.Make(true, false); p.IsEgg = false; p.RefreshChecksum(); return p; }
                for (var i = 0; i < 5; i++) sim.Box[0][i] = Plain(); sim.Box[0][4] = sim.Make(true, true); sim.Box[0][4]!.IsEgg = false; sim.Box[0][4]!.RefreshChecksum();   // a shiny among them goes first
                for (var i = 0; i < 12; i++) { var p = Plain(); (p.Species, p.Form, ((IFormArgument)p).FormArgument) = ((ushort)Species.Alcremie, (byte)(i / 7), (uint)(i % 7)); p.RefreshChecksum(); sim.Box[4][i] = p; }
                // it's 5 PM, and an hour goes by in 10 seconds: two forms by day, two at night
                var t = Stopwatch.StartNew();
                DateTime At() => DateTime.Today.AddHours(17 + t.Elapsed.TotalSeconds / 10);
                sim.Time = At;
                EggBoxRun.Now = At;
                var e = Go(sim, 80, evolve: true);
                EggBoxRun.Now = () => DateTime.Now;
                var at = Array.FindIndex(sim.Box, b => b.Any(p => p?.Species == (int)Species.Alcremie));
                check(e == null && at == 4 && Enumerable.Range(0, 16).All(i => AlcremieForms.Of(sim.Box[at][i]) == i), $"Alcremie: 16 forms without changing the clock ({e?.Message ?? lines.LastOrDefault(l => l.StartsWith("Finished"))})");
                check(at == 4 && sim.Box[4][12] is { IsShiny: true } && sim.Box[4].Skip(13).Take(3).All(p => p is { IsShiny: false }), "Alcremie: plain and shiny Milcery are both used, the shiny one first");
                check(sim.Clocks == 0 && sim.Bad.Count == 0 && lines.Any(l => l.Contains("so the bot waits")), "Alcremie: it waited and never set the clock " + string.Join(", ", sim.Bad.Distinct()));
            }
            }
        }
        finally
        {
            Forget();
            EggInput.Speed = EggInput.SpinSpeed = 1;
            EncounterBotService.Logged -= Logged;
            EncounterBotService.Stopped -= Stopped;
            (c.SWSH_Eggs, c.BDSP_Eggs, c.SWSH_Alcremie, c.ScreenDetection, c.ConsoleLanguage) = (sw, bd, alc, lang.ScreenDetection, lang.ConsoleLanguage);
            c.Folder.EncounterLogFile = csv;
            Shared(EncounterBotService.Save);
            s.NotifyShiny = notify;
            if (tallyWas != null) File.WriteAllBytes(tally, tallyWas); else File.Delete(tally);
        }
    }
}

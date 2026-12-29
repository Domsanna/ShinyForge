using System.Diagnostics;
using PKHeX.Core;
using ShinyForge.EncounterBot;

/// <summary>
/// The Alcremie bot for a Switch that isn't hacked, in the same made-up Sword as the egg bot, but only by what's on the screen.
/// `SelfTest WORK alcremieboard`; EGG_PART=20..26 runs one part.
/// How many presses the clock takes depends on the minute, so EGG_CLOCK=17:20 plays a run of that time again.
/// </summary>
internal static partial class EggTest
{
    private sealed partial class Sim
    {
        // ---------------------------------------------------------------- what can be seen
        public bool ByEye, AlwaysDay;
        private enum Os { Game, Home, Settings, Date, Dialog }
        private Os _os = Os.Game;
        private int _icon = -1, _line, _side, _dateLine, _field;
        private DateTime _dialog;
        public bool Sync;
        public SwitchDateOrder Order;
        public int LoseAny, Lost;
        private int _count, _lose;
        private readonly Random _luck = new(13);
        public readonly string[] BoxNames = Enumerable.Range(1, 32).Select(i => "Box " + i).ToArray();
        private int _eyeRow, _eyeCol;                // -1 = the names over the boxes and the party; 5 (party 6) = the buttons below
        private bool _panel;
        private static readonly string[] Left = { "Support/Health & Safety", "Airplane Mode", "Screen Brightness", "Internet", "Users", "Themes", "TV Settings", "System" };
        private static readonly string[] System_ = { "System Update", "Update Dock", "Console Nickname", "Language", "Region", "Date and Time", "Service Discovery" };
        private static readonly string[] Icons = { "Nintendo Switch Online", "News", "Nintendo eShop", "Album", "Controllers", "System Settings", "Sleep Mode" };
        private static readonly string[] MenuNames = { "POKÉDEX", "POKÉMON", "BAG", "LEAGUE CARD", "SAVE", "TOWN MAP", "POKÉMON CAMP", "MYSTERY GIFT", "VS", "OPTIONS" };

        /// <summary>One button of the board.</summary>
        public void Push(SwitchButton button)
        {
            lock (_lock)
            {
                // one of every so many, but not always the same one: a way of the bot that's just as long would lose its same press forever
                if (LoseAny > 0)
                {
                    if (_count++ % LoseAny == 0) _lose = _luck.Next(LoseAny);
                    if ((_count - 1) % LoseAny == _lose) { Lost++; return; }
                }
                var b = button.ToString();
                if (b == "HOME") { if (_os == Os.Home) _os = Os.Game; else (_os, _icon) = (Os.Home, -1); return; }
                if (_os == Os.Game) { Press(b); _down.Clear(); return; }
                var (up, down, left, right) = (b == "DUP", b == "DDOWN", b == "DLEFT", b == "DRIGHT");
                switch (_os)
                {
                    case Os.Home:
                        if (down) _icon = Math.Max(_icon, 0); else if (up) _icon = -1;
                        else if (_icon >= 0 && (left || right)) _icon = (_icon + (right ? 1 : Icons.Length - 1)) % Icons.Length;
                        else if (b == "A") { if (_icon == 5) (_os, _line, _side) = (Os.Settings, 1, 0); else if (_icon < 0) _os = Os.Game; else Bad.Add("opened " + Icons[_icon]); }
                        else if (b is "X" or "PLUS") Bad.Add(b + " on the HOME Menu");
                        break;
                    case Os.Settings:
                        var list = _side == 0 ? Left : System_;
                        if (up || down) _line = Math.Clamp(_line + (down ? 1 : -1), 0, list.Length - 1);
                        else if (_side == 0 && (right || b == "A")) { if (Left[_line] == "System") (_side, _line) = (1, 0); else Bad.Add("into " + Left[_line]); }
                        else if (_side == 1 && (left || b == "B")) (_side, _line) = (0, Left.Length - 1);
                        else if (b == "A") { if (System_[_line] == "Date and Time") (_os, _dateLine) = (Os.Date, 0); else Bad.Add("opened " + System_[_line]); }
                        else if (b == "B") _os = Os.Home;
                        break;
                    case Os.Date:
                        if (up || down) _dateLine = Math.Clamp(_dateLine + (down ? 1 : -1), 0, Sync ? 1 : 2);
                        else if (b == "A") { if (_dateLine == 2) (_os, _field, _dialog) = (Os.Dialog, 0, Clock.Date.AddMinutes((int)Clock.TimeOfDay.TotalMinutes)); else Bad.Add("changed line " + _dateLine + " of Date and Time"); }
                        else if (b == "B") _os = Os.Settings;
                        break;
                    case Os.Dialog:
                        var last = Order == SwitchDateOrder.MonthDayYear ? 6 : 5;
                        if (left || right) _field = Math.Clamp(_field + (right ? 1 : -1), 0, last);
                        else if (b == "B") _os = Os.Date;
                        else if (b == "A") { if (_field == last) { Clock = _dialog; Clocks++; _os = Os.Date; } else _field++; }
                        else if (up || down)
                        {
                            var by = up ? 1 : -1;
                            var what = _field >= 3 ? "hma"[Math.Min(_field - 3, 2)] : (Order switch { SwitchDateOrder.MonthDayYear => "MDY", SwitchDateOrder.DayMonthYear => "DMY", _ => "YMD" })[_field];
                            int Ring(int v, int n, int from) => (v - from + by + n) % n + from;
                            var d = _dialog;
                            if (_field == last) break;
                            _dialog = what switch
                            {
                                'Y' => d.AddYears(by), 'M' => new DateTime(d.Year, Ring(d.Month, 12, 1), Math.Min(d.Day, 28), d.Hour, d.Minute, 0),
                                'D' => new DateTime(d.Year, d.Month, Ring(d.Day, DateTime.DaysInMonth(d.Year, d.Month), 1), d.Hour, d.Minute, 0),
                                'h' => d.Date.AddHours(Order == SwitchDateOrder.MonthDayYear ? d.Hour / 12 * 12 + Ring(d.Hour % 12, 12, 0) : Ring(d.Hour, 24, 0)).AddMinutes(d.Minute),
                                'm' => d.Date.AddHours(d.Hour).AddMinutes(Ring(d.Minute, 60, 0)),
                                _ => d.AddHours(d.Hour < 12 ? 12 : -12),
                            };
                        }
                        break;
                }
            }
        }

        /// <summary>The PC as it is: a row with the names above, buttons below, and the blue arrow that picks up with one A.</summary>
        private void EyeBoxes(string b)
        {
            (bool, int, int) here = _inParty ? (true, 0, _eyeRow) : (false, OpenBox, _eyeRow * 6 + _eyeCol);
            var on = _inParty ? _eyeRow is >= 0 and < 6 : _eyeRow is >= 0 and < 5;
            switch (b)
            {
                case "R": OpenBox = (OpenBox + 1) % Box.Length; break;
                case "L": OpenBox = (OpenBox + Box.Length - 1) % Box.Length; break;
                case "Y": if (_held != null) Bad.Add("Y while carrying"); else _mode = (_mode + 1) % 3; break;
                case "PLUS": _panel = !_panel; break;
                case "DUP": _eyeRow = _eyeRow < 0 ? _inParty ? 5 : 5 : _eyeRow - 1; break;
                case "DDOWN": _eyeRow = _eyeRow >= (_inParty ? 5 : 5) ? -1 : _eyeRow + 1; break;
                case "DLEFT" or "DRIGHT":
                    var by = b == "DRIGHT" ? 1 : -1;
                    if (_inParty) (_inParty, _eyeCol, _eyeRow) = (false, by > 0 ? 0 : 5, Math.Min(_eyeRow, 4));
                    else if (_eyeRow < 0 || _eyeCol + by is < 0 or > 5) (_inParty, _eyeCol) = (true, 0);
                    else _eyeCol += by;
                    break;
                case "B": if (_held != null) _held = null; else { _at = At.List; _who = 0; } break;
                case "X": Bad.Add("X in the boxes"); break;
                case "A" when !on: Bad.Add("A on the frame of the boxes"); break;
                case "A" when _mode != 1: Bad.Add("A without the blue arrow"); break;
                case "A" when _held is { } from:
                    var (moving, there) = (Get(from)!, Get(here));
                    if (from.Party && there == null && Party.Count == 1) { Bad.Add("the last party Pokémon"); break; }
                    if (there != null) { Bad.Add("changed places"); Put(here, moving); Put(from, there); }
                    else { Put(from, null); if (here.Item1 && here.Item3 > Party.Count) here.Item3 = Party.Count; Put(here, moving); }
                    _held = null;
                    break;
                case "A": if (Get(here) != null) _held = here; break;
            }
        }

        public void SpinStick(bool clockwise, int ms)
        {
            lock (_lock)
            {
                if (_os != Os.Game || _at != At.Field) { Bad.Add("spun with something open"); return; }
                Spins++;
                if (IgnoreSpins-- > 0) return;
                var ready = Party.Where(p => p.Species == (int)Species.Milcery && !p.IsEgg && AlcremieForms.IsSweet(p.HeldItem)).ToList();
                if (ready.Count > 1) Bad.Add("two Milcery with a sweet");
                if (ready.Count == 0) return;
                (_evolving, _at, _n, _cw, _long, _hour) = (ready[0], At.Evolve, 4, clockwise, ms / 1000.0, AlwaysDay ? 12 : Clock.Hour);
            }
        }

        public PKM? Evolving => _evolving;
        public bool InField => _os == Os.Game && _at == At.Field;

        /// <summary>The eyes: the screen's words and pictures, as SwShVision would read them.</summary>
        public sealed class Eyes(Sim s) : ISwShEyes
        {
            private T In<T>(Func<T> f) { lock (s._lock) return f(); }
            private static string Name(PKM? p) => p == null ? "" : p.IsEgg ? "Egg" : SpeciesName.GetSpeciesName(p.Species, 2);
            private static string Item(int i) => GameInfo.GetStrings("en").itemlist[i];

            public SwShPlace Where() => In(() => s._os switch
            {
                Os.Home => SwShPlace.HomeMenu, Os.Settings => SwShPlace.Settings, Os.Date => SwShPlace.DatePage, Os.Dialog => SwShPlace.DateDialog,
                _ => s._at switch
                {
                    At.Field => SwShPlace.Overworld, At.Menu => SwShPlace.XMenu, At.List or At.Pokemon or At.HeldMenu => SwShPlace.Party, At.Boxes => SwShPlace.Boxes,
                    At.Bag or At.BagItem => SwShPlace.Bag, At.SaveAsk => SwShPlace.Save, At.BagSaid => s._afterSaid == At.List ? SwShPlace.Party : SwShPlace.Bag, _ => SwShPlace.Unknown,
                },
            });
            public SwShPopup Menu() => In(() => new SwShPopup(MenuNames, s._at == At.Menu ? s.MenuAt : -1));
            public SwShParty Party() => In(() => new SwShParty(Enumerable.Range(0, 6).Select(i => i < s.Party.Count ? Name(s.Party[i]) : "").ToArray(), s._who));
            public SwShPopup? Popup(SwShPlace on) => In(() => s._at switch
            {
                At.Pokemon => new SwShPopup(new[] { "Check summary", "Swap Pokémon", "Restore", "Held item", "Back" }, s._entry),
                At.HeldMenu => new SwShPopup(s.Party[s._who].HeldItem != 0 ? new[] { "Open your Bag", "Put it back to your Beg", "Give an item", "Back" } : new[] { "Open your Bag", "Back" }, s._entry),
                At.BagItem => new SwShPopup(new[] { "Give to a Pokémon", "Cancel" }, s._entry),
                _ => null,
            });
            private int _written;
            public string Message() { var whole = Whole(); _written = whole.Length == 0 ? 0 : _written + 17; return whole[..Math.Min(_written, whole.Length)]; }       // letter by letter, as in the game
            private string Whole() => In(() => s._at != At.BagSaid ? "" : s._afterSaid == At.List ? $"You received the {Item(s.Party[s._who].HeldItem)} from {Name(s.Party[s._who])}."
                : $"Your Pokémon is now holding the {Item(s.Pouch[s.BagTab][s.BagAt[s.BagTab]].Item)}!");
            public SwShBoxes Boxes(bool all) => In(() =>
            {
                var spot = s._inParty ? s._eyeRow < 0 ? new SwShCursor(SwShSpot.PartyTitle, 0) : new(SwShSpot.Party, s._eyeRow)
                    : s._eyeRow < 0 ? new(SwShSpot.BoxName, 0) : s._eyeRow == 5 ? new(SwShSpot.Below, 0) : new(SwShSpot.Slot, s._eyeRow * 6 + s._eyeCol);
                if (!all) return new SwShBoxes("", spot, s._mode == 1, s._held != null, Array.Empty<SwShIcon?>());
                var icons = s.Box[s.OpenBox].Select((p, i) => p == null || s._held is { Party: false } h && h.Box == s.OpenBox && h.Slot == i ? null : Icon(p)).ToArray();
                return new SwShBoxes(s.BoxNames[s.OpenBox], spot, s._mode == 1, s._held != null, icons);
            });
            public IReadOnlyList<string> BoxParty() => In(() => Enumerable.Range(0, 6).Select(i => i < s.Party.Count ? Name(s.Party[i]) : "").ToArray());
            // Milcery's own; the others by species, Alcremie by its cream
            private static SwShIcon Icon(PKM p) => p.Species == (int)Species.Milcery && !p.IsEgg ? AlcremieBoardRun.Milcery
                : new SwShIcon { Cells = Enumerable.Range(0, 867).Select(i => (short)((p.IsEgg ? 1 : p.Species * 7 + p.Form * 20 * (i % 3 + 1)) % 250)).ToArray() };
            public string BoxedName(int slot) => In(() => Name(s.Box[s.OpenBox][slot]));
            public bool? PanelShiny() => In(() => !s._panel || s._inParty || s._eyeRow is < 0 or 5 ? (bool?)null : s.Box[s.OpenBox][s._eyeRow * 6 + s._eyeCol]?.IsShiny);
            public SwShBag Bag() => In(() =>
            {
                var names = new[] { "Medicine", "Poké Balls", "Battle Items", "Berries", "Other Items", "TMs", "Treasures", "Ingredients", "Key Items" };
                var (p, at) = (s.Pouch[s.BagTab], s.BagAt[s.BagTab]);
                var top = Math.Clamp(at - 3, 0, Math.Max(0, p.Count - 7));
                return new SwShBag(names[s.BagTab], p.Count == 0 ? "" : Item(p[at].Item), Enumerable.Range(top, 7).Select(i => i < p.Count ? Item(p[i].Item) : "").ToArray(), p.Count == 0 ? -1 : at - top);
            });
            public TimeSpan? SaveTime() => In(() => (TimeSpan?)new TimeSpan(s.Clock.Hour, s.Clock.Minute, 0));
            public string HomeIcon() => In(() => s._icon < 0 ? "" : Icons[s._icon]);
            public (string Left, string Right) Settings() => In(() => s._side == 0 ? (Left[s._line], "") : ("", System_[s._line]));
            public SwitchDatePage DatePage() => In(() => new SwitchDatePage(s.Sync, new[] { "Synchronize Clock via Internet", "Time Zone", "Date and Time" }[s._dateLine]));
            public DateTime? DateDialog(out SwitchDateOrder order) { order = s.Order; return In(() => s._os == Os.Dialog ? s._dialog : (DateTime?)null); }
        }

        public sealed class Pad(Sim s) : ISwShPad
        {
            public CancellationTokenSource? StopAfter; public int Presses, StopAt = -1;
            /// <summary>Stops the run once the evolution has had this many presses, -1 = not.</summary>
            public int StopEvolving = -1;
            /// <summary>Stops the run as soon as an Alcremie is in a box.</summary>
            public bool StopStored;
            public void Press(SwitchButton button, int waitMs, int holdMs = 100)
            {
                if (++Presses == StopAt) StopAfter?.Cancel();
                s.Push(button);
                if (Environment.GetEnvironmentVariable("EGG_TRACE") == "1") Console.WriteLine($"      {button} -> {s._os} {s._at} icon {s._icon} side {s._side} line {s._line} date {s._dateLine} field {s._field} {s._dialog:yyyy-MM-dd HH:mm}, lost {s.Lost}");
                if (s._at == At.Evolve && StopEvolving > 0 && --StopEvolving == 0) StopAfter?.Cancel();
                if (StopStored && s.Box.Any(b => b.Any(p => p?.Species == (int)Species.Alcremie))) StopAfter?.Cancel();
            }
            public void Spin(bool clockwise, int ms) { s.SpinStick(clockwise, ms); if (StopEvolving == 0) { StopEvolving = -1; StopAfter?.Cancel(); } }
        }
    }

    public static void RunBoard(Action<bool, string> check)
    {
        var speed = EggInput.Speed;
        EggInput.Speed = 0.002;
        var now = AlcremieBoardRun.Now;
        if (TimeSpan.TryParse(Environment.GetEnvironmentVariable("EGG_CLOCK"), out var time)) AlcremieBoardRun.Now = () => DateTime.Today + time;
        AlcremieBoardProgress.FileName = $"Alcremie board test {Environment.ProcessId}.json";     // several may run at the same time
        var lines = new List<string>();
        void Fresh() { try { File.Delete(AlcremieBoardProgress.File); } catch (DirectoryNotFoundException) { } lines.Clear(); }
        static List<PKM> Own(Sim sim) => sim.Party.Concat(sim.Box.SelectMany(b => b).OfType<PKM>()).ToList();
        static PKM Milk(Sim sim, bool shiny) { var p = sim.Make(false, shiny); p.Species = (int)Species.Milcery; p.RefreshChecksum(); return p; }
        Exception? Go(Sim sim, AlcremieBoardSettings set, int stopAt = -1, int stopEvolving = -1, bool stopStored = false)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(70));
            var pad = new Sim.Pad(sim) { StopAt = stopAt, StopEvolving = stopEvolving, StopStored = stopStored, StopAfter = cts };
            try { lines.Add(new AlcremieBoardRun(new Sim.Eyes(sim), pad, set, l => { lines.Add(l); if (Environment.GetEnvironmentVariable("EGG_LOG") == "1") Console.WriteLine("   " + l); }, cts.Token).Run()); return null; }
            catch (Exception e) { return e; }
        }
        static bool InOrder(Sim sim, int box, int n) => Enumerable.Range(0, n).All(f => AlcremieForms.Of(sim.Box[box + f / 30][f % 30]) == f) && sim.Box.Sum(b => b.Count(p => p?.Species == (int)Species.Alcremie)) == n;
        string Bad(Sim sim) => sim.Bad.Count == 0 ? "" : ": " + string.Join(", ", sim.Bad.Distinct());
        bool Right(Sim sim) => Math.Abs((sim.Clock - AlcremieBoardRun.Now()).TotalMinutes) < 3;
        try
        {
            foreach (var (part, order, lose) in new[] { (20, SwitchDateOrder.MonthDayYear, 0), (21, SwitchDateOrder.DayMonthYear, 29), (25, SwitchDateOrder.YearMonthDay, 13) })
            {
                if (!Runs(part)) continue;
                Fresh();
                using var sim = new Sim(false) { ByEye = true, Clock = AlcremieBoardRun.Now(), Order = order, LoseAny = lose, OpenBox = 3, MenuAt = 8, BagTab = 1 };
                sim.Party.Add(sim.Make(false, false));
                sim.Fill(0, 8); sim.Fill(6, 30);
                sim.Box[2][29] = sim.Make(true, false);
                var own = Own(sim);
                var milk = Enumerable.Range(0, 65).Select(i => Milk(sim, i % 20 == 0)).ToList();
                for (var i = 0; i < 65; i++) sim.Box[8 + i / 30][i % 30] = milk[i];
                var e = Go(sim, new AlcremieBoardSettings());
                var name = lose == 0 ? "Board" : $"Board, one of {lose} presses lost";
                check(e == null && lines.Last().StartsWith("Finished: all 63"), $"{name}: finishes ({e?.Message ?? lines.Last()})");
                var at = Array.FindIndex(sim.Box, b => b.Any(p => p?.Species == (int)Species.Alcremie));
                check(at >= 0 && InOrder(sim, at, 63), $"{name}: all 63 forms in Serebii's order from box {at + 1} on");
                check(own.All(Own(sim).Contains) && Own(sim).Count(p => p.Species == (int)Species.Milcery) == 2, $"{name}: two Milcery left over, the user's own Pokémon are untouched");
                check(Right(sim) && sim.Clocks is > 3 and < 16 && sim.InField, $"{name}: the clock was changed {sim.Clocks} times and is right again, back in the overworld");
                check(sim.Bad.Count == 0 && sim.WrongGives == 0, $"{name}: no wrong button{Bad(sim)}" + (lose > 0 ? $" ({sim.Lost} presses lost)" : ""));
            }

            // ---- stopped at many different moments, and gone on with every time
            if (Runs(22))
            {
                Fresh();
                using var sim = new Sim(false) { ByEye = true, Clock = AlcremieBoardRun.Now(), Order = SwitchDateOrder.YearMonthDay };
                for (var i = 0; i < 12; i++) sim.Box[5][i] = Milk(sim, false);
                var own = Own(sim).Where(p => p.Species != (int)Species.Milcery).ToList();
                Exception? e = null; var stops = 0; var set = new AlcremieBoardSettings { HowManyForms = 9 };
                var clocks = true;
                for (var i = 0; i < 40; i++)
                {
                    e = Go(sim, set, stopAt: 180 + i * 37);
                    if (e is not OperationCanceledException) break;
                    if (lines.Any(l => l.StartsWith("Form 9 "))) { set.HowManyForms = 9; e = null; break; }
                    clocks &= Right(sim);
                    stops++;
                }
                check(e == null && stops > 2 && InOrder(sim, 0, 9), $"Board: stopped {stops} times in between, nine forms are in order all the same ({e?.Message ?? lines.Last()})");
                check(clocks, "Board: the clock was right after every stop");
                check(own.All(Own(sim).Contains) && Own(sim).Count(p => p.Species == (int)Species.Milcery) == 3 && sim.Bad.Count == 0, "Board: nothing got lost" + Bad(sim));
                var again = Go(sim, set);
                check(again is EggStopException && again.Message.Contains("finished already") && sim.Spins < 14, $"Board: finished is finished ({again?.Message})");
                set.StartWithForm = 1; set.HowManyForms = 1;
                again = Go(sim, set);
                check(again == null && set.StartWithForm == 0 && sim.Box.Count(b => AlcremieForms.Of(b[0]) == 0) == 2, $"Board: another collection on request ({again?.Message ?? lines.Last()})");
            }

            // ---- stopped at every moment of an evolution: B would call it off, so it must end first, whether the clock has to be set right or not
            if (Runs(26))
            {
                var usual = AlcremieBoardRun.Now;
                var (whole, stops) = (true, 0);
                var why = "";
                try
                {
                    foreach (var hour in new[] { 12, 2 })
                        for (var press = 0; press < 7; press++)
                        {
                            Fresh();
                            AlcremieBoardRun.Now = () => DateTime.Today.AddHours(hour);
                            using var sim = new Sim(false) { ByEye = true, Clock = AlcremieBoardRun.Now() };
                            sim.Box[4][0] = Milk(sim, false);
                            var set = new AlcremieBoardSettings { HowManyForms = 1 };
                            var e = Go(sim, set, stopEvolving: press);
                            if (e is not OperationCanceledException) { (whole, why) = (false, $"at {hour}:00 not stopped at press {press}: {e?.Message}"); continue; }
                            stops++;
                            var right = Right(sim);
                            e = Go(sim, set);
                            if (e == null && right && sim.Bad.Count == 0 && sim.Spins == 1 && InOrder(sim, 0, 1)) continue;
                            (whole, why) = (false, $"at {hour}:00, press {press}: {e?.Message}{Bad(sim)}, {sim.Spins} spins");
                        }
                }
                finally { AlcremieBoardRun.Now = usual; }
                check(whole && stops == 14, $"Board: stopped {stops} times while a Milcery evolved, and every one became an Alcremie {why}");

                // it's in its slot, but the bot was stopped before it wrote that down
                foreach (var forms in new[] { 1, 2 })
                {
                    Fresh();
                    using var sim = new Sim(false) { ByEye = true, Clock = AlcremieBoardRun.Now() };
                    for (var i = 0; i < forms; i++) sim.Box[4][i] = Milk(sim, false);
                    var set = new AlcremieBoardSettings { HowManyForms = forms };
                    var stopped = Go(sim, set, stopStored: true) is OperationCanceledException && !lines.Any(l => l.StartsWith("Form 1 "));
                    var saves = sim.Saves;
                    var e = Go(sim, set);
                    check(stopped && e == null && InOrder(sim, 0, forms) && sim.Saves > saves && sim.Bad.Count == 0, $"Board: stopped just as form 1 of {forms} was put away, it counts all the same ({e?.Message ?? lines.Last()}){Bad(sim)}");
                }
            }

            // ---- which Milcery, and what must stop it
            if (Runs(23))
            {
                Fresh();
                using (var sim = new Sim(false) { ByEye = true, Clock = AlcremieBoardRun.Now() })
                {
                    for (var i = 0; i < 6; i++) sim.Box[4][i * 3] = Milk(sim, i is 2 or 5);
                    var e = Go(sim, new AlcremieBoardSettings { Milcery = MilceryChoice.Shiny_only, HowManyForms = 3 });
                    check(e is EggStopException && e.Message.Contains("There are 2 shiny Milcery") && sim.Spins == 0, $"Board: too few shiny ones ({e?.Message})");
                    e = Go(sim, new AlcremieBoardSettings { Milcery = MilceryChoice.Shiny_only, HowManyForms = 2 });
                    check(e == null && InOrder(sim, 5, 2) && sim.Box[5].Take(2).All(p => p!.IsShiny), $"Board: the two shiny ones evolved ({e?.Message ?? lines.Last()})");
                }
                Fresh();
                using (var sim = new Sim(false) { ByEye = true, Sync = true, Clock = DateTime.Today.AddHours(2) })
                {
                    sim.Box[4][0] = Milk(sim, false);
                    var e = Go(sim, new AlcremieBoardSettings { HowManyForms = 1 });
                    check(e is EggStopException && e.Message.Contains("Turn off Synchronize Clock") && sim.Spins == 0 && sim.Bad.Count == 0, $"Board: says that the clock is set over the internet ({e?.Message})");
                    sim.Sync = false;
                    e = Go(sim, new AlcremieBoardSettings { HowManyForms = 1 });
                    check(e == null && InOrder(sim, 0, 1), $"Board: goes on once that's off ({e?.Message ?? lines.Last()})");
                }
                Fresh();
                using (var sim = new Sim(false) { ByEye = true, Clock = AlcremieBoardRun.Now(), IgnoreSpins = 1 })
                {
                    for (var i = 0; i < 8; i++) sim.Box[4][i] = Milk(sim, false);
                    sim.Pouch[4].RemoveAll(x => x.Item == AlcremieForms.Item(5));
                    sim.Box[4][0]!.HeldItem = 80;
                    var e = Go(sim, new AlcremieBoardSettings { HowManyForms = 8 });
                    check(e is EggStopException && e.Message.Contains("no Flower Sweet"), $"Board: a sweet is missing ({e?.Message})");
                    sim.Pouch[4].Add((AlcremieForms.Item(5), 3));
                    e = Go(sim, new AlcremieBoardSettings { HowManyForms = 8 });
                    check(e == null && InOrder(sim, 0, 8) && sim.BagCount(80) == 51, $"Board: goes on with more of it, and what a Milcery held is back in the Bag ({e?.Message ?? lines.Last()})");
                }
                Fresh();
                using (var sim = new Sim(false) { ByEye = true, Clock = AlcremieBoardRun.Now() })
                {
                    sim.Box[4][0] = Milk(sim, false);
                    sim.BoxNames[7] = "Box 3";
                    var e = Go(sim, new AlcremieBoardSettings { HowManyForms = 1 });
                    check(e is EggStopException && e.Message.Contains("both named"), $"Board: two boxes of the same name ({e?.Message})");
                    sim.BoxNames[7] = "Box 8";
                    while (sim.Party.Count < 6) sim.Party.Add(sim.Make(false, false));
                    e = Go(sim, new AlcremieBoardSettings { HowManyForms = 1 });
                    check(e is EggStopException && e.Message.Contains("party is full") && sim.Spins == 0, $"Board: a full party ({e?.Message})");
                }
            }

            // ---- a wrong time of day shows on the icon
            if (Runs(24))
            {
                Fresh();
                using var sim = new Sim(false) { ByEye = true, Clock = AlcremieBoardRun.Now() };
                for (var i = 0; i < 24; i++) sim.Box[4][i] = Milk(sim, false);
                sim.AlwaysDay = true;
                var e = Go(sim, new AlcremieBoardSettings { HowManyForms = 24 });
                check(e is EggStopException && e.Message.Contains("Form 15 should be Matcha Cream") && e.Message.Contains("like Vanilla Cream"), $"Board: notices a wrong cream ({e?.Message})");
                check(BoardPad.Position(3, 12, true).X > 0xF00 && BoardPad.Position(3, 12, false).X < 0x100 && BoardPad.Position(0, 12, true).Y > 0xF00, "Board: clockwise goes up, right, down");
            }
        }
        finally { (EggInput.Speed, AlcremieBoardRun.Now) = (speed, now); Fresh(); }
    }
}

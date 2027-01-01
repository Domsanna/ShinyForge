using System.Text.Json;
using ShinyForge.Core;
using static ShinyForge.EncounterBot.SwitchButton;

namespace ShinyForge.EncounterBot;

/// <summary>
/// What the board bot can't see and so writes down: how many forms are finished, where they are, and what each cream's icon looks
/// like. The icon shows the cream but not the sweet, and all seven Alcremie of a cream share it, so every new one is checked with it.
/// </summary>
public sealed class AlcremieBoardProgress
{
    /// <summary>The forms at their places in the boxes: the first this many of Serebii's order.</summary>
    public int Finished { get; set; }
    /// <summary>The names of the boxes they go into.</summary>
    public List<string> Boxes { get; set; } = new();
    /// <summary>How many of the party's Pokémon are the user's own while the bot has some of its in there, -1 = none are.</summary>
    public int Own { get; set; } = -1;
    /// <summary>The character spun and the evolution isn't known to be over: until then B must not be pressed, also after a stop.</summary>
    public bool Evolving { get; set; }
    /// <summary>The next form is on its way from the party to its place: after a stop it may be there without being counted.</summary>
    public bool Storing { get; set; }
    public Dictionary<int, SwShIcon> Creams { get; set; } = new();

    internal static string FileName { get; set; } = "Alcremie board.json";
    public static string File => Path.Combine(EggSession.Folder, FileName);
    public static AlcremieBoardProgress Open()
    {
        try { return System.IO.File.Exists(File) ? JsonSerializer.Deserialize<AlcremieBoardProgress>(System.IO.File.ReadAllText(File)) ?? new() : new(); }
        catch (JsonException e) { AppPaths.Log("Alcremie board bot: its progress was unreadable: " + e.Message); return new(); }
    }
    public void Save() { Directory.CreateDirectory(EggSession.Folder); SafeFile.WriteAllText(File, JsonSerializer.Serialize(this)); }
}

/// <summary>
/// The Alcremie forms bot for a Switch that isn't hacked: a controller board presses the buttons, and everything is read from the
/// capture card's picture. It never presses A without having read what's selected. The clock is changed in System Settings.
/// </summary>
public sealed class AlcremieBoardRun(ISwShEyes eyes, ISwShPad pad, AlcremieBoardSettings settings, Action<string> log, CancellationToken token)
{
    private const int PerBox = 30;
    /// <summary>Milcery's icon, from a picture of the game.</summary>
    internal static readonly SwShIcon Milcery = FromText("146:130,129,119 163:127,125,114 177:175,177,159 178:179,180,163 179:152,153,134 193:159,157,143 194:243,245,219 195:245,248,221 196:179,174,148 197:155,150,130 210:194,188,166 211:222,216,184 212:222,216,190 213:216,212,179 214:118,116,103 228:138,134,114 229:141,138,119 230:167,162,138 231:140,138,120");
    /// <summary>The time now (the self test has its own).</summary>
    internal static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    private sealed record Box(string Name, IReadOnlyList<SwShIcon?> Icons);
    /// <summary>What's given a sweet (a live test uses another Pokémon).</summary>
    internal Action<string>? Trace { get; init; }
    internal string Raw { get; init; } = "Milcery";
    private readonly AlcremieBoardProgress _p = AlcremieBoardProgress.Open();
    private readonly List<Box> _boxes = new();
    private readonly List<(int Box, int Slot)> _milcery = new();
    private int _open;                      // the box on the screen
    private bool _clockChanged;
    private int Forms => Math.Clamp(settings.HowManyForms, 1, AlcremieForms.Count);

    private static SwShIcon FromText(string s)
    {
        var cells = Enumerable.Repeat((short)-1, SwShIcon.Size * SwShIcon.Size * 3).ToArray();
        foreach (var c in s.Split(' '))
        {
            var (at, rgb) = (int.Parse(c[..c.IndexOf(':')]), c[(c.IndexOf(':') + 1)..].Split(',').Select(short.Parse).ToArray());
            rgb.CopyTo(cells, at * 3);
        }
        return new SwShIcon { Cells = cells };
    }

    // ---------------------------------------------------------------- waiting and looking
    private void Wait(int ms)
    {
        ms = (int)(ms * EggInput.Speed);
        if (token.WaitHandle.WaitOne(Math.Max(1, ms))) throw new OperationCanceledException(token);
    }
    private void Press(SwitchButton b, int wait = 250, int times = 1)
    {
        for (var i = 0; i < times; i++) { token.ThrowIfCancellationRequested(); pad.Press(b, wait + settings.ExtraWait); }
    }

    /// <summary>Quickly through a list; where it ends up is read afterwards, so a lost press does no harm.</summary>
    private void Scroll(int by)
    {
        for (var i = 0; i < Math.Abs(by); i++) { token.ThrowIfCancellationRequested(); pad.Press(by > 0 ? DDOWN : DUP, 70 + settings.ExtraWait, 60); }
        Wait(300);
    }
    private bool Until(Func<bool> seen, int ms)
    {
        for (var i = 0; i <= ms / 250; i++) { if (seen()) return true; Wait(250); }
        return false;
    }
    private bool At(SwShPlace place, int ms = 6000) => Until(() => eyes.Where() == place, ms);

    private static EggStopException Stop(string why) => new(why);
    private static bool Like(string a, string b) => SwShVision.Like(a, b);

    /// <summary>Presses a button that opens or closes something until the screen is there; a press can get lost.</summary>
    private void Open(SwitchButton button, SwShPlace place, string what, int ms = 5000)
    {
        for (var i = 0; i < 4; i++)
        {
            Press(button);
            if (At(place, ms)) return;
        }
        throw Stop($"{what} didn't open. Check on the Switch what's in the way, then press Start: it goes on from here.");
    }

    /// <summary>B until the character can move. Never while a Milcery evolves: B would stop that.</summary>
    internal void ToOverworld()
    {
        for (var i = 0; i < 25; i++)
        {
            var place = eyes.Where();
            if (_p.Evolving && place is not (SwShPlace.HomeMenu or SwShPlace.Settings or SwShPlace.DatePage or SwShPlace.DateDialog)) { Evolving(); continue; }
            if (place == SwShPlace.Overworld) { Wait(300); if (eyes.Where() == SwShPlace.Overworld) return; continue; }
            if (place is SwShPlace.HomeMenu or SwShPlace.Settings or SwShPlace.DatePage or SwShPlace.DateDialog) { Press(HOME, 1800); continue; }
            Press(B, 700);
        }
        throw Stop("The bot can't get back to the game's overworld. Close what's open on the Switch and stand outside, then press Start: it goes on from here.");
    }

    /// <summary>A until a small menu is open.</summary>
    private void Choices(SwShPlace on)
    {
        for (var i = 0; i < 4; i++) { Press(A, 500); if (Until(() => eyes.Popup(on) != null, 2500)) return; }
        throw Stop("A small menu didn't open. Check on the Switch what's in the way, then press Start: it goes on from here.");
    }

    /// <summary>Moves the selection of a small menu to a line and presses A on it, until what that does is there.</summary>
    private void Pick(SwShPlace on, string line, Func<bool> done)
    {
        for (var i = 0; i < 10; i++)
        {
            SwShPopup? p = null;
            if (!Until(() => (p = eyes.Popup(on)) != null, 2500)) break;
            var want = p!.Lines.ToList().FindIndex(l => Like(l, line));
            if (want < 0) { Wait(300); continue; }
            if (want == p.At) { Press(A, 500); if (Until(done, 3500)) return; continue; }
            Press(want > p.At ? DDOWN : DUP, 200, Math.Abs(want - p.At));
        }
        throw Stop($"\"{line}\" wasn't found in the menu on the Switch. The game must be in English. Close the menu, then press Start: it goes on from here.");
    }

    // ---------------------------------------------------------------- the X menu, the party, the boxes
    internal void OpenParty()
    {
        if (eyes.Where() == SwShPlace.Party) return;
        ToOverworld();
        Open(X, SwShPlace.XMenu, "The menu", 2500);
        for (var i = 0; i < 6; i++)
        {
            var m = eyes.Menu();
            var want = m.Lines.ToList().FindIndex(l => Like(l, "Pokémon"));
            if (want < 0 || m.At < 0) { Wait(300); continue; }
            if (want == m.At) { Open(A, SwShPlace.Party, "The Pokémon menu"); Wait(400); return; }
            if (want / 5 != m.At / 5) Press(DDOWN, 250);
            Press(want % 5 > m.At % 5 ? DRIGHT : DLEFT, 250, Math.Abs(want % 5 - m.At % 5));
        }
        throw Stop("\"Pokémon\" wasn't found in the X menu. The game must be in English. Close the menu, then press Start: it goes on from here.");
    }

    internal void OpenBoxes()
    {
        if (eyes.Where() == SwShPlace.Boxes) return;
        OpenParty();
        Open(R, SwShPlace.Boxes, "The boxes");
        Wait(600);
    }

    /// <summary>To the box's name: from there the boxes are turned and nothing covers a slot.</summary>
    private void ToBoxName()
    {
        for (var i = 0; i < 12; i++)
        {
            var c = eyes.Boxes(false).Cursor;
            if (c.Spot == SwShSpot.BoxName) return;
            if (c.Spot == SwShSpot.Slot) Press(DUP, 170, c.Index / 6 + 1);
            else if (c.Spot is SwShSpot.Party or SwShSpot.PartyTitle) Press(DRIGHT, 220);
            else if (c.Spot == SwShSpot.Below) Press(DUP, 220);
            else Wait(300);
        }
        throw Stop("The arrow in the boxes wasn't found on the picture. Check the capture card's picture, then press Start: it goes on from here.");
    }

    private SwShBoxes ReadBox()
    {
        // the slide to the next box takes a moment: twice the same
        var last = eyes.Boxes(true);
        if (last.Cursor.Spot != SwShSpot.BoxName) { ToBoxName(); last = eyes.Boxes(true); }
        for (var i = 0; i < 12; i++)
        {
            var now = eyes.Boxes(true);
            if (now.Name.Length > 0 && now.Name == last.Name && Enumerable.Range(0, PerBox).All(s => Alike(now.Icons[s], last.Icons[s]))) return now;
            last = now;
        }
        throw Stop("The box's name couldn't be read from the capture card's picture. It must be written in Latin letters or numbers. Then press Start.");
    }
    private static bool Alike(SwShIcon? a, SwShIcon? b) => a == null ? b == null : b != null && a.Is(b);

    internal void GoToBox(int box)
    {
        for (var i = 0; i < 6; i++)
        {
            var now = ReadBox();
            _boxes[_open = NameIndex(now.Name)] = new Box(now.Name, now.Icons);
            if (_open == box) return;
            var (n, by) = (_boxes.Count, box - _open);
            if (Math.Abs(by) > n / 2) by -= Math.Sign(by) * n;
            Press(by > 0 ? R : L, 450, Math.Abs(by));
        }
        throw Stop($"The box \"{_boxes[box].Name}\" wasn't found again. Press Start: it goes on from here.");
    }
    internal int NameIndex(string name)
    {
        var at = _boxes.FindIndex(b => b.Name == name);
        return at >= 0 ? at : throw Stop($"The name of the box \"{name}\" was read differently before. Press Start: it goes on from here.");
    }

    /// <summary>The arrow to a slot of the open box or a party place, checked.</summary>
    private void PointAt(bool party, int index)
    {
        for (var i = 0; i < 14; i++)
        {
            var c = eyes.Boxes(false).Cursor;
            if (c.Spot == (party ? SwShSpot.Party : SwShSpot.Slot) && c.Index == index) return;
            if (party)
                switch (c.Spot)
                {
                    case SwShSpot.Party: Press(index > c.Index ? DDOWN : DUP, 170, Math.Abs(index - c.Index)); break;
                    case SwShSpot.Slot: Press(DLEFT, 170, c.Index % 6 + 1); break;
                    case SwShSpot.PartyTitle: Press(DDOWN, 220); break;
                    default: Press(c.Spot == SwShSpot.None ? DLEFT : DDOWN, 220); break;
                }
            else
                switch (c.Spot)
                {
                    case SwShSpot.Slot:
                        // rows first: from the first column, left would leave for the party
                        if (index / 6 != c.Index / 6) Press(index / 6 > c.Index / 6 ? DDOWN : DUP, 170, Math.Abs(index / 6 - c.Index / 6));
                        if (index % 6 != c.Index % 6) Press(index % 6 > c.Index % 6 ? DRIGHT : DLEFT, 170, Math.Abs(index % 6 - c.Index % 6));
                        break;
                    case SwShSpot.Party or SwShSpot.PartyTitle: Press(DRIGHT, 220); break;
                    case SwShSpot.Below: Press(DUP, 220); break;
                    default: Press(DDOWN, 220); break;
                }
        }
        throw Stop("The arrow in the boxes doesn't get where it should. Check on the Switch what's in the way, then press Start: it goes on from here.");
    }

    /// <summary>The blue arrow: A picks up right away and puts down again.</summary>
    private void MovingMode()
    {
        for (var i = 0; i < 6; i++) { if (eyes.Boxes(false).Moves) return; Press(Y, 350); }
        throw Stop("The boxes didn't change to the blue arrow (Multipurpose). Check on the Switch what's in the way, then press Start: it goes on from here.");
    }

    internal void Survey()
    {
        OpenBoxes();
        _boxes.Clear();
        for (var i = 0; i < 32; i++)
        {
            var b = ReadBox();
            // the same box once more: the button got lost
            for (var again = 0; i > 0 && again < 3 && b.Name == _boxes[^1].Name && Enumerable.Range(0, PerBox).All(s => Alike(b.Icons[s], _boxes[^1].Icons[s])); again++) { Press(R, 450); b = ReadBox(); }
            if (i >= 8 && b.Name == _boxes[0].Name) break;       // once round: at least 8 boxes are open in every game
            if (_boxes.Any(x => x.Name == b.Name)) throw Stop($"Two boxes are both named \"{b.Name}\". The bot tells your boxes apart by their names, so give one another name, then press Start.");
            _boxes.Add(new Box(b.Name, b.Icons));
            _open = i;
            if (i < 31) Press(R, 450); else break;
        }
        // whatever ended the round, the box on the screen is read again before anything is done
    }

    // ---------------------------------------------------------------- the whole bot
    public string Run()
    {
        if (eyes.Where() is SwShPlace.HomeMenu) { Press(HOME, 2000); }
        ToOverworld();
        log("Looking through your boxes. This takes about half a minute.");
        Survey();
        if (settings.StartWithForm > 0)
        {
            log($"Starting with form {settings.StartWithForm}, as set.");
            _p.Finished = Math.Min(settings.StartWithForm, AlcremieForms.Count) - 1;
            _p.Storing = false;
            if (_p.Finished == 0) { _p.Boxes = new(); _p.Creams.Clear(); }
            settings.StartWithForm = 0;     // once: a stopped run goes on where it was
        }
        if (_p.Finished >= Forms)
            throw Stop($"The first {_p.Finished} forms are finished already, in {string.Join(", ", _p.Boxes)}. To make more, raise How Many Forms. For another collection, set Start With Form to 1.");
        var stored = _p.Storing && StoredBefore();
        ChooseBoxes();
        FindMilcery();

        var party = eyes.BoxParty().Where(n => n.Length > 0).ToList();
        var (inParty, made) = Resume(party);
        var need = Forms - _p.Finished - made;
        log($"{_milcery.Count + inParty - made} {Kind} found. {_p.Finished + made} of {Forms} forms are made, so {Math.Max(0, need)} are needed.");
        if (_milcery.Count + inParty - made < need)
            throw Stop($"There are {_milcery.Count + inParty - made} {Kind} in your boxes, and {need} are needed. Nothing was changed. To make fewer forms, lower How Many Forms.");
        if (_p.Own < 0 && party.Count >= 6) throw Stop("Your party is full, so no Milcery can join it to evolve. Put at least one Pokémon in your boxes, then press Start.");
        log($"The forms go into {string.Join(", ", _p.Boxes)}, in the order of Serebii's list.");

        try
        {
            if (stored && _p.Finished >= Forms) SaveGame("so nothing is lost");
            while (_p.Finished < Forms)
            {
                if (_p.Own < 0) { (inParty, made) = (Fetch(), 0); SaveGame("before evolving"); }
                for (; made < inParty; made++) Make(_p.Finished + made, _p.Own + made);
                Store(inParty);
                SaveGame("so nothing is lost");
            }
        }
        finally { if (_clockChanged) SetRight(); }
        ToOverworld();
        return $"Finished: {(Forms == AlcremieForms.Count ? "all 63" : $"the first {Forms}")} Alcremie forms are in {string.Join(", ", _p.Boxes)}, in order.";
    }

    private string Kind => settings.Milcery switch { MilceryChoice.Shiny_only => "shiny Milcery", MilceryChoice.Plain_only => "plain Milcery", _ => "Milcery" };
    private int BoxesNeeded => (Forms + PerBox - 1) / PerBox;

    private void ChooseBoxes()
    {
        if (_p.Finished > 0 || _p.Boxes.Count > 0 && _p.Own >= 0)
        {
            var first = _p.Boxes.Count > 0 ? _boxes.FindIndex(b => b.Name == _p.Boxes[0]) : -1;
            if (first < 0 || !Holds(first)) first = Enumerable.Range(0, _boxes.Count).Where(Holds).Select(b => (int?)b).FirstOrDefault() ?? -1;
            if (first < 0)
                throw Stop($"The {_p.Finished} forms made so far aren't in their boxes any more. Put them back in order, or set Start With Form in Bot settings to the first one that's missing (1 = all over again).");
            _p.Boxes = _boxes.Skip(first).Take(BoxesNeeded).Select(b => b.Name).ToList();
        }
        else
        {
            var first = Enumerable.Range(0, Math.Max(0, _boxes.Count - BoxesNeeded + 1)).Where(b => Enumerable.Range(0, Forms).All(f => _boxes[b + f / PerBox].Icons[f % PerBox] == null)).Select(b => (int?)b).FirstOrDefault()
                ?? throw Stop($"The Alcremie need {(BoxesNeeded == 1 ? "a box with free slots from the first on" : $"{BoxesNeeded} boxes next to each other that are empty (the last only as far as it's needed)")}. Free some, then press Start.");
            _p.Boxes = _boxes.Skip(first).Take(BoxesNeeded).Select(b => b.Name).ToList();
        }
        // the finished ones are there, all of one cream look the same, and the places after them are free
        bool Holds(int at) => at + BoxesNeeded <= _boxes.Count && Enumerable.Range(0, Forms).All(f =>
        {
            var there = _boxes[at + f / PerBox].Icons[f % PerBox];
            if (f >= _p.Finished) return there == null;
            return there != null && !there.Is(Milcery) && there.Is(_boxes[at + f / 7 * 7 / PerBox].Icons[f / 7 * 7 % PerBox] ?? there);
        });
    }

    /// <summary>Milcery by their icons; whether one is shiny is only on the panel at the right, so then the arrow goes to each.</summary>
    private void FindMilcery()
    {
        _milcery.Clear();
        for (var b = 0; b < _boxes.Count; b++)
            for (var s = 0; s < PerBox; s++)
                if (_boxes[b].Icons[s] is { } i && i.Is(Milcery)) _milcery.Add((b, s));
        if (settings.Milcery == MilceryChoice.Any) return;
        log($"Looking which of the {_milcery.Count} Milcery are shiny.");
        foreach (var at in _milcery.ToList())
        {
            if (_open != at.Box || at == _milcery[0]) GoToBox(at.Box);
            PointAt(false, at.Slot);
            bool? shiny = null;
            for (var i = 0; i < 6 && shiny == null; i++) { Wait(350); shiny = eyes.PanelShiny(); if (shiny == null) Press(PLUS, 500); }
            if (shiny == null) throw Stop("The panel that shows whether a Pokémon is shiny didn't open. Press + in the boxes yourself once, then press Start. Or set Milcery to Any in Bot settings.");
            if (shiny != (settings.Milcery == MilceryChoice.Shiny_only)) _milcery.Remove(at);
        }
    }

    /// <summary>What a stopped run left in the party: how many of the bot's own are in there, and how many of them evolved.</summary>
    private (int InParty, int Made) Resume(List<string> party)
    {
        if (_p.Own >= 0)
        {
            var mine = party.Skip(_p.Own).ToList();
            var made = mine.TakeWhile(n => Like(n, "Alcremie")).Count();
            if (mine.Count > 0 && mine.Skip(made).All(n => Like(n, "Milcery")))
            {
                log($"Going on: {mine.Count} of the bot's Pokémon are in your party, {made} of them evolved already.");
                return (mine.Count, made);
            }
            _p.Own = -1;
            _p.Save();
        }
        if (party.Any(n => Like(n, "Milcery")))
            throw Stop("There's a Milcery in your party. Put it in a box, then press Start: the bot takes them from the boxes itself.");
        return (0, 0);
    }

    // ---------------------------------------------------------------- fetching and storing
    /// <summary>As many Milcery as the party has room for (and forms are missing).</summary>
    private int Fetch()
    {
        OpenBoxes();
        ToBoxName();
        var own = eyes.BoxParty().Count(n => n.Length > 0);
        var n = Math.Min(6 - own, Forms - _p.Finished);
        if (n <= 0) throw Stop("Your party is full, so no Milcery can join it to evolve. Put at least one Pokémon in your boxes, then press Start: it goes on from here.");
        _p.Own = own;
        _p.Save();
        for (var i = 0; i < n; i++)
        {
            var at = _milcery[0];
            GoToBox(at.Box);
            if (_boxes[at.Box].Icons[at.Slot] is not { } icon || !icon.Is(Milcery)) throw Stop($"There's no Milcery in {_boxes[at.Box].Name}, slot {at.Slot + 1} any more. Press Start: the bot looks through your boxes again.");
            MovingMode();
            PointAt(false, at.Slot);
            if (!Until(() => Like(eyes.BoxedName(at.Slot), "Milcery"), 2500))
                throw Stop($"The Pokémon in {_boxes[at.Box].Name}, slot {at.Slot + 1} looks like a Milcery but isn't named that. If it has a nickname, take it out of the boxes. Then press Start.");
            Carry(false, at.Slot, true, own + i, "Milcery");
            _milcery.RemoveAt(0);
        }
        log($"{n} Milcery {(n == 1 ? "is" : "are")} in your party.");
        return n;
    }

    /// <summary>Picks one up, puts it down and checks both ends. The open box stays open.</summary>
    internal void Carry(bool fromParty, int from, bool toParty, int to, string name)
    {
        for (var tries = 0; ; tries++)
        {
            MovingMode();
            PointAt(fromParty, from);
            Hand(true);
            PointAt(toParty, to);
            Hand(false);
            ToBoxName();
            SwShBoxes now = null!;
            IReadOnlyList<string> party = null!;
            if (Until(() => { (now, party) = (eyes.Boxes(true), eyes.BoxParty()); return (toParty ? Like(party[to], name) : now.Icons[to] != null) && (fromParty || now.Icons[from] == null); }, 2000))
            {
                _boxes[_open] = _boxes[_open] with { Icons = now.Icons };
                return;
            }
            var still = fromParty ? Like(party[from], name) && now.Icons[to] == null : now.Icons[from] != null && party[to].Length == 0;
            if (!still || tries == 3)
                throw Stop($"The {name} didn't get where it should. Look at the Switch: if it's still being carried, press B. Then press Start: it goes on from here.");
        }
    }

    /// <summary>A until a Pokémon is in the hand, or out of it.</summary>
    private void Hand(bool full)
    {
        for (var i = 0; i < 4; i++) { Press(A, 400); if (Until(() => eyes.Boxes(false).Carrying == full, 1500)) return; }
        throw Stop($"The Pokémon couldn't be {(full ? "picked up" : "put down")}. Look at the Switch: if it's still being carried, press B. Then press Start: it goes on from here.");
    }

    /// <summary>Puts the new forms at their places, one by one from the top, and compares their icons.</summary>
    private void Store(int n)
    {
        for (; n > 0; n--)
        {
            OpenBoxes();
            var form = _p.Finished;
            GoToBox(NameIndex(_p.Boxes[form / PerBox]));
            if (_boxes[_open].Icons[form % PerBox] != null) throw Stop($"The place for {AlcremieForms.Name(form)} in {_p.Boxes[form / PerBox]}, slot {form % PerBox + 1} is taken. Move what's there, then press Start: it goes on from here.");
            _p.Storing = true;
            _p.Save();
            Carry(true, _p.Own, false, form % PerBox, "Alcremie");
            Stored(_boxes[_open].Icons[form % PerBox]!, n == 1);
        }
    }

    /// <summary>Stopped just after one was put at its place: it's there, but wasn't counted yet.</summary>
    private bool StoredBefore()
    {
        var box = _p.Finished / PerBox < _p.Boxes.Count ? _boxes.FindIndex(b => b.Name == _p.Boxes[_p.Finished / PerBox]) : -1;
        if (box >= 0 && _boxes[box].Icons[_p.Finished % PerBox] is { } icon && !icon.Is(Milcery)) { Stored(icon, false); return true; }
        _p.Storing = false;
        _p.Save();
        return false;
    }

    /// <summary>The next form is at its place: compares its icon with the others and counts it.</summary>
    private void Stored(SwShIcon icon, bool last)
    {
        var form = _p.Finished;
        var cream = form / AlcremieForms.Sweets.Length;
        var twin = _p.Creams.Where(c => c.Key != cream && c.Value.Is(icon)).Select(c => (int?)c.Key).FirstOrDefault();
        if (twin != null || _p.Creams.TryGetValue(cream, out var known) && !known.Is(icon))
            throw Stop($"Form {form + 1} should be {AlcremieForms.Name(form)}, but its icon looks {(twin is { } t ? "like " + AlcremieForms.Creams[t].Name : "different from the other " + AlcremieForms.Creams[cream].Name)}. " +
                       "The game was saved before this one evolved, so close it without saving to get the Milcery back. Check the Switch's clock and that there's room to spin, then press Start.");
        _p.Creams[cream] = icon;
        _p.Finished++;
        _p.Storing = false;
        if (last) _p.Own = -1;
        _p.Save();
        log($"Form {form + 1} of {AlcremieForms.Count} done: {AlcremieForms.Name(form)}, {_p.Boxes[form / PerBox]}, slot {form % PerBox + 1}.");
    }

    internal void SaveGame(string why)
    {
        log($"Saving the game {why}.");
        ToOverworld();
        Open(X, SwShPlace.XMenu, "The menu", 2500);
        Open(R, SwShPlace.Save, "The Save screen");
        // it shows the Switch's time, also when the bot was stopped with another one set
        TimeSpan? time = null;
        if (Until(() => (time = eyes.SaveTime()) != null, 1500)) { (_set, _setAt) = ((_setAt == default ? Now() : SwitchTime).Date + time!.Value, Now()); }
        Wait(300);
        // the game goes back to the overworld by itself once it's saved
        for (var i = 0; i < 4; i++) { Press(A, 500); if (At(SwShPlace.Overworld, 10_000)) return; }
        throw Stop("The game couldn't be saved. Check on the Switch what's in the way, then press Start: it goes on from here.");
    }

    // ---------------------------------------------------------------- one form
    /// <summary>Gives the Milcery at a party place its sweet, spins at the right time and waits until it's an Alcremie.</summary>
    private void Make(int form, int place)
    {
        var cream = AlcremieForms.Cream(form);
        for (var tries = 0; tries < 3; tries++)
        {
            Clock(cream);
            GiveSweet(place, AlcremieForms.Sweets[form % AlcremieForms.Sweets.Length]);
            ToOverworld();
            Wait(1200);
            log($"Next is form {form + 1} of {AlcremieForms.Count}: {AlcremieForms.Name(form)}. Spinning {(cream.Clockwise ? "clockwise" : "counterclockwise")} for {cream.SpinMs / 1000.0:0.#} seconds ({cream.When}).");
            _p.Evolving = true;
            _p.Save();
            pad.Spin(cream.Clockwise, cream.SpinMs);
            Evolving();
            OpenParty();
            string name = "";
            if (Until(() => (name = eyes.Party().Names[place]).Length > 0 && Like(name, "Alcremie"), 1500)) return;
            if (!Like(name, "Milcery")) throw Stop("The Milcery isn't at its place in your party any more. Check on the Switch, then press Start: it goes on from here.");
            log("Nothing evolved. Spinning again.");
        }
        throw Stop("The Milcery doesn't evolve when the character spins. Stand outside with some room around you, then press Start: it goes on from here.");
    }

    /// <summary>
    /// Waits for the evolution to begin and end. B would stop it, so only A is pressed, and only while no screen the bot knows is
    /// there: a stopped run may go on in a menu, where A would do something else.
    /// </summary>
    private void Evolving()
    {
        var began = 0;
        for (var i = 0; i < 24 && began < 2; i++) { Wait(400); began = eyes.Where() == SwShPlace.Unknown ? began + 1 : 0; }
        for (int i = 0, over = 0; began >= 2 && i < 90 && over < 4; i++)
        {
            // a flash can look like another screen for a moment, so it has to stay
            over = eyes.Where() != SwShPlace.Unknown ? over + 1 : 0;
            if (over > 0) Wait(500); else Press(A, 1100);
        }
        _p.Evolving = false;
        _p.Save();
    }

    // ---------------------------------------------------------------- the sweets
    /// <summary>How many steps down from where the search began each sweet was, so that it's found quickly the next time.</summary>
    private readonly Dictionary<string, int> _sweetAt = new();
    private int _bagAt;

    internal void GiveSweet(int place, string sweet)
    {
        for (var tries = 0; tries < 4; tries++)
        {
            if (!HeldItemMenu(place)) continue;
            if (Holding) { PutBack(); if (!HeldItemMenu(place)) continue; }        // from a stopped run, or something it held before
            Pick(SwShPlace.Party, "Open your Bag", () => eyes.Where() == SwShPlace.Bag);
            Wait(500);
            Find(sweet);
            Choices(SwShPlace.Bag);
            var said = "";
            Pick(SwShPlace.Bag, "Give to a Pokémon", () => (said = eyes.Message()).Contains("holding", StringComparison.OrdinalIgnoreCase));
            // the game writes the message letter by letter, the sweet's name comes last
            Until(() => { var now = eyes.Message(); if (now.Length > 0) said = now; return Named(said, sweet); }, 2500);
            var ok = said.Contains("holding", StringComparison.OrdinalIgnoreCase) && Named(said, sweet);
            CloseMessage();
            _bagAt = _sweetAt[sweet];
            if (ok) { log($"The {sweet} is given."); return; }
            ToOverworld();
        }
        throw Stop($"The {sweet} couldn't be given to the Milcery from your Bag. Check on the Switch what's in the way, then press Start: it goes on from here.");

        // the message breaks its lines anywhere, and only the seven sweets have to be told apart
        static bool Named(string said, string sweet) => said.Replace(" ", "").Contains(sweet.Split(' ')[0], StringComparison.OrdinalIgnoreCase);
    }

    private void CloseMessage() { for (var i = 0; i < 4; i++) { Press(A, 600); if (Until(() => eyes.Message().Length == 0, 1500)) return; } }

    /// <summary>The menu with "Open your Bag" of the Pokémon at a party place. False = the selection didn't get there.</summary>
    private bool HeldItemMenu(int place)
    {
        OpenParty();
        for (var i = 0; i < 10; i++)
        {
            var p = eyes.Party();
            if (p.At == place) { if (Like(p.Names[place], Raw)) break; throw Stop($"The {Raw} isn't at its place in your party any more. Check on the Switch, then press Start: it goes on from here."); }
            if (p.At < 0) Wait(250); else Press(place > p.At ? DDOWN : DUP, 180, Math.Abs(place - p.At));
        }
        if (eyes.Party().At != place) return false;
        Choices(SwShPlace.Party);
        Pick(SwShPlace.Party, "Held item", () => eyes.Popup(SwShPlace.Party)?.Lines.Any(l => Like(l, "Open your Bag")) == true);
        return true;
    }
    private bool Holding => eyes.Popup(SwShPlace.Party)?.Lines.Any(l => Like(l, "Put it back to your Bag")) == true;
    private void PutBack()
    {
        Pick(SwShPlace.Party, "Put it back to your Bag", () => eyes.Message().Length > 0);
        CloseMessage();
    }
    internal void TakeBack(int place) { if (HeldItemMenu(place) && Holding) PutBack(); ToOverworld(); }

    /// <summary>The Bag's cursor to a sweet: the pouch Other Items, then down line by line of what's on the screen. The list goes round.</summary>
    private void Find(string sweet)
    {
        for (var i = 0; i < 24 && !Like(eyes.Bag().Pouch, "Other Items"); i++) Press(DRIGHT, 400);
        if (_sweetAt.TryGetValue(sweet, out var known) && known != _bagAt) Scroll(known - _bagAt);
        var at = _sweetAt.TryGetValue(sweet, out known) ? known : _bagAt;
        // seven lines are seen at a time, so steps of six miss nothing, and the list goes round at its ends. If it's sorted by name
        // the way starts with bigger steps, smaller ones each time the sweet was passed
        var (way, step) = (0, 6);
        for (var i = 0; i < 160; i++)
        {
            var b = eyes.Bag();
            Trace?.Invoke($"bag {b.Item} at {b.At}: {string.Join('|', b.Lines)}; way {way} step {step}");
            if (Like(b.Item, sweet)) { _sweetAt[sweet] = at; return; }
            var line = b.At < 0 ? -1 : b.Lines.ToList().FindIndex(l => Like(l, sweet));
            if (b.At < 0) { Wait(250); continue; }
            if (line >= 0 && line != b.At) { Press(line > b.At ? DDOWN : DUP, 170, Math.Abs(line - b.At)); at += line - b.At; Wait(200); continue; }
            if (way == 0 || step > 6)
            {
                var seen = b.Lines.Where(l => l.Length > 0).ToList();
                var byName = seen.Count > 2 && seen.Zip(seen.Skip(1)).All(p => string.Compare(p.First, p.Second, StringComparison.OrdinalIgnoreCase) <= 0);
                var to = byName && string.Compare(sweet, seen[0], StringComparison.OrdinalIgnoreCase) < 0 ? -1 : 1;
                if (way == 0) (way, step) = (to, byName ? 24 : 6);
                else if (!byName) step = 6;
                else if (to != way) (way, step) = (to, step / 2);
            }
            Scroll(way * step);
            at += way * step;
        }
        throw Stop($"There's no {sweet} in your Bag. Get more, then press Start: it goes on from here.");
    }

    // ---------------------------------------------------------------- the clock
    private DateTime _set, _setAt;
    /// <summary>What the Switch's clock shows now, going by the Save screen or what the bot set it to.</summary>
    private DateTime SwitchTime => _setAt == default ? Now() : _set + (Now() - _setAt);

    private void Clock(AlcremieCream cream)
    {
        if (_setAt != default && cream.IsTime(SwitchTime)) return;
        log($"Changing the Switch's clock: {cream.When} for {cream.Name}.");
        SetClock(SwitchTime.Date.AddHours(cream.Hour).AddMinutes(cream.Minute));
    }

    /// <summary>The clock back to the PC's time, also when the bot is stopped.</summary>
    private void SetRight()
    {
        if (token.IsCancellationRequested) { log("Setting the Switch's clock right again first."); new AlcremieBoardRun(eyes, pad, settings, log, CancellationToken.None).SetRight(); return; }
        try
        {
            // stopped while one evolves: that ends first, with the time it began with
            if (_p.Evolving) { log("A Milcery is evolving. Waiting for that first."); Evolving(); }
            SetClock(Now());
            log("The Switch's clock is right again.");
        }
        catch (Exception e) when (e is EggStopException or IOException or TimeoutException) { log("The Switch's clock couldn't be set right again. Do that in System Settings > System > Date and Time, or turn on Synchronize Clock via Internet. " + e.Message); }
    }

    /// <summary>HOME Menu > System Settings > System > Date and Time, every line read before A is pressed.</summary>
    internal void SetClock(DateTime to)
    {
        for (var tries = 0; ; tries++)
        {
            for (var i = 0; i < 6 && eyes.Where() != SwShPlace.HomeMenu; i++) { Press(HOME, 1500); At(SwShPlace.HomeMenu, 1500); }
            // from here on it may be another time, also when the bot is stopped halfway
            _clockChanged = true;
            if (Go(to)) break;
            if (tries == 6) throw Stop("The Switch's Date and Time settings couldn't be reached or changed. The console must be set to English. Then press Start: it goes on from here.");
        }
        (_set, _setAt) = (to, Now());
        Press(HOME, 1500);
        At(SwShPlace.HomeMenu, 3000);
        Press(HOME, 2000);
        if (!At(SwShPlace.Overworld, 6000)) ToOverworld();
    }

    /// <summary>A on what was read, again if it got lost.</summary>
    private bool Enter(SwShPlace from, SwShPlace to)
    {
        for (var i = 0; i < 3 && eyes.Where() == from; i++) { Press(A, 900); if (At(to, 4000)) return true; }
        return eyes.Where() == to;
    }

    /// <summary>The numbers of the date dialog from the left; with AM and PM the hour counts from 0 to 11.</summary>
    private static int[] Fields(DateTime d, SwitchDateOrder order) => order switch
    {
        SwitchDateOrder.MonthDayYear => new[] { d.Month, d.Day, d.Year, d.Hour % 12, d.Minute, d.Hour / 12 },
        SwitchDateOrder.DayMonthYear => new[] { d.Day, d.Month, d.Year, d.Hour, d.Minute },
        _ => new[] { d.Year, d.Month, d.Day, d.Hour, d.Minute },
    };

    private bool Go(DateTime to)
    {
        for (var i = 0; ; i++)
        {
            var icon = eyes.HomeIcon();
            if (Like(icon, "System Settings")) break;
            if (i == 24) return false;
            Press(icon.Length == 0 ? DDOWN : DRIGHT, 260);
        }
        if (!Enter(SwShPlace.HomeMenu, SwShPlace.Settings)) return false;
        Wait(400);
        // System is the last one at the left
        for (var i = 0; !Like(eyes.Settings().Left, "System"); i++) { if (i == 12) return false; Press(DDOWN, 130, i == 0 ? 14 : 2); Wait(250); }
        for (var i = 0; eyes.Settings().Right.Length == 0; i++) { if (i == 5) return false; Press(DRIGHT, 400); }
        for (var i = 0; !Like(eyes.Settings().Right, "Date and Time"); i++) { if (i == 24) return false; Press(DDOWN, 330); }
        if (!Enter(SwShPlace.Settings, SwShPlace.DatePage)) return false;
        for (var i = 0; ; i++)
        {
            var page = eyes.DatePage();
            if (page.Synchronized == true)
            {
                _clockChanged = false;
                throw Stop("The Switch sets its clock over the internet, so the bot can't change it. Turn off Synchronize Clock via Internet in System Settings > System > Date and Time, go back to the game and press Start: it goes on from here.");
            }
            if (Like(page.Selected, "Date and Time")) break;
            if (i == 12) return false;
            Press(DDOWN, 350);
        }
        if (!Enter(SwShPlace.DatePage, SwShPlace.DateDialog)) return false;

        // the frame starts on the first field. Where it is isn't read but counted, and checked by which number changes
        var field = 0;
        void Field(int n) { if (n != field) Press(n > field ? DRIGHT : DLEFT, 170, Math.Abs(n - field)); field = n; }
        static int Round(int by, int of) => by > of / 2 ? by - of : by < -of / 2 ? by + of : by;
        for (var tries = 0; tries < 30; tries++)
        {
            Wait(250);
            if (eyes.DateDialog(out var order) is not { } now) continue;
            var (n, t) = (Fields(now, order), Fields(to, order));
            var wrong = Enumerable.Range(0, n.Length).Where(f => n[f] != t[f]).ToList();
            if (wrong.Count == 0)
            {
                Field(n.Length);
                // A on a field only goes to the next one, on OK it sets the clock
                for (var i = 0; i < 8 && eyes.Where() == SwShPlace.DateDialog; i++) Press(A, 700);
                return At(SwShPlace.DatePage, 3000);
            }
            var at = wrong[0];
            Field(at);
            var by = t[at] - n[at];
            // the month, the hour and the minute go round; AM and PM change with either
            if (order == SwitchDateOrder.MonthDayYear) by = at switch { 0 => Round(by, 12), 3 => Round(by, 12), 4 => Round(by, 60), 5 => -1, _ => by };
            else by = at switch { 3 => Round(by, 24), 4 => Round(by, 60), 1 => Round(by, 12), _ => by };
            Press(by > 0 ? DUP : DDOWN, 130, Math.Abs(by));
            Wait(200);
            if (eyes.DateDialog(out _) is not { } then) continue;
            var changed = Enumerable.Range(0, n.Length).Where(f => Fields(then, order)[f] != n[f]).ToList();
            if (changed.Count > 0 && !changed.Contains(at)) field = changed[0];
            else if (changed.Count == 0) { Press(DLEFT, 170); field = Math.Max(0, field - 1); }
        }
        Press(B, 600);
        return false;
    }
}

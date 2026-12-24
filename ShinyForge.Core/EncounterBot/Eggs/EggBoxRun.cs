using System.Diagnostics;
using PKHeX.Core;
using static ShinyForge.EncounterBot.SwitchButton;

namespace ShinyForge.EncounterBot;

/// <summary>The egg box program can't go on; the message says why and what to do.</summary>
public sealed class EggStopException(string message) : InvalidOperationException(message);

/// <summary>
/// Collects eggs from the Nursery until every box is full or enough are there, saves the game and stops. It hatches and releases
/// nothing. The Alcremie forms bot (the other part of this class) moves Pokémon in the boxes the same way.
///
/// It can't see the screen, so everything is checked in the game's memory: which eggs came in, whether the boxes are full, that
/// a Pokémon really moved.
/// </summary>
public sealed partial class EggBoxRun
{
    private const int Retries = 4;

    private readonly PokeRoutineExecutorBase _bot;
    private readonly IEggGame _g;
    private readonly EggInput _in;
    private readonly Action<string> _log;
    private readonly EggTimings _t;
    private EggSession _s = null!;

    /// <summary>What's in the boxes, as last read.</summary>
    private readonly PKM?[][] _boxes;
    // the PC's cursor while the boxes are open
    private bool _inParty;
    private int _row, _col;
    private int? _box;
    /// <summary>The PC's cursor grabs several at once (Y twice), instead of the menu for one.</summary>
    private bool _multi;
    /// <summary>What's being taken from the boxes.</summary>
    private Func<PKM, bool> _wanted = _ => false;

    public EggBoxRun(PokeRoutineExecutorBase bot, IEggGame game, int extraMs, Action<string> log)
    {
        (_bot, _g, _log, _t) = (bot, game, log, game.Timings);
        _in = new EggInput(bot, extraMs);
        _alc = game as IAlcremieGame;
        _boxes = Enumerable.Range(0, game.Boxes).Select(_ => new PKM?[30]).ToArray();
    }

    private static string Name(PKM pk) => SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English);
    private static ulong Key(PKM pk) => EggSession.Key(pk);
    private IEnumerable<(int Box, int Slot, PKM Pk)> Boxed() =>
        _boxes.SelectMany((b, i) => b.Select((p, j) => (Box: i, Slot: j, Pk: p))).Where(x => x.Pk != null).Select(x => (x.Box, x.Slot, x.Pk!));

    /// <summary>The whole program, from where the last run stopped. Returns a summary.</summary>
    public async Task<string> Run(CancellationToken token)
    {
        if (_alc?.Forms != null) return await MakeForms(token).ConfigureAwait(false);
        _s = EggSession.Open(_g.RunName);
        await ReadBoxes(token).ConfigureAwait(false);
        if (_boxes.All(b => b.All(p => p != null)) || BoxesFull() && Boxed().Any(b => _s.IsMine(b.Pk)))
            throw new EggStopException("Every box is full already, so there's no room for more eggs. Hatch or release some, then press Start.");
        var party = await _g.ReadParty(token).ConfigureAwait(false);
        // a stopped run whose eggs are all gone (hatched and released, an older save loaded...) is over
        if (_s.Before.Count > 0 && !party.Concat(Boxed().Select(b => b.Pk)).Any(_s.IsMine)) _s.Restart();
        if (_s.Before.Count == 0)
        {
            _s.Before = party.Concat(Boxed().Select(b => b.Pk)).Select(Key).ToHashSet();
            _s.Save();
            _log($"{Boxed().Count()} Pokémon and eggs are in your boxes already. They stay as they are.");
        }
        else _log($"Going on collecting: {_s.Collected} eggs so far.");
        await Collect(token).ConfigureAwait(false);
        if (_g.Settings.SaveTheGame) await SaveGame("with the new eggs", token).ConfigureAwait(false);
        await ToOverworld(token).ConfigureAwait(false);
        _s.Done = true;
        _s.Save();
        return $"Finished: {_s.Collected} eggs collected. The egg cheat is still on: switch it off in EdiZon before you hatch them.";
    }

    // ---------------------------------------------------------------- reading
    private async Task ReadBoxes(CancellationToken token)
    {
        for (var b = 0; b < _boxes.Length; b++) _boxes[b] = await _g.ReadBox(b, token).ConfigureAwait(false);
    }

    private void NoteEggs(IEnumerable<PKM?> seen)
    {
        foreach (var pk in seen)
            if (pk is { IsEgg: true } && !_s.Before.Contains(Key(pk))) _s.Mine.Add(Key(pk));
    }

    /// <summary>This run's eggs, with those that hatched in the party from the walking.</summary>
    private int CountMine(List<PKM> party) => party.Count(_s.IsMine) + Boxed().Count(b => _s.IsMine(b.Pk));

    /// <summary>The walk to the next egg brings those in the party closer to hatching, so one can hatch all the same.</summary>
    private void NoteHatched(List<PKM> party)
    {
        foreach (var pk in party.Where(p => !p.IsEgg && _s.IsMine(p) && !_s.Seen.Contains(Key(p))))
        {
            _s.Seen.Add(Key(pk));
            _s.Save();
            _log($"An egg in your party hatched from the walking: {(pk.IsShiny ? "SHINY " : "")}{Name(pk)}, {pk.Nature}, IVs {pk.IV_HP}/{pk.IV_ATK}/{pk.IV_DEF}/{pk.IV_SPA}/{pk.IV_SPD}/{pk.IV_SPE}. It stays with you.");
            _g.Hatched(pk);
            if (pk.IsShiny) _g.KeptShiny(pk);
        }
    }

    private static int Copies(IEnumerable<PKM> party, PKM of) => party.Count(p => Key(p) == Key(of));

    /// <summary>What's in <paramref name="after"/> but wasn't in <paramref name="before"/> (two eggs can be exact copies, so they're counted).</summary>
    private static PKM? Arrived(List<PKM> before, List<PKM> after) => after.FirstOrDefault(p => Copies(after, p) > Copies(before, p));

    /// <summary>Every slot up to the last box in use is taken. Boxes are unlocked eight at a time, so the last one must end such a group.</summary>
    private bool BoxesFull()
    {
        var last = Array.FindLastIndex(_boxes, b => b.Any(p => p != null));
        return last >= 0 && (last + 1) % 8 == 0 && _boxes.Take(last + 1).All(b => b.All(p => p != null));
    }

    // ---------------------------------------------------------------- collecting
    private async Task Collect(CancellationToken token)
    {
        var max = Math.Max(0, _g.Settings.MaxEggs);
        _log($"Collecting eggs until {(max > 0 ? $"there are {max}" : "every box is full")}. The cheat must be on now.");
        if (await _g.CheatIsWriting(token).ConfigureAwait(false) && !_s.CheatSeen)
        {
            _s.CheatSeen = true;
            _s.Save();
            _log("The cheat is on: it can be seen in the game's memory.");
        }
        var perSecond = Math.Clamp(_g.Settings.PressesPerSecond, 1, Services.TurboService.MaxWifi);
        var filling = FirstBoxWithRoom();
        var party = await _g.ReadParty(token).ConfigureAwait(false);
        NoteEggs(party);
        var count = CountMine(party);
        var quiet = Stopwatch.StartNew();
        var said = Stopwatch.StartNew();
        var saidCount = count;
        var (all, had) = (Stopwatch.StartNew(), count);
        var everReady = false;
        while (!(max > 0 && count >= max) && !_boxes.All(b => b.All(p => p != null)))
        {
            if (await _g.EggReady(token).ConfigureAwait(false) is { } ready) everReady |= await WalkForEgg(ready, perSecond, token).ConfigureAwait(false);
            else
            {
                everReady = true;
                // Pokémon Automation's egg fetcher: A takes the egg, then B alone ends the talk
                await Mash("A", 4800, perSecond, token).ConfigureAwait(false);
                await Mash("B", 4160, perSecond, token).ConfigureAwait(false);
            }
            party = await _g.ReadParty(token).ConfigureAwait(false);
            NoteEggs(party);
            // eggs fill the party first and then the boxes, but the party may be read late, so the boxes are always looked at
            _boxes[filling] = await _g.ReadBox(filling, token).ConfigureAwait(false);
            NoteEggs(_boxes[filling]);
            if (CountMine(party) == count || _boxes[filling].All(p => p != null))
            {
                // full, or the game fills another box: look at all of them
                var before = _boxes.Select(b => b.Count(p => p != null)).ToArray();
                await ReadBoxes(token).ConfigureAwait(false);
                foreach (var b in _boxes) NoteEggs(b);
                var at = Array.FindIndex(_boxes, b => b.Count(p => p != null) is var n && n < 30 && n > before[Array.IndexOf(_boxes, b)]);
                filling = at >= 0 ? at : FirstBoxWithRoom();
            }
            var now = CountMine(party);
            if (now > count) { quiet.Restart(); _s.Collected = now; _s.Save(); }
            count = now;
            NoteHatched(party);
            if (count >= 8 && _s.Mine.Count <= count / 2)
                throw new EggStopException($"This cheat gives the same egg again and again: {count} eggs, but only {_s.Mine.Count} different. They'd all hatch into the same Pokémon, " +
                                           "so more of them can't bring a shiny. Use a cheat that makes a new egg each time.");
            if (said.Elapsed > TimeSpan.FromMinutes(1))
            {
                _log($"{count} eggs collected ({count - saidCount} in the last minute).");
                saidCount = count;
                said.Restart();
            }
            if (quiet.Elapsed < TimeSpan.FromSeconds(Math.Max(8, 90 * EggInput.Speed))) continue;
            if (count > 0 && BoxesFull()) break;
            if (!everReady)
                throw new EggStopException("The character walked, but the game never had an egg ready. Check that both parents are in the Route 5 Nursery and that the " +
                                           "cheat is on. If it is, its code is probably wrong for your game: some cheat files for Sword have Shield's addresses. " +
                                           "The User Guide lists the right ones for Sword. Restart the game after changing the cheat file, then press Start.");
            throw new EggStopException($"No egg came in for a while ({count} collected so far), and your boxes aren't full. Check that the cheat is on, that both " +
                                       "parents are in the Nursery, that you face the person who hands out the eggs, and that Send to Boxes is set to Automatic in the " +
                                       "game's options. Then press Start: it goes on from here.");
        }
        if (count == 0) throw new EggStopException("Every box is full already, so there's no room for eggs. Free some boxes, then press Start.");
        _s.Collected = count;
        _log(max > 0 && count >= max ? $"{count} eggs collected, as set. Collecting is done."
            : $"Every box is full: {count} eggs collected. Collecting is done.");
        if (count > had) _log($"That took {all.Elapsed.TotalSeconds / (count - had):0.0} seconds per egg.");
        _s.Save();
    }

    /// <summary>Walks a little beside the Nursery until an egg waits, then takes it. False when none turned up.</summary>
    private async Task<bool> WalkForEgg(bool ready, int perSecond, CancellationToken token)
    {
        if (!ready)
        {
            await LeaveTalk(perSecond, token).ConfigureAwait(false);
            await _g.WalkLap(token).ConfigureAwait(false);
            if (await _g.EggReady(token).ConfigureAwait(false) != true) return false;
        }
        // Pokémon Automation's way: A until the egg is given, then B alone goes through the rest. Its program sees on the picture
        // that the egg was given; here the game's memory says so. B before that would turn the egg down.
        for (var i = 0; i < 25 && await _g.EggReady(token).ConfigureAwait(false) == true; i++)
        {
            await Mash("A", 375, perSecond, token).ConfigureAwait(false);
            // an egg waits, but A starts no talk: an egg that hatched in the party cut the last lap short, so she isn't in front any more
            if (i % 5 != 4 || !await _g.InOverworld(token).ConfigureAwait(false) || await _g.EggReady(token).ConfigureAwait(false) != true) continue;
            _log("Nobody answers, so the character isn't in front of the lady any more. Walking back to her.");
            await _g.BackToNursery(token).ConfigureAwait(false);
        }
        await LeaveTalk(perSecond, token).ConfigureAwait(false);
        return true;
    }

    private async Task LeaveTalk(int perSecond, CancellationToken token)
    {
        for (var i = 0; i < 15 && !await _g.InOverworld(token).ConfigureAwait(false); i++) await Mash("B", 600, perSecond, token).ConfigureAwait(false);
    }

    private Task Mash(string button, int ms, int perSecond, CancellationToken token) =>
        _bot.Connection.Turbo(button, perSecond, TimeSpan.FromMilliseconds(ms), token, EggInput.Speed);

    private int FirstBoxWithRoom() => Math.Max(0, Array.FindIndex(_boxes, b => b.Any(p => p == null)));

    // ---------------------------------------------------------------- menus
    /// <summary>B until the overworld is back (hatching, message boxes, menus).</summary>
    private async Task ToOverworld(CancellationToken token)
    {
        await _in.Press(B, 500, token, 4).ConfigureAwait(false);
        var free = 0;
        for (var i = 0; i < 90; i++)
        {
            free = await _g.InOverworld(token).ConfigureAwait(false) ? free + 1 : 0;
            if (free >= 3) return;
            await _in.Press(B, 500, token).ConfigureAwait(false);
        }
        _log("Can't tell whether the game is back in the overworld (is the console language right in Bot settings?). Going on.");
    }

    private async Task SaveGame(string why, CancellationToken token)
    {
        _log($"Saving the game {why}.");
        await ToOverworld(token).ConfigureAwait(false);
        await _in.Press(X, _t.OpenMenu, token).ConfigureAwait(false);
        await _in.Press(R, 2200, token).ConfigureAwait(false);
        await _in.Press(A, 6000, token).ConfigureAwait(false);
        await ToOverworld(token).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- the PC
    private async Task OpenBoxes(CancellationToken token)
    {
        await ToOverworld(token).ConfigureAwait(false);
        var box = await _g.CurrentBox(token).ConfigureAwait(false);
        if (box is >= 0 && box < _boxes.Length) _box = box;
        await FindBoxes(token).ConfigureAwait(false);
        (_inParty, _row, _col, _multi) = (false, 0, 0, false);
    }

    /// <summary>
    /// X, Pokémon, R - and then a look whether the boxes really opened: only there does R change the box number in the game's memory.
    /// If not, the menu's cursor was on something else. It remembers its place and goes round within its row, so every icon is
    /// tried, one row and then the other.
    /// </summary>
    private async Task FindBoxes(CancellationToken token)
    {
        SwitchButton? move = null;
        for (int tries = 0, right = 0; tries < 15; tries++)
        {
            await _in.Press(X, _t.OpenMenu, token).ConfigureAwait(false);
            if (move is { } to) await _in.Press(to, 400, token).ConfigureAwait(false);
            await _in.Press(A, _t.ToPokemon, token).ConfigureAwait(false);
            await _in.Press(R, _t.ToBoxes, token).ConfigureAwait(false);
            if (await _g.CurrentBox(token).ConfigureAwait(false) is not { } box) return;     // the game's memory doesn't say
            await _in.Press(R, _t.ChangeBox, token).ConfigureAwait(false);
            if (await BoxChanged(box, token).ConfigureAwait(false) is { } next)
            {
                await _in.Press(L, _t.ChangeBox, token).ConfigureAwait(false);
                _box = await BoxChanged(next, token).ConfigureAwait(false) ?? next;
                _menuSure = true;
                if (tries > 0) _log("Found it: the boxes are open.");
                return;
            }
            _menuSure = false;
            if (tries == 0) _log("The boxes didn't open, so the X menu's cursor isn't on Pokémon. Looking for it.");
            if (await LeaveApp(token).ConfigureAwait(false)) (move, right) = right++ < 4 ? (DRIGHT, right) : (DDOWN, 0);
            else (move, right) = (DUP, 0);      // the Pokémon Camp: Pokémon is right above it, unless the icons were moved
        }
        throw new EggStopException("Pokémon wasn't found in the X menu. Open the X menu, put the cursor on Pokémon, close it with B, then press Start: it goes on from here.");
    }

    /// <summary>The open box once it's another one than <paramref name="was"/>, or null if it stays the same.</summary>
    private async Task<int?> BoxChanged(int was, CancellationToken token)
    {
        for (var i = 0; i < 4; i++)
        {
            if (i > 0) await EggInput.Wait(300, token).ConfigureAwait(false);
            if (await _g.CurrentBox(token).ConfigureAwait(false) is { } now && now != was) return now;
        }
        return null;
    }

    /// <summary>Back to the overworld from whatever was opened in the X menu. False when it was the Pokémon Camp: B only asks whether to quit there, and A says yes.</summary>
    private async Task<bool> LeaveApp(CancellationToken token)
    {
        for (var i = 0; i < 5; i++)
        {
            if (await _g.InOverworld(token).ConfigureAwait(false)) return true;
            await _in.Press(B, _t.LeaveBoxes, token).ConfigureAwait(false);
        }
        for (var i = 0; i < 6 && !await _g.InOverworld(token).ConfigureAwait(false); i++)
        {
            await _in.Press(B, _t.LeaveBoxes, token).ConfigureAwait(false);
            await _in.Press(A, 6500, token).ConfigureAwait(false);
        }
        return false;
    }

    /// <summary>The X menu's cursor is on Pokémon: the boxes were opened from there and nothing else since.</summary>
    private bool _menuSure;

    private async Task CloseBoxes(CancellationToken token)
    {
        await _in.Press(B, _t.LeaveBoxes, token, 3).ConfigureAwait(false);
        await ToOverworld(token).ConfigureAwait(false);
    }

    /// <summary>Moves the cursor. Between the party and a box it always goes along the top row, where the two are level.</summary>
    private async Task GoTo(bool party, int row, int col, CancellationToken token)
    {
        Task Go(SwitchButton b, int times) => _in.Press(b, _t.Scroll, token, times);
        if (party != _inParty)
        {
            await Go(DUP, _row).ConfigureAwait(false);
            _row = 0;
            var c = party ? _col : col;
            var leftwards = c >= 3 != party;    // round the edge for the far columns
            await Go(leftwards ? DLEFT : DRIGHT, c >= 3 ? 6 - c : c + 1).ConfigureAwait(false);
            (_inParty, _col) = (party, party ? 0 : col);
        }
        if (row != _row) await Go(row > _row ? DDOWN : DUP, Math.Abs(row - _row)).ConfigureAwait(false);
        if (!party && col != _col) await Go(col > _col ? DRIGHT : DLEFT, Math.Abs(col - _col)).ConfigureAwait(false);
        (_row, _col) = (row, party ? 0 : col);
    }

    /// <summary>
    /// Picks up what's at one place and puts it down at another (one Pokémon on another: they change places). A slot is box slot 0-29
    /// or a party row. With a <paramref name="count"/>, that many from there downwards are grabbed at once.
    /// </summary>
    private async Task Carry((bool Party, int Slot) from, (bool Party, int Slot) to, CancellationToken token, int count = 1)
    {
        static (int Row, int Col) At((bool Party, int Slot) p) => p.Party ? (p.Slot, 0) : (p.Slot / 6, p.Slot % 6);
        // Y goes round: one, change places, several
        if (count > 1 != _multi) await _in.Press(Y, 400, token, _multi ? 1 : 2).ConfigureAwait(false);
        _multi = count > 1;
        await GoTo(from.Party, At(from).Row, At(from).Col, token).ConfigureAwait(false);
        if (_multi)
        {
            await _in.Press(A, 400, token).ConfigureAwait(false);
            await _in.Press(DDOWN, _t.Scroll, token, count - 1).ConfigureAwait(false);
            await _in.Press(A, _t.PickUp, token).ConfigureAwait(false);      // the cursor is back at the top one, which it holds now
        }
        else
        {
            await _in.Press(A, _t.BoxMenu, token).ConfigureAwait(false);
            await _in.Press(A, _t.PickUp, token).ConfigureAwait(false);      // "Move" is the first choice
        }
        await GoTo(to.Party, At(to).Row, At(to).Col, token).ConfigureAwait(false);
        await _in.Press(A, _t.PickUp, token).ConfigureAwait(false);
    }

    /// <summary>Reads the party until it's as expected (a moment after a move), or for a few seconds. Returns the last reading.</summary>
    private async Task<(bool Ok, List<PKM> Party)> PartyUntil(Func<List<PKM>, bool> expected, CancellationToken token)
    {
        var party = new List<PKM>();
        for (var i = 0; i < 8; i++)
        {
            if (i > 0) await EggInput.Wait(500, token).ConfigureAwait(false);
            party = await _g.ReadParty(token).ConfigureAwait(false);
            if (expected(party)) return (true, party);
        }
        return (false, party);
    }

    private async Task Reopen(string why, CancellationToken token)
    {
        _log(why + " Closing the boxes and opening them again.");
        await CloseBoxes(token).ConfigureAwait(false);
        await ReadBoxes(token).ConfigureAwait(false);
        await OpenBoxes(token).ConfigureAwait(false);
    }

    private async Task GoToBox(int box, CancellationToken token)
    {
        if (_box is not { } now) throw new EggStopException("Can't tell which box is open. Close the menus, then press Start: it goes on from here.");
        if (now == box) return;
        if (_inParty) await GoTo(false, 0, 0, token).ConfigureAwait(false);
        for (var i = 0; i < 4 && now != box; i++)
        {
            await _in.Press(box > now ? R : L, _t.ChangeBox, token, Math.Abs(box - now)).ConfigureAwait(false);
            now = await _g.CurrentBox(token).ConfigureAwait(false) ?? box;      // a lost press shows, where the game's memory says
        }
        _box = now;
    }

    /// <summary>
    /// The next ones to grab together: wanted ones right below each other in a column, at most <paramref name="room"/>. First whole
    /// groups that fill the room exactly, then the longest that fit, and only then a part of a longer one, so full columns stay whole.
    /// </summary>
    private (int Box, int Slot, int Count)? NextRun(int room)
    {
        var runs = new List<(int Box, int Slot, int Count)>();
        for (var b = 0; b < _boxes.Length; b++)
            for (var col = 0; col < 6; col++)
                for (var row = 0; row < 5; row++)
                {
                    var n = 0;
                    while (row + n < 5 && _boxes[b][(row + n) * 6 + col] is { } pk && _wanted(pk)) n++;
                    if (n == 0) continue;
                    runs.Add((b, row * 6 + col, n));
                    row += n;
                }
        if (runs.Count == 0) return null;
        var best = runs.OrderByDescending(r => r.Count <= room ? r.Count : 0).ThenBy(r => Math.Abs(r.Box - (_box ?? 0))).ThenBy(r => r.Slot % 6).ThenBy(r => r.Slot / 6).First();
        return best with { Count = Math.Min(best.Count, room) };
    }

    /// <summary>Fills the party with what's <see cref="_wanted"/>, a whole column at once where that's possible.</summary>
    private async Task Take(CancellationToken token)
    {
        for (var failed = 0; ;)
        {
            var party = await _g.ReadParty(token).ConfigureAwait(false);
            if (party.Count >= 6 || NextRun(1) == null) return;
            // one at a time when grabbing several doesn't work
            var run = NextRun(failed < 2 ? 6 - party.Count : 1)!.Value;
            var them = Enumerable.Range(0, run.Count).Select(i => _boxes[run.Box][run.Slot + 6 * i]!).ToList();
            await GoToBox(run.Box, token).ConfigureAwait(false);
            await Carry((false, run.Slot), (true, party.Count), token, run.Count).ConfigureAwait(false);
            var want = party.Concat(them).Select(Key).ToList();
            var (_, after) = await PartyUntil(p => p.Select(Key).SequenceEqual(want) || run.Count == 1 && Arrived(party, p) != null, token).ConfigureAwait(false);
            if (await NoteArrivals(party, after, run.Slot, token).ConfigureAwait(false)) { failed = 0; continue; }
            if (++failed > Retries) throw new EggStopException($"The {Name(them[0])} couldn't be moved from the box to your party. Check on the Switch what's in the way, then press Start: it goes on from here.");
            await Reopen(run.Count > 1 ? "The column didn't move." : $"The {Name(them[0])} didn't move.", token).ConfigureAwait(false);
        }
    }

    /// <summary>Deals with everything that came into the party (<see cref="NoteArrival"/>). True when something wanted did.</summary>
    private async Task<bool> NoteArrivals(List<PKM> before, List<PKM> after, int slot, CancellationToken token)
    {
        var had = before.Select(Key).ToList();
        var came = after.Where(p => !had.Remove(Key(p))).ToList();
        foreach (var pk in came)
            await NoteArrival(pk, await _g.ReadParty(token).ConfigureAwait(false), slot, token).ConfigureAwait(false);
        return came.Any(_wanted);
    }

    /// <summary>
    /// Something came from the open box's <paramref name="slot"/> into the party: that says which box is open. One of the user's own
    /// Pokémon (another box was open than thought) goes straight back.
    /// </summary>
    private async Task NoteArrival(PKM pk, List<PKM> party, int slot, CancellationToken token)
    {
        var from = Boxed().Where(b => Key(b.Pk) == Key(pk)).OrderByDescending(b => b.Slot == slot).ThenByDescending(b => b.Box == _box).Select(b => ((int Box, int Slot)?)(b.Box, b.Slot)).FirstOrDefault();
        if (from is { } f) { _box = f.Box; _boxes[f.Box][f.Slot] = null; }
        if (_wanted(pk)) return;
        if (from is { } own) slot = own.Slot;
        await Carry((true, party.FindLastIndex(p => Key(p) == Key(pk))), (false, slot), token).ConfigureAwait(false);
        var (back, _) = await PartyUntil(p => Copies(p, pk) < Copies(party, pk), token).ConfigureAwait(false);
        if (!back) throw new EggStopException($"Your {Name(pk)} came into the party by mistake and couldn't be put back. Put it in a box yourself, then press Start: it goes on from here.");
        if (from is { } g) _boxes[g.Box][g.Slot] = pk;
    }
}

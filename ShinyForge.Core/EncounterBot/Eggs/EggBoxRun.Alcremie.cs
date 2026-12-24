using PKHeX.Core;
using static ShinyForge.EncounterBot.SwitchButton;

namespace ShinyForge.EncounterBot;

/// <summary>
/// The Alcremie forms bot: gives each Milcery in the boxes its sweet, evolves it by the right spin at the right time of day, checks
/// it and puts it at its place in Serebii's order.
/// </summary>
public sealed partial class EggBoxRun
{
    private readonly IAlcremieGame? _alc;
    private const int PerBox = 30;

    // ---------------------------------------------------------------- the Alcremie forms bot
    /// <summary>The box the sorted Alcremie begin in.</summary>
    private int _firstBox;
    private AlcremieSettings Making => _alc!.Forms!;
    private int Forms => Math.Clamp(Making.HowManyForms, 1, AlcremieForms.Count);

    private bool MayUse(PKM? pk) => pk is { IsEgg: false } && Making.Milcery switch { MilceryChoice.Shiny_only => pk.IsShiny, MilceryChoice.Plain_only => !pk.IsShiny, _ => true };
    /// <summary>One that may be evolved. What it holds would be lost, so only those with nothing or a sweet.</summary>
    private bool IsMilcery(PKM? pk) => MayUse(pk) && pk!.Species == (ushort)Species.Milcery && (pk.HeldItem == 0 || AlcremieForms.IsSweet(pk.HeldItem));
    private int CountMilcery(List<PKM> party) => party.Count(IsMilcery) + Boxed().Count(b => IsMilcery(b.Pk));

    /// <summary>Boxes are unlocked eight at a time, so those up to the end of the last group in use can be opened.</summary>
    private int LastUnlocked() => Math.Min(_boxes.Length, (Math.Max(Array.FindLastIndex(_boxes, b => b.Any(p => p != null)), 0) / 8 + 1) * 8) - 1;

    private (int Box, int Slot) Place(int form) => (_firstBox + form / PerBox, form % PerBox);
    private bool IsFinished(int form) => Place(form) is var (b, s) && _boxes[b][s] is { } pk && MayUse(pk) && AlcremieForms.Of(pk) == form;

    /// <summary>
    /// Three boxes in a row whose 63 places are free, or taken only by Milcery to use or the right Alcremie. Which forms are finished
    /// is seen there, so the boxes with the most of them are the ones an earlier run began.
    /// </summary>
    private void ChooseBoxes()
    {
        bool Fits(int first) => first + (AlcremieForms.Count - 1) / PerBox <= LastUnlocked() && Enumerable.Range(0, AlcremieForms.Count).All(f =>
            _boxes[first + f / PerBox][f % PerBox] is not { } pk || IsMilcery(pk) || MayUse(pk) && AlcremieForms.Of(pk) == f);
        int Finished(int first) { _firstBox = first; return Enumerable.Range(0, AlcremieForms.Count).Count(IsFinished); }
        var fit = Enumerable.Range(0, _boxes.Length).Where(Fits).ToList();
        if (fit.Count == 0)
            throw new EggStopException("The Alcremie need three boxes next to each other (the third only up to slot 3) without other Pokémon in them. Free some boxes, then press Start. " +
                                       "Milcery that hold something other than a sweet count as other Pokémon.");
        _firstBox = fit.OrderByDescending(Finished).ThenBy(b => b).First();
    }

    private int Done() => Enumerable.Range(0, Forms).Count(IsFinished);

    /// <summary>The next form to make: the first that's missing, or when the clock isn't changed, the first whose time it is.</summary>
    private int? NextForm() => Enumerable.Range(0, Forms).Where(f => !IsFinished(f) && (Making.TimeOfDay == TimeChange.Over_WiFi || AlcremieForms.Cream(f).IsTime(Now()))).Select(f => (int?)f).FirstOrDefault();

    /// <summary>The time now (the self test has its own).</summary>
    internal static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>The whole bot: recognizes the Milcery and the forms that are finished, and makes the rest one by one.</summary>
    private async Task<string> MakeForms(CancellationToken token)
    {
        var kind = Making.Milcery switch { MilceryChoice.Shiny_only => "shiny Milcery", MilceryChoice.Plain_only => "plain Milcery", _ => "Milcery" };
        // stopped while one was evolving: B would call that off
        if (!await _g.InOverworld(token).ConfigureAwait(false) &&
            (await _g.ReadParty(token).ConfigureAwait(false)).FirstOrDefault(p => IsMilcery(p) && AlcremieForms.IsSweet(p.HeldItem)) is { } halfway)
            await Evolved(Key(halfway), token).ConfigureAwait(false);
        await ToOverworld(token).ConfigureAwait(false);
        await ReadBoxes(token).ConfigureAwait(false);
        var party = await _g.ReadParty(token).ConfigureAwait(false);
        foreach (var p in party.Where(p => p.Species == (ushort)Species.Milcery && !p.IsEgg && p.HeldItem != 0 && !AlcremieForms.IsSweet(p.HeldItem)))
            _log($"A Milcery in your party holds the {ItemName(p.HeldItem)}, so it's left alone. Take that away to have it evolve too.");
        ChooseBoxes();
        var made = Enumerable.Range(0, Forms).Where(f => IsFinished(f) || party.Any(p => MayUse(p) && AlcremieForms.Of(p) == f)).Count();
        var (have, need) = (CountMilcery(party), Forms - made);
        _log($"{have} {kind} recognized. {made} of {Forms} Alcremie forms are finished already, so {need} are needed.");
        if (have < need)
            throw new EggStopException($"There are {have} {kind} in your boxes, and {need} are needed. Nothing was changed. " +
                                       (Making.Milcery == MilceryChoice.Any ? "" : "To use both plain and shiny ones, set Milcery to Any in Bot settings. ") +
                                       "To make fewer forms, lower How Many Forms.");
        if (party.Count == 6 && !party.Any(p => IsMilcery(p) || MayUse(p) && AlcremieForms.Of(p) >= 0))
            throw new EggStopException("Your party is full, so no Milcery can join it to evolve. Put at least one Pokémon in your boxes, then press Start.");
        if (party.Any(p => p.Species == (ushort)Species.Milcery && !IsMilcery(p) && AlcremieForms.IsSweet(p.HeldItem)))
            throw new EggStopException("A Milcery in your party that shouldn't evolve holds a sweet, so it would evolve too. Take the sweet away or put it in a box, then press Start.");
        if (Making.Sweets == SweetSource.From_the_Bag && MissingSweets(party) is { } missing)
            throw new EggStopException($"Your Bag doesn't have enough sweets. Missing: {missing}. Nothing was changed. Get them, or set Sweets to In the game memory in Bot settings: then none are needed.");
        _log($"The forms go into boxes {_firstBox + 1} to {_firstBox + 3}, in the order of Serebii's list.");

        await SaveGame("before evolving", token).ConfigureAwait(false);
        var evolved = 0;
        try
        {
            while (true)
            {
                await StoreFinished(token).ConfigureAwait(false);
                if (Done() == Forms) break;
                if (NextForm() is not { } form) { await WaitForTime(token).ConfigureAwait(false); continue; }
                await EvolveInto(form, token).ConfigureAwait(false);
                evolved++;
            }
        }
        finally { if (_clockChanged) await _alc!.SetClock(DateTime.Now, CancellationToken.None).ConfigureAwait(false); }

        var left = CountMilcery(await _g.ReadParty(token).ConfigureAwait(false));
        return $"Finished: {(Forms == AlcremieForms.Count ? "all 63" : $"the first {Forms}")} Alcremie forms are in boxes {_firstBox + 1} to {_firstBox + 3}, in order ({evolved} evolved now)." +
               (left > 0 ? $" {left} {kind} left over." : "");
    }

    private bool _clockChanged;

    /// <summary>None of the missing forms can be made at this time of day. A little camera move now and then keeps the Switch awake.</summary>
    private async Task WaitForTime(CancellationToken token)
    {
        var creams = Enumerable.Range(0, Forms).Where(f => !IsFinished(f)).Select(f => AlcremieForms.Cream(f).When).Distinct();
        _log($"{Done()} of {Forms} forms are done. The next need another time of day ({string.Join(", ", creams)}), so the bot waits. It's {Now():h:mm tt}.");
        for (var i = 0; i < 30 && NextForm() == null; i++)
        {
            // not through SendAsync: this isn't a bot that presses and gets nowhere
            _bot.Connection.Use(s => { s.Send("setStick RIGHT 6000 0"); Thread.Sleep(60); s.Send("setStick RIGHT 0 0"); return true; });
            await EggInput.Wait(120_000, token).ConfigureAwait(false);
        }
    }

    // ---------------------------------------------------------------- the Bag
    private const int SweetTab = 4, BagTabs = 9;
    /// <summary>The item the Bag's cursor is on, once known: the Bag remembers its place, also after it's closed.</summary>
    private int? _bagAt;

    private static string ItemName(int item) => GameInfo.GetStrings("en").itemlist[item];

    /// <summary>
    /// Gives a party Pokémon a sweet from the Bag, opened from the Pokémon's own menu. Where the Bag's cursor is can't be read, but what
    /// the Pokémon holds afterwards says so. An item's menu is Use / Give / Cancel, Give / Cancel or (TMs, key items) Use / Cancel. So
    /// while the pouch isn't known, only the second entry is ever picked: that gives or cancels, and never uses anything. In the pouch
    /// with the sweets everything can be held, so there the last but one is Give. A wrong item goes back into the Bag, and from then on
    /// every sweet is found by counting.
    /// </summary>
    private async Task GiveFromBag(ulong key, int item, CancellationToken token)
    {
        _log($"Getting the {ItemName(item)} from your Bag.");
        int? turn = _bagAt != null ? 0 : null;       // from the pouch the Bag is on to the one with the sweets, once known
        for (var tries = 0; tries < 12; tries++)
        {
            var before = await _g.ReadParty(token).ConfigureAwait(false);
            var slot = before.FindIndex(p => Key(p) == key);
            if (slot < 0) throw new EggStopException("The Milcery isn't in your party any more. Check on the Switch, then press Start: it goes on from here.");
            var had = before[slot].HeldItem;
            var sweets = _alc!.ReadBag()[SweetTab];
            var want = sweets.FindIndex(x => x.Item == item);
            if (want < 0) throw new EggStopException($"There's no {ItemName(item)} left in your Bag. Get more, or set Sweets to In the game memory in Bot settings, then press Start: it goes on from here.");

            // to the party: straight there when the X menu's cursor is known to be on Pokémon, else by way of the boxes, which can be checked
            if (_menuSure)
            {
                await ToOverworld(token).ConfigureAwait(false);
                await _in.Press(X, _t.OpenMenu, token).ConfigureAwait(false);
                await _in.Press(A, _t.ToPokemon, token).ConfigureAwait(false);
            }
            else
            {
                await OpenBoxes(token).ConfigureAwait(false);
                await _in.Press(B, _t.ToBoxes, token).ConfigureAwait(false);
            }
            await _in.Press(DDOWN, _t.Scroll, token, slot).ConfigureAwait(false);

            async Task HeldItem()
            {
                await _in.Press(A, 800, token).ConfigureAwait(false);
                await _in.Press(DUP, _t.Scroll, token, 2).ConfigureAwait(false);     // from the end: Back, Held item
                await _in.Press(A, 900, token).ConfigureAwait(false);
            }
            async Task<List<PKM>> Until(bool nothing) => (await PartyUntil(p => Held(p) == 0 == nothing, token).ConfigureAwait(false)).Party;
            int Held(List<PKM> p) => p.FirstOrDefault(x => Key(x) == key)?.HeldItem ?? had;

            var after = before;
            if (had != 0)
            {
                await HeldItem().ConfigureAwait(false);
                await _in.Press(DDOWN, _t.Scroll, token).ConfigureAwait(false);      // Open your Bag, Put it back to your Bag
                await _in.Press(A, 1500, token).ConfigureAwait(false);
                await _in.Press(A, 900, token).ConfigureAwait(false);                // "You received...": in memory only once that's closed
                after = await Until(nothing: true).ConfigureAwait(false);
                if (Held(after) == 0) sweets = _alc.ReadBag()[SweetTab];
                want = sweets.FindIndex(x => x.Item == item);
            }
            if (Held(after) == 0)
            {
                await HeldItem().ConfigureAwait(false);
                await _in.Press(A, 2400, token).ConfigureAwait(false);               // Open your Bag
                // the pouches one after another: with the second entry nothing can be used
                for (var i = 0; turn == null && i < 3 * BagTabs && Held(after) == 0; i++)
                {
                    if (i > 0) await _in.Press(i % BagTabs == 0 ? DDOWN : DRIGHT, 450, token).ConfigureAwait(false);
                    await _in.Press(A, 900, token).ConfigureAwait(false);
                    await _in.Press(DDOWN, _t.Scroll, token).ConfigureAwait(false);
                    await _in.Press(A, 1100, token).ConfigureAwait(false);
                    await _in.Press(A, 900, token).ConfigureAwait(false);            // "...is now holding": in memory only once that's closed
                    after = await _g.ReadParty(token).ConfigureAwait(false);
                    if (Held(after) != 0) break;
                    await _in.Press(DUP, _t.Scroll, token).ConfigureAwait(false);    // no message, so that opened the menu again: Cancel
                    await _in.Press(A, 800, token).ConfigureAwait(false);
                }
                if (turn is { } tabs)
                {
                    await _in.Press(tabs > 0 ? DRIGHT : DLEFT, 450, token, Math.Abs(tabs)).ConfigureAwait(false);
                    if (_bagAt is { } on && sweets.FindIndex(x => x.Item == on) is >= 0 and var at)
                    {
                        var (n, down) = (sweets.Count, want - at);
                        if (Math.Abs(down) > n / 2) down -= Math.Sign(down) * n;     // the list goes round
                        await _in.Press(down > 0 ? DDOWN : DUP, 160, token, Math.Abs(down)).ConfigureAwait(false);
                        await EggInput.Wait(300, token).ConfigureAwait(false);
                    }
                    await _in.Press(A, 900, token).ConfigureAwait(false);
                    await _in.Press(DUP, _t.Scroll, token, 2).ConfigureAwait(false); // from the end: Cancel, Give to a Pokémon
                    await _in.Press(A, 1100, token).ConfigureAwait(false);
                    await _in.Press(A, 900, token).ConfigureAwait(false);
                    after = await Until(nothing: false).ConfigureAwait(false);
                }
            }
            await ToOverworld(token).ConfigureAwait(false);

            if (after.FirstOrDefault(p => before.Any(b => Key(b) == Key(p) && Key(p) != key && b.HeldItem != p.HeldItem)) is { } other)
                throw new EggStopException($"What your {Name(other)} holds was changed by mistake (it was {Holds(before.First(b => Key(b) == Key(other)))}, now {Holds(other)}). Change it back, then press Start: it goes on from here.");
            var held = Held(after);
            if (held == item) { _bagAt = item; return; }
            if (held == 0 || held == had) { (_bagAt, _menuSure, turn) = (null, false, null); continue; }     // the menus weren't where they were thought to be
            _log($"The Bag's cursor was on the {ItemName(held)}. It goes back into the Bag, then the sweet is given.");
            var tab = Array.FindIndex(_alc.ReadBag(), p => p.Any(x => x.Item == held));
            _bagAt = tab == SweetTab ? held : null;
            // only pouches left of the sweets have items with all three entries, so this never goes by way of the TMs or key items
            turn = tab is >= 0 and <= SweetTab ? SweetTab - tab : null;
        }
        throw new EggStopException($"The {ItemName(item)} couldn't be given to the Milcery from your Bag, and the Milcery may hold something else now. Take that away, then press Start: it goes on from here. " +
                                   "Or set Sweets to In the game memory in Bot settings.");
    }

    private static string Holds(PKM pk) => pk.HeldItem == 0 ? "nothing" : ItemName(pk.HeldItem);

    /// <summary>The sweets that are missing in the Bag for the forms still to be made, or null.</summary>
    private string? MissingSweets(IEnumerable<PKM> party)
    {
        var bag = _alc!.ReadBag()[SweetTab];
        var held = party.Concat(Boxed().Select(b => b.Pk)).Where(IsMilcery).GroupBy(p => p.HeldItem).ToDictionary(g => g.Key, g => g.Count());
        var missing = Enumerable.Range(0, Forms).Where(f => !IsFinished(f) && !party.Any(p => MayUse(p) && AlcremieForms.Of(p) == f)).GroupBy(AlcremieForms.Item)
            .Select(g => (g.Key, N: g.Count() - held.GetValueOrDefault(g.Key) - bag.Where(x => x.Item == g.Key).Sum(x => x.Count))).Where(x => x.N > 0).ToList();
        return missing.Count == 0 ? null : string.Join(", ", missing.Select(x => $"{x.N} {ItemName(x.Key)}"));
    }

    /// <summary>Makes one form from the next Milcery and puts it at its place.</summary>
    private async Task EvolveInto(int form, CancellationToken token)
    {
        var (toBox, toSlot) = Place(form);
        var item = AlcremieForms.Item(form);
        var party = await _g.ReadParty(token).ConfigureAwait(false);
        // Milcery in the party: one with the right sweet is next (left there by a stop). From the Bag, any other will do as well, but
        // one with another sweet would evolve too, so those go back into a box
        var fromBag = Making.Sweets == SweetSource.From_the_Bag;
        ulong? next = party.Count > 1 ? party.Where(IsMilcery).OrderByDescending(p => p.HeldItem == item).ThenByDescending(p => p.IsShiny).Where(p => fromBag || p.HeldItem == item).Select(p => (ulong?)Key(p)).FirstOrDefault() : null;
        for (var i = 0; (i = party.FindIndex(p => IsMilcery(p) && Key(p) != next && (p.HeldItem != 0 || party.Count == 6 && next == null))) >= 0;)
        {
            var free = Enumerable.Range(0, LastUnlocked() + 1).SelectMany(b => Enumerable.Range(0, PerBox).Select(s => (Box: b, Slot: s))).Where(x => _boxes[x.Box][x.Slot] == null).Select(x => ((int, int)?)x).LastOrDefault()
                ?? throw new EggStopException("There's no room in your boxes. Free a slot, then press Start: it goes on from here.");
            await PutAt(party[i], free, token).ConfigureAwait(false);
            party = await _g.ReadParty(token).ConfigureAwait(false);
        }
        if (next == null)
        {
            // one that holds the right sweet already, then the one that's in the way, then shinies, then those without a sweet, the nearest first
            var from = Boxed().Where(b => IsMilcery(b.Pk)).OrderByDescending(b => b.Pk.HeldItem == item).ThenByDescending(b => (b.Box, b.Slot) == (toBox, toSlot))
                .ThenByDescending(b => b.Pk.IsShiny).ThenBy(b => b.Pk.HeldItem != 0).ThenBy(b => Math.Abs(b.Box - toBox)).ThenBy(b => b.Slot).FirstOrDefault();
            if (from.Pk == null) throw new EggStopException("There's no Milcery left to evolve. Press Start to see how many are needed.");
            if (from.Pk.HeldItem != item && !fromBag)
            {
                await _alc!.GiveInBox(from.Box, from.Slot, from.Pk, item, token).ConfigureAwait(false);
                _boxes[from.Box] = await _g.ReadBox(from.Box, token).ConfigureAwait(false);
                if (_boxes[from.Box][from.Slot] is not { } now || Key(now) != Key(from.Pk) || now.HeldItem != item)
                    throw new EggStopException($"The {AlcremieForms.Sweets[form % AlcremieForms.Sweets.Length]} couldn't be given to the Milcery in box {from.Box + 1}, slot {from.Slot + 1}. Nothing has evolved.");
            }
            var key = Key(from.Pk);
            next = key;
            _wanted = p => Key(p) == key;
            await OpenBoxes(token).ConfigureAwait(false);
            await Take(token).ConfigureAwait(false);
            await CloseBoxes(token).ConfigureAwait(false);
            await ReadBoxes(token).ConfigureAwait(false);
            party = await _g.ReadParty(token).ConfigureAwait(false);
        }
        if (fromBag && party.Any(p => Key(p) == next && p.HeldItem != item))
        {
            await GiveFromBag(next.Value, item, token).ConfigureAwait(false);
            party = await _g.ReadParty(token).ConfigureAwait(false);
        }
        var one = party.FirstOrDefault(p => Key(p) == next) ?? throw new EggStopException("The Milcery didn't come into your party. Check on the Switch what's in the way, then press Start: it goes on from here.");
        if (one.HeldItem != item || party.Count(p => p.Species == (ushort)Species.Milcery && AlcremieForms.IsSweet(p.HeldItem)) != 1)
            throw new EggStopException("The Milcery in your party doesn't hold the right sweet, so nothing was evolved. Put it in a box, then press Start: it goes on from here.");

        if (!await Spin(form, Key(one), token).ConfigureAwait(false)) return;
        await StoreFinished(token).ConfigureAwait(false);
        if (!IsFinished(form)) throw new EggStopException($"The {AlcremieForms.Name(form)} Alcremie isn't at its place in box {toBox + 1}. Look for it on the Switch before you go on.");
        _log($"Form {form + 1} of {AlcremieForms.Count} done: {AlcremieForms.Name(form)}, box {toBox + 1}, slot {toSlot + 1}.");
        await SaveGame("so nothing is lost", token).ConfigureAwait(false);
    }

    private Task<bool> ChangeClock(AlcremieCream cream, CancellationToken token)
    {
        _clockChanged = true;
        return _alc!.SetClock(DateTime.Today.AddHours(cream.Hour).AddMinutes(cream.Minute), token);
    }

    /// <summary>False when its time of day went by meanwhile.</summary>
    private async Task<bool> Spin(int form, ulong key, CancellationToken token)
    {
        var cream = AlcremieForms.Cream(form);
        for (var tries = 0; tries < 3; tries++)
        {
            await ToOverworld(token).ConfigureAwait(false);
            if (Making.TimeOfDay == TimeChange.Wait_for_real_time) { if (!cream.IsTime(Now())) return false; }
            else if (!await ChangeClock(cream, token).ConfigureAwait(false))
                throw new EggStopException("The Switch's clock couldn't be changed, and the time of day decides the cream. Turn on Synchronize Clock via Internet in the Switch's " +
                                           "System Settings > System > Date and Time, then press Start: it goes on from here. Or set Time Of Day to Wait for real time in Bot settings.");
            await EggInput.Wait(2500, token).ConfigureAwait(false);
            _log($"Next is form {form + 1} of {AlcremieForms.Count}: {AlcremieForms.Name(form)}. Spinning {(cream.Clockwise ? "clockwise" : "counterclockwise")} for {cream.SpinMs / 1000.0:0.#} seconds ({cream.When}).");
            await _in.Spin(cream.Clockwise, cream.SpinMs, token).ConfigureAwait(false);
            if (await Evolved(key, token).ConfigureAwait(false) is not { } pk) { _log("Nothing evolved. Spinning again."); continue; }
            var got = AlcremieForms.Of(pk);
            if (got == form) return true;
            throw new EggStopException($"The Milcery became {(got < 0 ? "an unknown form" : AlcremieForms.Name(got))} instead of {AlcremieForms.Name(form)}. The game was saved before this one, so close it without " +
                                       "saving to get the Milcery back. Check that your PC and Switch are in the same time zone, then press Start.");
        }
        throw new EggStopException("The Milcery doesn't evolve when the character spins. Stand outside with some room around you and check that nothing is open on the screen, then press Start: it goes on from here.");
    }

    /// <summary>
    /// Waits for the evolution to begin and end. B would stop it, so only A is pressed, and only while the game isn't in the
    /// overworld. Returns the Pokémon once it's an Alcremie, or null when nothing happened.
    /// </summary>
    private async Task<PKM?> Evolved(ulong key, CancellationToken token)
    {
        var began = false;
        for (var i = 0; i < 24 && !began; i++)
        {
            await EggInput.Wait(400, token).ConfigureAwait(false);
            began = !await _g.InOverworld(token).ConfigureAwait(false);
        }
        for (int i = 0, free = 0; began && i < 90 && free < 4; i++)
        {
            var field = await _g.InOverworld(token).ConfigureAwait(false);
            free = field ? free + 1 : 0;
            // A also goes through "Alcremie learned Decorate", with a full move set too: it takes the first move's place
            if (field) await EggInput.Wait(700, token).ConfigureAwait(false);
            else await _in.Press(A, 1200, token).ConfigureAwait(false);
        }
        var pk = (await _g.ReadParty(token).ConfigureAwait(false)).FirstOrDefault(p => Key(p) == key);
        if (pk == null) throw new EggStopException("The Milcery isn't in your party any more. Look for it on the Switch before you save or close the game.");
        return pk.Species == (ushort)Species.Alcremie ? pk : null;
    }

    /// <summary>Puts every Alcremie of the collection that's in the party at its place.</summary>
    private async Task StoreFinished(CancellationToken token)
    {
        while ((await _g.ReadParty(token).ConfigureAwait(false)).FirstOrDefault(p => MayUse(p) && AlcremieForms.Of(p) >= 0 && !IsFinished(AlcremieForms.Of(p))) is { } pk)
        {
            var place = Place(AlcremieForms.Of(pk));
            // a Milcery of the collection there just changes places with it
            if (_boxes[place.Box][place.Slot] is { } there && !IsMilcery(there))
                throw new EggStopException($"The place of {AlcremieForms.Name(AlcremieForms.Of(pk))} in box {place.Box + 1}, slot {place.Slot + 1} is taken by {Name(there)}. Move that one, then press Start: it goes on from here.");
            await PutAt(pk, place, token).ConfigureAwait(false);
        }
    }

    /// <summary>From the party to a certain box slot, checked.</summary>
    private async Task PutAt(PKM pk, (int Box, int Slot) to, CancellationToken token)
    {
        await OpenBoxes(token).ConfigureAwait(false);
        for (var failed = 0; ; )
        {
            var party = await _g.ReadParty(token).ConfigureAwait(false);
            await GoToBox(to.Box, token).ConfigureAwait(false);
            await Carry((true, party.FindIndex(p => Key(p) == Key(pk))), (false, to.Slot), token).ConfigureAwait(false);
            var (gone, _) = await PartyUntil(p => p.All(x => Key(x) != Key(pk)), token).ConfigureAwait(false);
            if (gone)
            {
                await ReadBoxes(token).ConfigureAwait(false);
                if (_boxes[to.Box][to.Slot] is { } now && Key(now) == Key(pk)) break;
                throw new EggStopException($"The {Name(pk)} didn't land in box {to.Box + 1}, slot {to.Slot + 1}. Look for it on the Switch before you save or close the game.");
            }
            if (++failed > Retries) throw new EggStopException($"The {Name(pk)} couldn't be put in a box. It's still in your party. Check on the Switch what's in the way, then press Start: it goes on from here.");
            await Reopen($"The {Name(pk)} didn't move.", token).ConfigureAwait(false);
        }
        await CloseBoxes(token).ConfigureAwait(false);
        await ReadBoxes(token).ConfigureAwait(false);
    }
}

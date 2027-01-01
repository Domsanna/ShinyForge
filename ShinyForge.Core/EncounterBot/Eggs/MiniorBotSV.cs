using System.ComponentModel;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.Extract;

namespace ShinyForge.EncounterBot;

/// <summary>The Shiny Minior bot's choices.</summary>
public sealed class MiniorSettings
{
    private const string Collecting = nameof(Collecting);
    public override string ToString() => "Shiny Minior settings";

    [Category(Collecting), Description("Get a shiny of every core colour. The bot looks in your boxes and party which of the seven you have, hunts the missing colours your parents can give, and then says which Minior to put in your party next. An egg only gets the colour of its own parent, so have a Ditto and one Minior in your party, or a Ditto and up to five Minior with different cores. How Many Shinies isn't used then.")]
    public bool EveryColour { get; set; }

    [Category(Collecting), Description("For Every Colour: tick the shiny colours you keep somewhere else, such as in Pokémon HOME, so they aren't hunted again. The ones in your boxes and party are found without this.")]
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public MiniorColours ShinyElsewhere { get; set; } = new();

    [Category(Collecting), Description("Stop after this many shiny Minior eggs. They have the core colour of the Minior in your party, so put in one with the colour you want.")]
    public int HowManyShinies { get; set; } = 1;

    [Category(Collecting), Description("How long to wait for new eggs after the basket was emptied, in seconds. 1 is meant for the instant egg mod. Raise it if the basket is often still empty.")]
    public int WaitForEggs { get; set; } = 1;
}

/// <summary>One tick per core colour, in the order of the game's forms.</summary>
public sealed class MiniorColours
{
    public override string ToString() => "Shiny colours kept elsewhere";
    public bool Red { get; set; }
    public bool Orange { get; set; }
    public bool Yellow { get; set; }
    public bool Green { get; set; }
    public bool Blue { get; set; }
    public bool Indigo { get; set; }
    public bool Violet { get; set; }
    internal bool Has(int colour) => new[] { Red, Orange, Yellow, Green, Blue, Indigo, Violet }[colour];
}

/// <summary>
/// The picnic egg bot, until an egg is a shiny Minior. In the wild a shiny Minior can't be told from the others while its shell is
/// on; in an egg the game has the core (forms 7-13) and the PID in memory at once.
/// </summary>
public sealed class MiniorBotSV : PicnicEggBotSV
{
    private const ushort Minior = (ushort)Species.Minior, Ditto = (ushort)Species.Ditto, ShinyCharm = 632;
    private const uint PartyBlock = 0x3AA1A9AD, ItemBlock = 0x21C9BD44;
    /// <summary>So many eggs without a Minior among them: the parents are wrong.</summary>
    private const int WrongAfter = 10;

    /// <summary>So many Minior eggs show every colour the parents give (five parents: 1 in 1,500 that one is still missing).</summary>
    private const int ColoursKnownAfter = 40;
    private const int ColourCount = 7;
    /// <summary>A party of six with a Ditto in it.</summary>
    private const int MaxParents = 5;

    private int _minior, _others;
    private List<PKM> _party = new();
    /// <summary>The colours of the eggs so far, and of the parents as of the last save (null = not known).</summary>
    private readonly HashSet<int> _eggColours = new();
    private HashSet<int>? _parentColours;
    /// <summary>Times the game rolls for a shiny per egg; 0 = the parents couldn't be read.</summary>
    private int _rolls;

    public MiniorBotSV(PokeBotState cfg, PokeBotHubConfig config) : base(cfg, config) { }

    private int Goal => Math.Max(1, _c.SV_Minior.HowManyShinies);
    private int Shinies => Mine().Count(IsShinyMinior);
    private static bool IsShinyMinior(PKM p) => p.Species == Minior && p.IsShiny;

    protected override string RunName => "-minior";
    protected override int MaxEggs => 0;
    protected override int WaitForEggs => _c.SV_Minior.WaitForEggs;
    protected override bool FoundAll => Every ? RoundDone : Shinies >= Goal;

    // ---------------------------------------------------------------- every colour
    private bool Every => _c.SV_Minior.EveryColour;
    private static int Colour(PKM p) => p.Form % ColourCount;       // 0-6 with the shell on, 7-13 the core
    private static string Name(int colour) => Core(new PK9 { Species = Minior, Form = (byte)colour });
    private static string Names(IEnumerable<int> colours) => string.Join(", ", colours.Select(Name));

    /// <summary>The colours without a shiny in the boxes, in the party or ticked as kept elsewhere.</summary>
    private List<int> Missing()
    {
        var have = InBoxes().Select(x => x.Pk).Concat(_party).Where(IsShinyMinior).Select(Colour).ToHashSet();
        return Enumerable.Range(0, ColourCount).Where(c => !have.Contains(c) && !_c.SV_Minior.ShinyElsewhere.Has(c)).ToList();
    }

    /// <summary>
    /// These parents have nothing more to give: each of their colours has its shiny. The eggs decide which colours those are; the party
    /// is as old as the last save, so it only counts until enough eggs came in.
    /// </summary>
    private bool RoundDone
    {
        get
        {
            var missing = Missing();
            if (missing.Count == 0) return true;
            if (_minior == 0 || _parentColours == null && _minior < ColoursKnownAfter) return false;
            var gives = _minior < ColoursKnownAfter ? _eggColours.Union(_parentColours!) : _eggColours;
            return !gives.Intersect(missing).Any();
        }
    }

    /// <summary>What to put in the party for the colours that are left, with the place of a Minior the user has.</summary>
    private string Next(List<int> missing)
    {
        var parents = InBoxes().Where(x => x.Pk.Species == Minior && !x.Pk.IsEgg).ToList();
        var mine = missing.Select(c => (Colour: c, At: parents.FirstOrDefault(x => Colour(x.Pk) == c))).Where(x => x.At.Pk != null).Take(MaxParents).ToList();
        if (mine.Count > 0)
        {
            string Place(int i) => $"box {mine[i].At.Box + 1}, slot {mine[i].At.Slot + 1}";
            var more = string.Join(", ", Enumerable.Range(1, mine.Count - 1).Select(i => $"{Name(mine[i].Colour)} ({Place(i)})"));
            return $"Next, put your {Name(mine[0].Colour)} Minior from {Place(0)} in your party in place of what's there now, next to the Ditto. Then save, start a picnic and press Start." +
                   (more.Length > 0 ? $" You can put these in with it to hunt several colours at once: {more}." : "");
        }
        var which = missing.Count == 1 ? $"a {Name(missing[0])} Minior" : "a Minior with one of those cores (or several, up to five)";
        return $"Next, put {which} in your party in place of what's there now, next to the Ditto. Then save, start a picnic and press Start. There's none in your boxes: catch one in the Terarium, or bring one from Pokémon HOME.";
    }

    /// <summary>The hunt counts Minior eggs.</summary>
    public override bool CountsItself => true;

    /// <summary>1 roll, 2 more with the Shiny Charm, 5 more when the parents come from games in different languages.</summary>
    public static int Rolls(bool charm, bool masuda) => 1 + (charm ? 2 : 0) + (masuda ? 5 : 0);
    public static double Chance(int rolls, int eggs) => 1 - Math.Pow(1 - 1 / 4096.0, (double)rolls * eggs);

    public static string Core(PKM p)
    {
        var s = GameInfo.GetStrings("en");
        var names = FormConverter.GetFormList(Minior, s.types, s.forms, GameInfo.GenderSymbolASCII, EntityContext.Gen9);
        var core = p.Form % 7 + 7;      // 0-6 are the same colours with the shell on
        return core < names.Length ? names[core].Replace("C-", "") : "unknown";
    }

    protected override void BeforeCollecting()
    {
        try { CheckParents(); }
        catch (IOException e)
        {
            AppPaths.Log("Shiny Minior: the party or the Bag couldn't be read: " + e.Message);
            Log("Couldn't read your party, so the odds aren't known. The eggs themselves are checked all the same.");
        }
        if (!Every) return;
        Log("An egg always has the core colour of its own parent, never a random one. Have a Ditto and one Minior in your party for one colour at a time, or a Ditto and up to five Minior with different cores for several at once. Both work.");
        var missing = Missing();
        var have = Enumerable.Range(0, ColourCount).Except(missing).ToList();
        Log($"Every colour: you have {(have.Count == 0 ? "no shiny Minior yet" : $"{have.Count} of 7 shiny ({Names(have)})")}{(missing.Count > 0 ? $". Missing: {Names(missing)}." : ".")}");
        if (_parentColours is { Count: > 0 } p && missing.Count > 0 && !p.Overlaps(missing))
            Log($"When you last saved, the Minior in your party was {Names(p)}, and you have that one shiny. The first egg shows whether it still is.");
    }

    /// <summary>Names the parents and the odds, from the save data the game keeps in memory. Only says so when something's wrong: it's as old as the last save.</summary>
    private void CheckParents()
    {
        ulong at = 0;
        var party = Connection.Use(s => SwitchBoxes.FindParty(SwitchEncounters.ReadSvBlock(s, PartyBlock, ref at), 0x148, 0x158, b => new PK9(b)))
                    ?? throw new IOException("no party in the save data");
        _party = party;
        var minior = party.Where(p => p.Species == Minior && !p.IsEgg).ToList();
        var ditto = party.Where(p => p.Species == Ditto).ToList();
        if (minior.Count == 0 || ditto.Count == 0)
        {
            Log($"When you last saved, there was no {(minior.Count == 0 ? "Minior" : "Ditto")} in your party. If you put it in after that, all is well. If not, stop the bot and add it.");
            return;
        }
        _parentColours = minior.Select(Colour).ToHashSet();
        var colours = minior.Select(Core).Distinct().ToList();
        if (colours.Count > 1) Log(Every ? $"Your party has {colours.Count} core colours ({string.Join(", ", colours)}). The eggs come in all of them, mixed. That means fewer swaps, but more eggs than one Minior at a time, because some shinies will be a colour you have already."
            : $"Your party has Minior with different cores ({string.Join(", ", colours)}), so the eggs can be any of them. Leave one in for a certain colour.");
        if (party.Any(p => p.Species is not (Minior or Ditto) && !p.IsEgg && CanBreed(p)))
            Log("Other Pokémon in your party can have eggs with the Ditto too. Put them in a box, or part of the eggs won't be Minior.");
        // with several of either, any pair can have the egg: the odds are only better for sure when each pair speaks two languages
        var masuda = minior.All(m => ditto.All(d => d.Language != m.Language));
        ulong bag = 0;
        var charm = HasCharm(Connection.Use(s => SwitchEncounters.ReadSvBlock(s, ItemBlock, ref bag)));
        _rolls = Rolls(charm, masuda);
        Log($"Parents: Minior with a {string.Join(" / ", colours)} core and Ditto. {(masuda ? "They're from games in different languages (Masuda Method)" : "They're from games in the same language, so there's no Masuda Method")}, " +
            $"{(charm ? "and you have the Shiny Charm" : "and there's no Shiny Charm in your Bag")}: about 1 in {4096.0 / _rolls:0} eggs is shiny.");
        if (!masuda) Log($"A Ditto from a game in another language would make that about 1 in {4096.0 / Rolls(charm, true):0}.");
    }

    private static bool CanBreed(PKM p) => p.PersonalInfo is PersonalInfo9SV i && i.EggGroup1 != 15;      // 15 = no eggs

    /// <summary>The Bag is a list of 16-byte entries by item number: the pouch, then how many.</summary>
    internal static bool HasCharm(byte[] items) => items.Length >= (ShinyCharm + 1) * 16 && BitConverter.ToUInt32(items, ShinyCharm * 16 + 4) is > 0 and < 1000;

    protected override void NoteEgg(PKM egg, int box, int slot)
    {
        if (egg.Species != Minior)
        {
            base.NoteEgg(egg, box, slot);
            if (++_others >= WrongAfter && _minior == 0)
                throw new EggStopException($"The first {_others} eggs are {SpeciesName.GetSpeciesName(egg.Species, (int)LanguageID.English)} or others, and none is a Minior. " +
                    "Put a Minior and a Ditto in your party, and nothing else that can have eggs. Then start a new picnic and press Start.");
            return;
        }
        // the colours that were missing before this egg came
        var key = EggSession.Key(egg);
        var wanted = Every && egg.IsShiny && !InBoxes().Select(x => x.Pk).Concat(_party).Any(p => IsShinyMinior(p) && Colour(p) == Colour(egg) && EggSession.Key(p) != key)
                     && !_c.SV_Minior.ShinyElsewhere.Has(Colour(egg));
        if (++_minior == 1) Log($"The first Minior egg has a {Core(egg)} core.");
        _eggColours.Add(Colour(egg));
        OnCounted();
        if (!egg.IsShiny) return;
        SaveRun();      // so a dropped connection doesn't announce it twice
        if (Every)
        {
            var left = Missing();
            Log($"A SHINY Minior egg: {Core(egg)} core, in box {box + 1}, slot {slot + 1}. {(wanted ? $"That's {ColourCount - left.Count} of 7 colours" : "You have that colour already")}{(left.Count > 0 ? $"; missing: {Names(left)}." : "!")}");
            if (!wanted || !RoundDone) { OnKept(egg); return; }
            Announced = true;
            OnFound(egg, null);
            return;
        }
        var n = Shinies;
        Log($"A SHINY Minior egg: {Core(egg)} core, in box {box + 1}, slot {slot + 1}{(Goal > 1 ? $" ({n} of {Goal})" : "")}.");
        if (n > Goal) return;
        if (n < Goal) { OnKept(egg); return; }
        Announced = true;
        OnFound(egg, null);
    }

    protected override string Progress(int eggs) =>
        _rolls > 0 && Goal == 1 && !Every ? $" By now, {Chance(_rolls, Mine().Count(p => p.Species == Minior)) * 100:0} in 100 hunts have found one." : "";

    protected override (string, bool) Finish(int eggs)
    {
        var found = Mine().Count(IsShinyMinior);
        if (Every && FoundAll)
        {
            var missing = Missing();
            var save = found > 0 ? " The game is NOT saved yet: end the picnic and save it yourself, or the shiny is lost." : "";
            if (missing.Count == 0) return ($"Finished: you have a shiny Minior of every core colour.{save}", true);
            return ($"Finished with this party after {eggs} egg{(eggs == 1 ? "" : "s")}: {(found > 0 ? "" : "you have its colour shiny already. ")}{ColourCount - missing.Count} of 7 colours, missing: {Names(missing)}.{save} {Next(missing)}", true);
        }
        if (!Every && found >= Goal)
            return ($"Finished: {(found == 1 ? "a shiny Minior egg" : $"{found} shiny Minior eggs")} after {eggs} eggs. The game is NOT saved yet: end the picnic and save it yourself, then hatch the egg{(found == 1 ? "" : "s")}.", true);
        return ($"Every box is full: {eggs} eggs, {(found == 0 ? "and no shiny Minior yet" + (Every ? $", missing: {Names(Missing())}" : "") : Every ? $"{found} shiny Minior in this run, missing: {Names(Missing())}" : $"{found} of {Goal} shiny Minior so far")}. " +
                (found == 0 ? "If the game hasn't saved since you pressed Start, close it without saving and open it again: the eggs are gone and your boxes are as before. Otherwise release the eggs. "
                            : "Save the game to keep the shiny, and release the other eggs. ") +
                "Then start a picnic and press Start again.", false);
    }
}

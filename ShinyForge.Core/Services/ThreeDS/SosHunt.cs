using System.Text.Json;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.ThreeDS;

/// <summary>
/// What an SOS hunt looks for: a Pokémon (or any), shiny or not, its gender, IVs, nature and ability. A shiny that doesn't
/// match is treated like any other helper (knocked out) unless <see cref="StopAtAnyShiny"/> is on.
/// </summary>
public sealed class SosTarget
{
    /// <summary>0 = any Pokémon.</summary>
    public int Species { get; set; }
    public bool MustBeShiny { get; set; } = true;
    /// <summary>"any", "male" or "female".</summary>
    public string Gender { get; set; } = "any";
    /// <summary>The lowest IV wanted per stat: HP, Atk, Def, SpA, SpD, Spe (0 = any).</summary>
    public int[] MinIvs { get; set; } = new int[6];
    /// <summary>How many stats must be 31 (0 = no rule) - any stats, on top of <see cref="MinIvs"/>.</summary>
    public int PerfectIvs { get; set; }
    /// <summary>-1 = any nature.</summary>
    public int Nature { get; set; } = -1;
    public bool HiddenAbility { get; set; }
    /// <summary>Stop on every shiny, even one that isn't the target. Off by default: a shiny that doesn't match is knocked out.</summary>
    public bool StopAtAnyShiny { get; set; }

    public static readonly string[] StatNames = { "HP", "Atk", "Def", "SpA", "SpD", "Spe" };

    public static int[] Ivs(PKM pk) => new[] { pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE };

    /// <summary>Why the Pokémon isn't the target ("not shiny", "male, female wanted"...), or null when it is.</summary>
    public string? Mismatch(PKM pk)
    {
        if (Species > 0 && pk.Species != Species) return $"{SpeciesName.GetSpeciesName(pk.Species, 2)}, {SpeciesName.GetSpeciesName((ushort)Species, 2)} wanted";
        if (MustBeShiny && !pk.IsShiny) return "not shiny";
        if (Gender is "male" or "female")
        {
            var g = pk.Gender switch { 0 => "male", 1 => "female", _ => "genderless" };
            if (g != Gender) return $"{g}, {Gender} wanted";
        }
        var ivs = Ivs(pk);
        for (int i = 0; i < 6; i++)
            if (MinIvs.Length > i && ivs[i] < MinIvs[i]) return $"{StatNames[i]} IV {ivs[i]}, {MinIvs[i]}+ wanted";
        if (PerfectIvs > 0 && ivs.Count(v => v == 31) is var p && p < PerfectIvs) return $"{p} perfect IVs, {PerfectIvs} wanted";
        if (Nature >= 0 && pk.Nature != (Nature)Nature) return $"{(Nature)pk.Nature} nature, {(Nature)Nature} wanted";
        if (HiddenAbility && pk.AbilityNumber != 4) return "not its Hidden Ability";
        return null;
    }

    /// <summary>Stop the hunt for this Pokémon? With the reason (said in the log).</summary>
    public (bool Stop, string Why) Judge(PKM pk)
    {
        if (Mismatch(pk) is not { } why) return (true, "it's your target");
        if (pk.IsShiny && StopAtAnyShiny) return (true, $"it's shiny (\"Stop at any shiny\" is on - {why})");
        return (false, why);
    }

    /// <summary>"Shiny Rattata, female, 4+ perfect IVs" - for the window, the log and the overlay.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        var who = Species > 0 ? SpeciesName.GetSpeciesName((ushort)Species, 2) : "any Pokémon";
        parts.Add(MustBeShiny ? (Species > 0 ? "shiny " + who : "any shiny Pokémon") : who + " (shiny or not)");
        if (Gender is "male" or "female") parts.Add(Gender);
        var mins = Enumerable.Range(0, 6).Where(i => MinIvs.Length > i && MinIvs[i] > 0).Select(i => $"{StatNames[i]} {MinIvs[i]}+").ToList();
        if (mins.Count > 0) parts.Add("IVs " + string.Join(" ", mins));
        if (PerfectIvs > 0) parts.Add($"{PerfectIvs}+ perfect IVs");
        if (Nature >= 0) parts.Add(((Nature)Nature).ToString());
        if (HiddenAbility) parts.Add("Hidden Ability");
        return string.Join(", ", parts);
    }
}

/// <summary>One Pokémon of the party as the user entered it: species and its moves in the game's order.</summary>
public sealed class SosPartyMember
{
    public int Species { get; set; }
    public int[] Moves { get; set; } = new int[4];
    /// <summary>0 = not known (typed in without one).</summary>
    public int Ability { get; set; }
}

/// <summary>Everything the SOS hunt window keeps per game (sos_hunts.json in the data folder).</summary>
public sealed class SosHuntSetup
{
    public SosTarget Target { get; set; } = new();
    /// <summary>Up to 6, in party order (slot 1 leads the battle).</summary>
    public List<SosPartyMember> Party { get; set; } = new();
    /// <summary>The party slot (0-5) of the Pokémon with False Swipe; -1 = the first that knows it.</summary>
    public int SwiperSlot { get; set; } = -1;
    /// <summary>The swiper's knock-out move (0-3); -1 = its first move that isn't False Swipe.</summary>
    public int KoMove { get; set; } = -1;
    public bool DoSetup { get; set; } = true;
    /// <summary>The party slot that knocks out helpers once the caller is at 1 HP (-1 = the False Swipe Pokémon itself).</summary>
    public int KnockerSlot { get; set; } = -1;
    /// <summary>That Pokémon's knock-out moves (0-3) in use order (null = every safe move it has).</summary>
    public int[]? KnockerKoMoves { get; set; }
    public bool UseOrb { get; set; } = true;
    public bool RestorePp { get; set; } = true;
    public bool RestoreHp { get; set; } = true;
    public int MaxChain { get; set; } = int.MaxValue;
    /// <summary>Warn (and send a phone alert) when this few of an item the hunt uses are left.</summary>
    public int LowItems { get; set; } = 5;
    /// <summary>1 = saved since the planner came (Auto choices); older setups go to Auto once.</summary>
    public int PlanVersion { get; set; }

    public static string FilePath => Path.Combine(AppPaths.DataDir, "sos_hunts.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static SosHuntSetup Load(string gameId)
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Dictionary<string, SosHuntSetup>>(File.ReadAllText(FilePath)) is { } all
                && all.TryGetValue(gameId, out var s))
            {
                if (s.Target.MinIvs.Length != 6) s.Target.MinIvs = s.Target.MinIvs.Concat(new int[6]).Take(6).ToArray();
                foreach (var m in s.Party) if (m.Moves.Length != 4) m.Moves = m.Moves.Concat(new int[4]).Take(4).ToArray();
                if (s.PlanVersion < 1) { s.SwiperSlot = -1; s.KoMove = -1; s.ImprisonSlot = -1; s.PlanVersion = 1; }
                return s;
            }
        }
        catch (Exception e) { AppPaths.Log("SOS hunts: " + e.Message); }
        return new SosHuntSetup();
    }

    public void Save(string gameId)
    {
        try
        {
            Dictionary<string, SosHuntSetup> all = new();
            if (File.Exists(FilePath)) all = JsonSerializer.Deserialize<Dictionary<string, SosHuntSetup>>(File.ReadAllText(FilePath)) ?? new();
            all[gameId] = this;
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(all, Json));
        }
        catch (Exception e) { AppPaths.Log("SOS hunts (save): " + e.Message); }
    }

    /// <summary>The party slot that does the False Swiping (the chosen one, else the first entered with False Swipe), or -1.</summary>
    public int Swiper()
    {
        if (SwiperSlot >= 0 && SwiperSlot < Party.Count && Party[SwiperSlot].Moves.Contains(SosChain7.FalseSwipe)) return SwiperSlot;
        return Party.FindIndex(m => m.Species > 0 && m.Moves.Contains(SosChain7.FalseSwipe));
    }

    /// <summary>The swiper's knock-out move (0-3), or -1.</summary>
    public int KnockOutMove()
    {
        var s = Swiper();
        if (s < 0) return -1;
        var moves = Party[s].Moves;
        if (KoMove is >= 0 and < 4 && moves[KoMove] != 0 && moves[KoMove] != SosChain7.FalseSwipe) return KoMove;
        return Array.FindIndex(moves, m => m != 0 && m != SosChain7.FalseSwipe);
    }

    /// <summary>Use Imprison when a Pokémon in the party knows it (after False Swipe brings the caller to 1 HP).</summary>
    public bool UseImprison { get; set; } = true;
    /// <summary>The party slot (0-5) of the Pokémon with Imprison; -1 = the first that knows it.</summary>
    public int ImprisonSlot { get; set; } = -1;
    /// <summary>The Imprison Pokémon's moves (0-3) that knock out helpers, used in this order; null = every move that is safe.</summary>
    public int[]? ImprisonKoMoves { get; set; }

    /// <summary>The party slot of the Imprison Pokémon (the chosen one, else the swiper if it knows Imprison, else the first
    /// entered with it), or -1 (none, or Imprison turned off).</summary>
    public int Imprisoner()
    {
        if (!UseImprison) return -1;
        bool Knows(int s) => s >= 0 && s < Party.Count && Party[s].Species > 0 && Party[s].Moves.Contains(SosMoves.Imprison);
        if (Knows(ImprisonSlot)) return ImprisonSlot;
        if (Knows(Swiper())) return Swiper();
        return Party.FindIndex(m => m.Species > 0 && m.Moves.Contains(SosMoves.Imprison));
    }

    /// <summary>The Imprison Pokémon's knock-out moves (0-3) in the order they're used.</summary>
    public int[] ImprisonerKoMoves()
    {
        var s = Imprisoner();
        return s < 0 ? Array.Empty<int>() : SosMoves.KnockOutChoices(Party[s].Moves, ImprisonKoMoves);
    }
}

/// <summary>Moves the SOS bot treats specially: Imprison, and moves that must never knock out a helper (they faint your
/// Pokémon, or hit both wild Pokémon - the caller at 1 HP would faint and the chain would end).</summary>
public static class SosMoves
{
    public const int Imprison = 286;
    private static readonly string[] SelfFaintNames = { "Self-Destruct", "Explosion", "Memento", "Healing Wish", "Lunar Dance", "Final Gambit", "Mind Blown" };
    private static readonly string[] BothFoesNames =
    {
        "Surf", "Earthquake", "Discharge", "Lava Plume", "Bulldoze", "Magnitude", "Rock Slide", "Heat Wave", "Blizzard", "Hyper Voice",
        "Muddy Water", "Dazzling Gleam", "Icy Wind", "Snarl", "Electroweb", "Struggle Bug", "Razor Leaf", "Eruption", "Water Spout",
        "Sludge Wave", "Boomburst", "Petal Blizzard", "Origin Pulse", "Precipice Blades", "Glaciate", "Swift", "Air Cutter", "Twister",
        "Powder Snow", "Acid", "Bubble", "Parabolic Charge", "Diamond Storm", "Land's Wrath", "Thousand Arrows", "Thousand Waves",
        "Incinerate", "Clanging Scales", "Core Enforcer", "Brutal Swing", "Sparkling Aria", "Searing Shot", "Synchronoise",
        // a random foe each turn - it can pick the caller
        "Outrage", "Thrash", "Petal Dance", "Uproar",
    };
    // a wild caller using one of these ends the battle (it faints, or it sends your Pokémon or itself away)
    private static readonly string[] EndsBattleNames = { "Self-Destruct", "Explosion", "Memento", "Healing Wish", "Lunar Dance", "Final Gambit", "Mind Blown", "Teleport", "Roar", "Whirlwind" };
    private static HashSet<int>? _selfFaint, _bothFoes, _endsBattle;

    private static string Letters(string s) => new(s.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

    internal static HashSet<int> Ids(string[] names)
    {
        var want = names.Select(Letters).ToHashSet();
        var all = GameInfo.GetStrings("en").Move;
        return Enumerable.Range(0, all.Count).Where(i => want.Contains(Letters(all[i]))).ToHashSet();
    }

    public static bool FaintsUser(int move) => (_selfFaint ??= Ids(SelfFaintNames)).Contains(move);
    public static bool HitsBothFoes(int move) => (_bothFoes ??= Ids(BothFoesNames)).Contains(move);
    /// <summary>Can a wild Pokémon end the battle (and the chain) with this move?</summary>
    public static bool EndsBattle(int move) => (_endsBattle ??= Ids(EndsBattleNames)).Contains(move);

    /// <summary>Why a move must not knock out helpers, or null when it's fine to use.</summary>
    public static string? Danger(int move) =>
        FaintsUser(move) ? "makes your Pokémon faint" :
        HitsBothFoes(move) ? "can hit the caller too (it would faint at 1 HP and end the chain)" : null;

    /// <summary>Can this move be one of the Imprison Pokémon's knock-out moves? (not empty, not Imprison, not False Swipe -
    /// it never knocks out - and not a dangerous move.)</summary>
    public static bool CanKnockOut(int move) => move > 0 && move != Imprison && move != SosChain7.FalseSwipe && Danger(move) == null;

    /// <summary>The ability that takes the berry another Pokémon ate this turn: a helper with it still standing at the end of the turn
    /// the caller eats its Leppa Berry can take it, and Harvest has nothing to grow back. The caller then runs out of PP and uses Struggle
    /// (two real Ultra Moon chains of Meowth, at 273 and 134).</summary>
    public const int Pickup = 53;

    // moves that never miss under normal conditions (accuracy 100, or none), hit one Pokémon and work every turn. The special ones
    // first: the wild Pokémon's Growl and Leer-like moves mostly lower Attack
    private static readonly string[] SureSpecialNames =
    {
        "Moonblast", "Psychic", "Psyshock", "Extrasensory", "Thunderbolt", "Shock Wave", "Ice Beam", "Flamethrower", "Shadow Ball", "Energy Ball",
        "Giga Drain", "Magical Leaf", "Dark Pulse", "Flash Cannon", "Earth Power", "Bug Buzz", "Signal Beam", "Sludge Bomb", "Aura Sphere",
        "Scald", "Water Pulse", "Dragon Pulse", "Power Gem", "Tri Attack", "Draining Kiss", "Oblivion Wing", "Secret Sword", "Psystrike",
    };
    private static readonly string[] SurePhysicalNames =
    {
        "X-Scissor", "Leech Life", "Lunge", "Shadow Claw", "Night Slash", "Crunch", "Bite", "Knock Off", "Leaf Blade", "Seed Bomb", "Waterfall",
        "Liquidation", "Brick Break", "Close Combat", "Superpower", "Sacred Sword", "Poison Jab", "Psycho Cut", "Dragon Claw", "Drill Peck",
        "Aerial Ace", "Acrobatics", "Smart Strike", "Thunder Punch", "Fire Punch", "Ice Punch", "Slash", "Strength", "Body Slam", "Return",
        "Facade", "Extreme Speed", "Quick Attack", "Tackle", "Scratch",
    };
    private static HashSet<int>? _sureSpecial, _surePhysical;

    /// <summary>How sure this move is to knock a helper out in one turn: 2 = never misses and special, 1 = never misses, 0 = may miss.</summary>
    public static int Sureness(int move) => (_sureSpecial ??= Ids(SureSpecialNames)).Contains(move) ? 2 : (_surePhysical ??= Ids(SurePhysicalNames)).Contains(move) ? 1 : 0;

    /// <summary>Has a move of this type no effect on this Pokémon?</summary>
    public static bool NoEffect(int move, PKM foe)
    {
        int on = (MoveType)MoveInfo.GetType((ushort)move, EntityContext.Gen7) switch
        {
            MoveType.Normal or MoveType.Fighting => (int)MoveType.Ghost, MoveType.Poison => (int)MoveType.Steel, MoveType.Ground => (int)MoveType.Flying,
            MoveType.Ghost => (int)MoveType.Normal, MoveType.Electric => (int)MoveType.Ground, MoveType.Psychic => (int)MoveType.Dark,
            MoveType.Dragon => (int)MoveType.Fairy, _ => -1,
        };
        return on >= 0 && (foe.PersonalInfo.Type1 == on || foe.PersonalInfo.Type2 == on);
    }

    /// <summary>The knock-out moves in the order to try them on this helper: as picked - but on one with <see cref="Pickup"/> the surest
    /// first, so it's gone before the turn ends.</summary>
    public static int[] OrderFor(PKM? helper, IReadOnlyList<int> moves, IEnumerable<int> picked) =>
        helper?.Ability != Pickup ? picked.ToArray()
        : picked.OrderBy(k => NoEffect(moves[k], helper)).ThenByDescending(k => Sureness(moves[k])).ToArray();

    /// <summary>The knock-out moves (0-3) in use order: the chosen ones that are still allowed, else every allowed move.</summary>
    public static int[] KnockOutChoices(IReadOnlyList<int> moves, int[]? chosen)
    {
        var ok = Enumerable.Range(0, Math.Min(4, moves.Count)).Where(k => CanKnockOut(moves[k])).ToList();
        if (chosen is { Length: > 0 })
        {
            var picked = chosen.Where(ok.Contains).Distinct().ToArray();
            if (picked.Length > 0) return picked;
        }
        return ok.ToArray();
    }
}

/// <summary>Gen 7 SOS chain numbers: the shiny odds, the guaranteed perfect IVs and the Hidden Ability chance at a chain length.</summary>
public static class SosOdds
{
    /// <summary>The chain as the game counts it for the next helper. Sun / Moon's counter goes from 255 back to 0 and the bonuses
    /// start over; Ultra Sun / Ultra Moon's stays at 255 and keeps them. Checked on 3,022 logged helpers: on Sun the sure perfect
    /// IVs fall from 4 to 0 after helper 256 (and 512) and rise again at the same steps, on Ultra Moon they stay at 4.</summary>
    public static int Counter(int chain, bool rollsOver) => rollsOver ? chain % 256 : Math.Min(chain, 255);

    /// <summary>Shiny rolls per helper: 1 (+2 with the Shiny Charm), +4 from chain 11, +8 from 21, +12 from 31.</summary>
    public static int Rolls(int chain, bool charm) =>
        1 + (charm ? 2 : 0) + (chain >= 31 ? 12 : chain >= 21 ? 8 : chain >= 11 ? 4 : 0);

    /// <summary>The chance that the next helper is shiny.</summary>
    public static double Chance(int chain, bool charm) => 1 - Math.Pow(1 - 1 / 4096.0, Rolls(chain, charm));

    /// <summary>"1 in 315".</summary>
    public static string OneIn(int chain, bool charm) => $"1 in {Math.Round(1 / Chance(chain, charm)):N0}";

    /// <summary>Perfect IVs every helper is sure to have: 1 from chain 5, 2 from 10, 3 from 20, 4 from 30.</summary>
    public static int PerfectIvs(int chain) => chain >= 30 ? 4 : chain >= 20 ? 3 : chain >= 10 ? 2 : chain >= 5 ? 1 : 0;

    /// <summary>The chance of the Hidden Ability: 5% from chain 10, 10% from 20, 15% from 30.</summary>
    public static int HiddenAbilityPercent(int chain) => chain >= 30 ? 15 : chain >= 20 ? 10 : chain >= 10 ? 5 : 0;
}

/// <summary>
/// The Bag of a Gen 7 game, read from the 3DS's memory: the save's item block (PKHeX's layout - pouches of 4-byte entries,
/// item in the low 10 bits, count in the next 10). It sits a fixed distance before the trainer block in the save; memory
/// doesn't always keep that layout, so the block is looked for near it when that fails, and the address found is remembered.
/// </summary>
public static class Bag7
{
    public const int ShinyCharm = 632;
    public static readonly int AdrenalineOrb = Item("Adrenaline Orb"), MaxElixir = Item("Max Elixir"), Elixir = Item("Elixir"),
        MaxPotion = Item("Max Potion"), FullRestore = Item("Full Restore"), HyperPotion = Item("Hyper Potion"), LeppaBerry = Item("Leppa Berry");

    public static int Item(string name) => GameInfo.Strings.Item.ToList().FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static (SaveFile Sav, int Length, int FromTrainer) Layout(Game3DS g) => g.ShinyForgeId is "3ds_usun" or "3ds_umoon"
        ? (new SAV7USUM(), 0xE28, 0x1400)
        : (new SAV7SM(), 0xDE0, 0x1200);

    private static string Key(Game3DS g) => g.ShinyForgeId + ":bag";

    // each pouch's place in the item block and its number of slots (PKHeX's MyItem7SM / MyItem7USUM)
    private static readonly (InventoryType Type, int Offset, int Slots)[] PouchesSM =
    {
        (InventoryType.Items, 0x000, 430), (InventoryType.KeyItems, 0x6B8, 184), (InventoryType.TMHMs, 0x998, 108),
        (InventoryType.Medicine, 0xB48, 64), (InventoryType.Berries, 0xC48, 72), (InventoryType.ZCrystals, 0xD68, 30),
    };
    private static readonly (InventoryType Type, int Offset, int Slots)[] PouchesUSUM =
    {
        (InventoryType.Items, 0x000, 427), (InventoryType.KeyItems, 0x6AC, 198), (InventoryType.TMHMs, 0x9C4, 108),
        (InventoryType.Medicine, 0xB74, 60), (InventoryType.Berries, 0xC64, 67), (InventoryType.ZCrystals, 0xD70, 35),
        (InventoryType.BattleItems, 0xDFC, 11),
    };

    private static (InventoryType Type, int Offset, int Slots)[] Pouches(Game3DS g) => g.ShinyForgeId is "3ds_usun" or "3ds_umoon" ? PouchesUSUM : PouchesSM;

    /// <summary>Item → count of every item in the block, or null when it doesn't look like a Bag.</summary>
    public static Dictionary<int, int>? Parse(Game3DS g, ReadOnlySpan<byte> block) => Score(g, block).Counts;

    /// <summary>The Bag read from a block, with how many entries fit their pouch (Good) and how many don't (Bad). A real Bag
    /// can have an odd entry (a real Sun had key items kept with a count of 0, skipped here); random memory has many, so a
    /// block with more than 1 bad entry in 50 isn't a Bag (Counts null).</summary>
    public static (Dictionary<int, int>? Counts, int Bad, int Good) Score(Game3DS g, ReadOnlySpan<byte> block)
    {
        var (sav, length, _) = Layout(g);
        if (block.Length < length) return (null, int.MaxValue, 0);
        var counts = new Dictionary<int, int>();
        int bad = 0, good = 0;
        foreach (var (type, offset, slots) in Pouches(g))
        {
            var pouch = sav.Inventory.Pouches.First(p => p.Type == type);
            for (int i = 0; i < slots; i++)
            {
                var v = BitConverter.ToUInt32(block.Slice(offset + i * 4, 4));
                if (v == 0) continue;
                int item = (int)(v & 0x3FF), count = (int)((v >> 10) & 0x3FF);
                // kept with no count (key items on a real Sun - still owned: the Shiny Charm is one)
                if (item != 0 && count == 0) { if (type == InventoryType.KeyItems && pouch.CanContain((ushort)item)) counts.TryAdd(item, 0); continue; }
                if (item == 0 || count > 999 || !pouch.CanContain((ushort)item)) { bad++; continue; }
                good++;
                counts[item] = counts.GetValueOrDefault(item) + count;
            }
        }
        return (counts.Count >= 3 && bad * 50 <= good ? counts : null, bad, good);
    }

    /// <summary>The item block's distance before the trainer block in memory, measured on a real game (not the save's).</summary>
    private static uint? MeasuredFromTrainer(Game3DS g) => g.ShinyForgeId is "3ds_sun" or "3ds_moon" ? 0xEA0 : null;

    /// <summary>The item block's address: remembered, at the save layout's distance from the trainer block, or looked for near it.</summary>
    public static uint? Find(I3DSMemory mem, Game3DS g)
    {
        var (sav, length, fromTrainer) = Layout(g);
        var guesses = TradeOffer3DS.Learned(Key(g)).ToList();
        if (MeasuredFromTrainer(g) is uint measured) guesses.Add(g.TrainerTID - measured);
        guesses.Add(g.TrainerTID - (uint)fromTrainer);
        foreach (var a in guesses.Distinct())
        {
            try { if (Parse(g, mem.Read(a, length)) != null) { TradeOffer3DS.Remember(Key(g), new[] { a }); return a; } }
            catch (IOException) { throw; }
            catch { }
        }
        // look around the trainer block: a cheap test first (the first entries of the Items and Medicine pouches), then the whole block
        var med = sav.Inventory.Pouches.First(p => p.Type == InventoryType.Medicine);
        var medOffset = Pouches(g).First(p => p.Type == InventoryType.Medicine).Offset;
        uint from = g.TrainerTID - 0x30000, to = g.TrainerTID + 0x10000;
        byte[] area;
        try
        {
            area = new byte[to - from + length];
            for (uint a = from; a < to + length; a += 0x8000)
            {
                var n = (int)Math.Min(0x8000, to + length - a);
                mem.Read(a, n).CopyTo(area, a - from);
            }
        }
        catch (IOException) { throw; }
        catch { return null; }
        // the best fit wins: a block a few bytes off still mostly parses, but with more entries in the wrong pouch
        (int O, int Bad, int Good)? best = null;
        for (int o = 0; o + length <= area.Length; o += 4)
        {
            var first = BitConverter.ToUInt32(area, o);
            var firstMed = BitConverter.ToUInt32(area, o + medOffset);
            if (first == 0 || firstMed == 0 || ((first >> 10) & 0x3FF) is 0 or > 999 || !med.CanContain((ushort)(firstMed & 0x3FF))) continue;
            var (counts, bad, good) = Score(g, area.AsSpan(o, length));
            if (counts == null) continue;
            if (best is not { } b || bad < b.Bad || bad == b.Bad && good > b.Good) best = (o, bad, good);
        }
        if (best is not { } fit) return null;
        var found = from + (uint)fit.O;
        TradeOffer3DS.Remember(Key(g), new[] { found });
        AppPaths.Log($"SOS bot: the Bag is at 0x{found:X8} in {g.Name}");
        return found;
    }

    public static Dictionary<int, int>? Read(I3DSMemory mem, Game3DS g, uint at) => Parse(g, mem.Read(at, Layout(g).Length));
}

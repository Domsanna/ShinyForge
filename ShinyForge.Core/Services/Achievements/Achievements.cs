using System.Collections.Concurrent;
using System.Reflection;
using PKHeX.Core;

namespace ShinyForge.Services.Achievements;

/// <summary>How hard an achievement is: Bronze (easy) to Platinum (the hardest).</summary>
public enum Tier { Bronze, Silver, Gold, Platinum }

/// <summary>One ShinyForge achievement. Every one is checked automatically from the save / the live game / the hunter.</summary>
public sealed class Achievement
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required Tier Tier { get; init; }
    public required Req Req { get; init; }
    public string SetId { get; internal set; } = "";
    public string Key => SetId + "/" + Id;
    public static int Points(Tier t) => t switch { Tier.Bronze => 15, Tier.Silver => 30, Tier.Gold => 90, _ => 180 };
}

/// <summary>
/// The achievements of one game (every version has its own: X and Y don't share a set). Only games RetroAchievements
/// doesn't cover get one - the 3DS and Switch games, and FireRed / LeafGreen on the Switch.
/// </summary>
public sealed class AchievementSet
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    /// <summary>The <see cref="Core.GameCatalog"/> games this set is for.</summary>
    public required string[] GameIds { get; init; }
    public required GameVersion[] Versions { get; init; }
    public required EntityContext Context { get; init; }
    /// <summary>The ribbon a Pokémon gets for entering this game's Hall of Fame (null: the game has none).</summary>
    public string? ChampionRibbon { get; init; }
    /// <summary>The save keeps a badge count (PKHeX reads it).</summary>
    public bool HasBadges { get; init; }
    /// <summary>A ShinyForge hunter runs this game (encounter / shiny counts come from it).</summary>
    public bool HasHunter { get; init; }
    public List<Achievement> List { get; } = new();

    public int MaxPoints => List.Sum(a => Achievement.Points(a.Tier));
}

/// <summary>One owned Pokémon: party or box, caught by the player (own OT) or not.</summary>
public sealed record Mon(PKM Pk, bool OwnOT, bool InParty);

/// <summary>Everything the achievements look at for one game, from its save (or the live game) and the hunter.</summary>
public sealed class GameState
{
    public required AchievementSet Set { get; init; }
    public GameVersion Version { get; init; }
    public List<Mon> Mons { get; } = new();
    public IEnumerable<Mon> Party => Mons.Where(m => m.InParty);
    /// <summary>Species the game's own Pokédex marks as caught.</summary>
    public HashSet<ushort> DexCaught { get; } = new();
    public int? Badges { get; set; }
    public long? Money { get; set; }
    public int? Hours { get; set; }
    /// <summary>Item id → count in the bag (null: not read).</summary>
    public Dictionary<int, int>? Items { get; set; }
    public int HuntEncounters { get; set; }
    public int HuntShinies { get; set; }
    public string Source { get; set; } = "";
    /// <summary>Achievement keys already earned (for "earn every other achievement").</summary>
    public HashSet<string> Unlocked { get; } = new();

    /// <summary>The Pokédex count: the save's own, else the species owned.</summary>
    public int Dex => Math.Max(DexCaught.Count, Mons.Select(m => m.Pk.Species).Distinct().Count());
}

/// <summary>A requirement: how far the player is (Have of Need).</summary>
public abstract class Req
{
    public abstract (long Have, long Need) Progress(GameState s);
    public bool Met(GameState s) { var (h, n) = Progress(s); return h >= n; }
    /// <summary>Problems that make it impossible in one version of the set (the self-test checks every achievement).</summary>
    public virtual IEnumerable<string> Check(Obtainable o) => Array.Empty<string>();
}

/// <summary>What can be caught / hatched / received in one game version (PKHeX's encounter data) - for the self-test.</summary>
public abstract class Obtainable
{
    public required AchievementSet Set { get; init; }
    public required GameVersion Version { get; init; }
    /// <summary>Every (species, form) the version has an encounter for (gifts from events don't count).</summary>
    public abstract IReadOnlyCollection<(ushort Species, byte Form)> All { get; }
    public abstract bool Has(ushort species, byte form, bool shiny);
}

/// <summary>
/// Which Pokémon count. Species-level parts (species, types, generation, legendary...) are checked against PKHeX's encounter
/// data by the self-test; the Pokémon-level parts (ball, level, IVs, marks...) are read from each owned Pokémon.
/// </summary>
public sealed class F
{
    public ushort[]? Species { get; init; }
    /// <summary>-1 = any form; with <see cref="Species"/> also used by the self-test.</summary>
    public int Form { get; init; } = -1;
    public bool Shiny { get; init; }
    /// <summary>Square shiny (shiny XOR 0).</summary>
    public bool Square { get; init; }
    /// <summary>0 = male, 1 = female, -1 = any.</summary>
    public int Gender { get; init; } = -1;
    public int MinLevel { get; init; }
    public Ball Ball { get; init; } = Ball.None;
    /// <summary>Has one of these types (MoveType numbers).</summary>
    public MoveType[]? Types { get; init; }
    /// <summary>Only one type, and it's this.</summary>
    public MoveType? Mono { get; init; }
    /// <summary>The species was introduced in one of these generations.</summary>
    public int[]? Gens { get; init; }
    public bool Legendary { get; init; }
    public bool Mythical { get; init; }
    /// <summary>Legendary, Mythical, Ultra Beast or Paradox: excluded with <see cref="NotSpecial"/>.</summary>
    public bool NotSpecial { get; init; }
    public bool UltraBeast { get; init; }
    public bool Paradox { get; init; }
    public int MaxBst { get; init; }
    public int MinBst { get; init; }
    public int EggGroup { get; init; }
    public bool Regional { get; init; }
    public bool Starter { get; init; }
    public bool NotStarter { get; init; }
    /// <summary>A species that can Mega Evolve.</summary>
    public bool MegaCapable { get; init; }
    public bool Fossil { get; init; }
    // ---- the Pokémon itself
    public bool OwnOT { get; init; }
    public Nature? Nature { get; init; }
    public int PerfectIvs { get; init; }
    public bool MaxEvs { get; init; }
    public bool HiddenAbility { get; init; }
    public bool Hatched { get; init; }
    public bool Nicknamed { get; init; }
    public bool MaxFriendship { get; init; }
    public bool Pokerus { get; init; }
    public string? Ribbon { get; init; }
    public bool AnyMark { get; init; }
    public bool Alpha { get; init; }
    public bool Gmax { get; init; }
    public bool MaxDynamax { get; init; }
    public MoveType? Tera { get; init; }
    public bool Jumbo { get; init; }
    public bool Mini { get; init; }
    public bool MaxAvs { get; init; }
    public bool InParty { get; init; }
    public Func<PKM, bool>? Extra { get; init; }

    public static F Of(params ushort[] species) => new() { Species = species };
    public static F Of(params PKHeX.Core.Species[] species) => new() { Species = species.Select(s => (ushort)s).ToArray() };
    public static readonly F Any = new();

    public F With(Func<F, F> change) => change(this);

    // ------------------------------------------------------------------ species level
    public bool SpeciesOk(ushort sp, byte form, IPersonalTable pt)
    {
        if (Species != null && !Species.Contains(sp)) return false;
        if (Form >= 0 && form != Form) return false;
        if (Gens != null && !Gens.Contains(GenOf(sp))) return false;
        if (Legendary && !(SpeciesCategory.IsLegendary(sp) || SpeciesCategory.IsSubLegendary(sp))) return false;
        if (Mythical && !SpeciesCategory.IsMythical(sp)) return false;
        if (UltraBeast && !SpeciesCategory.IsUltraBeast(sp)) return false;
        if (Paradox && !SpeciesCategory.IsParadox(sp)) return false;
        if (NotSpecial && IsSpecial(sp)) return false;
        if (Regional && !IsRegional(sp, form)) return false;
        if (Starter && !IsStarter(sp)) return false;
        if (NotStarter && IsStarter(sp)) return false;
        if (MegaCapable && !FormInfo.HasMegaForm(sp)) return false;
        if (Fossil && !Fossils.Contains(sp)) return false;
        if (Types != null || Mono != null || MaxBst > 0 || MinBst > 0 || EggGroup > 0 || Gender >= 0)
        {
            if (!pt.IsPresentInGame(sp, form)) return false;
            var pi = pt.GetFormEntry(sp, form);
            if (Types != null && !Types.Any(t => pi.Type1 == (byte)t || pi.Type2 == (byte)t)) return false;
            if (Mono is { } m && (pi.Type1 != (byte)m || pi.Type2 != (byte)m)) return false;
            var bst = pi.HP + pi.ATK + pi.DEF + pi.SPA + pi.SPD + pi.SPE;
            if (MaxBst > 0 && bst > MaxBst) return false;
            if (MinBst > 0 && bst < MinBst) return false;
            if (EggGroup > 0 && pi.EggGroup1 != EggGroup && pi.EggGroup2 != EggGroup) return false;
            if (Gender == 0 && (pi.Genderless || pi.OnlyFemale)) return false;
            if (Gender == 1 && (pi.Genderless || pi.OnlyMale)) return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ the Pokémon
    public bool Ok(Mon m, IPersonalTable pt)
    {
        var pk = m.Pk;
        if (!SpeciesOk(pk.Species, pk.Form, pt)) return false;
        if (Shiny && !pk.IsShiny) return false;
        if (Square && !(pk.IsShiny && pk.ShinyXor == 0)) return false;
        if (Gender >= 0 && pk.Gender != Gender) return false;
        if (MinLevel > 0 && pk.CurrentLevel < MinLevel) return false;
        if (Ball != Ball.None && pk.Ball != (byte)Ball) return false;
        if (OwnOT && !m.OwnOT) return false;
        if (InParty && !m.InParty) return false;
        if (Nature is { } n && pk.Nature != n) return false;
        if (PerfectIvs > 0 && new[] { pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE }.Count(v => v == 31) < PerfectIvs) return false;
        if (MaxEvs && pk.EV_HP + pk.EV_ATK + pk.EV_DEF + pk.EV_SPA + pk.EV_SPD + pk.EV_SPE < 508) return false;
        if (HiddenAbility && pk.AbilityNumber != 4) return false;
        if (Hatched && !pk.WasEgg) return false;
        if (Nicknamed && !pk.IsNicknamed) return false;
        if (MaxFriendship && pk.CurrentFriendship < 255) return false;
        if (Pokerus && pk.PokerusStrain == 0) return false;
        if (Ribbon != null && !Flag(pk, Ribbon)) return false;
        if (AnyMark && !HasMark(pk)) return false;
        if (Alpha && !(pk is IAlpha a && a.IsAlpha)) return false;
        if (Gmax && !(pk is IGigantamax g && g.CanGigantamax)) return false;
        if (MaxDynamax && !(pk is IDynamaxLevel d && d.DynamaxLevel >= 10)) return false;
        if (Tera is { } tt && !(pk is ITeraType t && (byte)t.TeraType == (byte)tt)) return false;
        if (Jumbo && !(pk is IScaledSize3 s3 ? s3.Scale == 255 : pk is IScaledSize ss && ss.HeightScalar == 255)) return false;
        if (Mini && !(pk is IScaledSize3 s4 ? s4.Scale == 0 : pk is IScaledSize sz && sz.HeightScalar == 0)) return false;
        if (MaxAvs && !(pk is IAwakened av && av.AV_HP + av.AV_ATK + av.AV_DEF + av.AV_SPA + av.AV_SPD + av.AV_SPE >= 1200)) return false;
        if (Extra != null && !Extra(pk)) return false;
        return true;
    }

    // ------------------------------------------------------------------ helpers
    public static int GenOf(ushort sp) => sp switch { <= 151 => 1, <= 251 => 2, <= 386 => 3, <= 493 => 4, <= 649 => 5, <= 721 => 6, <= 809 => 7, <= 905 => 8, _ => 9 };

    public static bool IsSpecial(ushort sp) => SpeciesCategory.IsLegendary(sp) || SpeciesCategory.IsSubLegendary(sp) || SpeciesCategory.IsMythical(sp)
                                               || SpeciesCategory.IsUltraBeast(sp) || SpeciesCategory.IsParadox(sp);

    /// <summary>Every starter line (base, middle, final) of Gen 1 to 9.</summary>
    public static readonly HashSet<ushort> Starters = new ushort[] { 1, 4, 7, 152, 155, 158, 252, 255, 258, 387, 390, 393, 495, 498, 501, 650, 653, 656, 722, 725, 728, 810, 813, 816, 906, 909, 912 }
        .SelectMany(b => new[] { b, (ushort)(b + 1), (ushort)(b + 2) }).ToHashSet();

    public static bool IsStarter(ushort sp) => Starters.Contains(sp);

    public static readonly HashSet<ushort> Fossils = new ushort[] { 138, 139, 140, 141, 142, 345, 346, 347, 348, 408, 409, 410, 411, 564, 565, 566, 567, 696, 697, 698, 699, 880, 881, 882, 883 }.ToHashSet();

    /// <summary>Alolan, Galarian, Hisuian and Paldean forms, and the evolutions only a regional form has.</summary>
    public static bool IsRegional(ushort sp, byte form) => form != 0 && RegionalForms.Contains(sp) || RegionalOnly.Contains(sp);

    private static readonly HashSet<ushort> RegionalForms = new ushort[]
    {
        19, 20, 26, 27, 28, 37, 38, 50, 51, 52, 53, 74, 75, 76, 88, 89, 103, 105,                       // Alola
        77, 78, 79, 80, 83, 110, 122, 144, 145, 146, 199, 222, 263, 264, 554, 555, 562, 618,             // Galar
        58, 59, 100, 101, 157, 211, 215, 503, 549, 550, 570, 571, 628, 705, 706, 713, 724,               // Hisui
        128, 194,                                                                                         // Paldea
    }.ToHashSet();

    private static readonly HashSet<ushort> RegionalOnly = new ushort[] { 862, 863, 864, 865, 866, 867, 902, 903, 904, 980 }.ToHashSet();

    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Props = new();

    public static bool Flag(PKM pk, string name) =>
        Props.GetOrAdd((pk.GetType(), name), k => k.Item1.GetProperty(k.Item2)) is { PropertyType: var t } p && t == typeof(bool) && (bool)p.GetValue(pk)!;

    public static bool HasMark(PKM pk) => pk.GetType().GetProperties()
        .Any(p => p.Name.StartsWith("RibbonMark") && p.PropertyType == typeof(bool) && (bool)p.GetValue(pk)!);
}

// ====================================================================== requirements
/// <summary>Own <c>n</c> Pokémon that fit (distinct = different species, or different species+forms).</summary>
public sealed class Own(F f, int n = 1, bool distinct = false, bool forms = false) : Req
{
    public F Filter => f;
    public override (long, long) Progress(GameState s)
    {
        var pt = Personal(s.Set);
        var fit = s.Mons.Where(m => f.Ok(m, pt));
        long have = distinct ? fit.Select(m => forms ? m.Pk.Species * 100 + m.Pk.Form : m.Pk.Species).Distinct().Count() : fit.Count();
        return (Math.Min(have, n), n);
    }

    public override IEnumerable<string> Check(Obtainable o) => Achievements.CheckFilter(o, f, distinct ? n : 1, forms);

    internal static IPersonalTable Personal(AchievementSet set) => Achievements.Personal(set);
}

/// <summary>Own one Pokémon for every filter (a set of species, one of each).</summary>
public sealed class OwnEach(params F[] fs) : Req
{
    public override (long, long) Progress(GameState s)
    {
        var pt = Achievements.Personal(s.Set);
        return (fs.Count(f => s.Mons.Any(m => f.Ok(m, pt))), fs.Length);
    }
    public override IEnumerable<string> Check(Obtainable o) => fs.SelectMany(f => Achievements.CheckFilter(o, f, 1, false));
}

/// <summary>A party where at least <c>n</c> Pokémon fit (distinct: different species).</summary>
public sealed class Team(F f, int n = 6, bool distinct = false) : Req
{
    public override (long, long) Progress(GameState s)
    {
        var pt = Achievements.Personal(s.Set);
        var fit = s.Party.Where(m => f.Ok(m, pt));
        long have = distinct ? fit.Select(m => m.Pk.Species).Distinct().Count() : fit.Count();
        return (Math.Min(have, n), n);
    }
    public override IEnumerable<string> Check(Obtainable o) => Achievements.CheckFilter(o, f, distinct ? n : 1, false);
}

/// <summary>A party that has one Pokémon for each filter.</summary>
public sealed class TeamHas(params F[] fs) : Req
{
    public override (long, long) Progress(GameState s)
    {
        var pt = Achievements.Personal(s.Set);
        var party = s.Party.ToList();
        return (fs.Count(f => party.Any(m => f.Ok(m, pt))), fs.Length);
    }
    public override IEnumerable<string> Check(Obtainable o) => fs.SelectMany(f => Achievements.CheckFilter(o, f, 1, false));
}

/// <summary>The game's Pokédex: <c>n</c> species caught.</summary>
public sealed class Dex(int n) : Req
{
    public override (long, long) Progress(GameState s) => (Math.Min(s.Dex, n), n);
    public override IEnumerable<string> Check(Obtainable o)
    {
        var species = o.All.Select(x => x.Species).Distinct().Count();
        if (species < n) yield return $"Pokédex {n}: only {species} species can be caught in {o.Version}";
    }
}

/// <summary>Entered the Hall of Fame: a Pokémon has the game's champion ribbon.</summary>
public sealed class Champion : Req
{
    public override (long, long) Progress(GameState s) =>
        (s.Set.ChampionRibbon is { } r && s.Mons.Any(m => F.Flag(m.Pk, r)) ? 1 : 0, 1);
    public override IEnumerable<string> Check(Obtainable o)
    {
        if (o.Set.ChampionRibbon == null) yield return "the game has no champion ribbon to check";
    }
}

/// <summary>
/// Became champion with a particular team: every Pokémon with the champion ribbon fits, and there are
/// <c>min</c> to <c>max</c> of them (the Hall of Fame team).
/// </summary>
public sealed class ChampionWith(F f, int min = 1, int max = 6) : Req
{
    public override (long, long) Progress(GameState s)
    {
        if (s.Set.ChampionRibbon is not { } r) return (0, 1);
        var pt = Achievements.Personal(s.Set);
        var team = s.Mons.Where(m => F.Flag(m.Pk, r)).ToList();
        return (team.Count >= min && team.Count <= max && team.All(m => f.Ok(m, pt)) ? 1 : 0, 1);
    }
    public override IEnumerable<string> Check(Obtainable o)
    {
        if (o.Set.ChampionRibbon == null) yield return "the game has no champion ribbon to check";
        foreach (var p in Achievements.CheckFilter(o, f, 1, false)) yield return p;
    }
}

public sealed class Badges(int n) : Req
{
    public override (long, long) Progress(GameState s) => (Math.Min(s.Badges ?? 0, n), n);
    public override IEnumerable<string> Check(Obtainable o)
    {
        if (!o.Set.HasBadges) yield return "the save has no badge count";
        if (n > 8) yield return "more than 8 badges";
    }
}

public sealed class Money(long n) : Req
{
    public override (long, long) Progress(GameState s) => (Math.Min(s.Money ?? 0, n), n);
}

public sealed class Hours(int n) : Req
{
    public override (long, long) Progress(GameState s) => (Math.Min(s.Hours ?? 0, n), n);
}

/// <summary>Encounters (or shinies) found by ShinyForge's hunter in this game.</summary>
public sealed class Hunt(int n, bool shinies = false) : Req
{
    public override (long, long) Progress(GameState s) => (Math.Min(shinies ? s.HuntShinies : s.HuntEncounters, n), n);
    public override IEnumerable<string> Check(Obtainable o)
    {
        if (!o.Set.HasHunter) yield return "ShinyForge has no hunter for this game";
    }
}

/// <summary>Hold <c>n</c> of an item (one of several ids) in the bag.</summary>
public sealed class Item(int n, params int[] ids) : Req
{
    public override (long, long) Progress(GameState s) => (Math.Min(s.Items == null ? 0 : ids.Sum(i => s.Items.GetValueOrDefault(i)), n), n);
}

/// <summary>Own Pokémon that fit with <c>n</c> different keys (forms, balls, Tera types...).</summary>
public sealed class OwnBy(F f, int n, Func<PKM, int> key) : Req
{
    public override (long, long) Progress(GameState s)
    {
        var pt = Achievements.Personal(s.Set);
        return (Math.Min(s.Mons.Where(m => f.Ok(m, pt)).Select(m => key(m.Pk)).Distinct().Count(), n), n);
    }
    public override IEnumerable<string> Check(Obtainable o) => Achievements.CheckFilter(o, f, 1, false);
}

/// <summary>Own <c>n</c> of one species (any species that fits).</summary>
public sealed class SameSpecies(F f, int n) : Req
{
    public override (long, long) Progress(GameState s)
    {
        var pt = Achievements.Personal(s.Set);
        var most = s.Mons.Where(m => f.Ok(m, pt)).GroupBy(m => m.Pk.Species).Select(g => g.Count()).DefaultIfEmpty(0).Max();
        return (Math.Min(most, n), n);
    }
    public override IEnumerable<string> Check(Obtainable o) => Achievements.CheckFilter(o, f, 1, false);
}

/// <summary><c>n</c> different marks across all your Pokémon.</summary>
public sealed class Marks(int n) : Req
{
    public override (long, long) Progress(GameState s) =>
        (Math.Min(s.Mons.SelectMany(m => m.Pk.GetType().GetProperties()
            .Where(p => p.Name.StartsWith("RibbonMark") && p.PropertyType == typeof(bool) && (bool)p.GetValue(m.Pk)!).Select(p => p.Name)).Distinct().Count(), n), n);
    public override IEnumerable<string> Check(Obtainable o)
    {
        if (o.Set.Context is not (EntityContext.Gen8 or EntityContext.Gen9)) yield return "the game has no marks";
    }
}

/// <summary>Became champion with a team of at least <c>min</c> Pokémon that all share one type.</summary>
public sealed class ChampionMonotype(int min = 3) : Req
{
    public override (long, long) Progress(GameState s)
    {
        if (s.Set.ChampionRibbon is not { } r) return (0, 1);
        var pt = Achievements.Personal(s.Set);
        var team = s.Mons.Where(m => F.Flag(m.Pk, r)).Select(m => pt.GetFormEntry(m.Pk.Species, m.Pk.Form)).ToList();
        if (team.Count < min) return (0, 1);
        var shared = Enumerable.Range(0, 18).Any(t => team.All(p => p.Type1 == t || p.Type2 == t));
        return (shared ? 1 : 0, 1);
    }
    public override IEnumerable<string> Check(Obtainable o)
    {
        if (o.Set.ChampionRibbon == null) yield return "the game has no champion ribbon to check";
    }
}

/// <summary>Every other achievement of the set (the Platinum for completing the game).</summary>
public sealed class EveryOther : Req
{
    public override (long, long) Progress(GameState s)
    {
        var others = s.Set.List.Where(a => a.Req != this).ToList();
        return (others.Count(a => s.Unlocked.Contains(a.Key)), others.Count);
    }
}

/// <summary>All of these.</summary>
public sealed class All(params Req[] reqs) : Req
{
    public override (long, long) Progress(GameState s) => (reqs.Count(r => r.Met(s)), reqs.Length);
    public override IEnumerable<string> Check(Obtainable o) => reqs.SelectMany(r => r.Check(o));
}

public static partial class Achievements
{
    private static readonly ConcurrentDictionary<EntityContext, IPersonalTable> PersonalCache = new();

    public static IPersonalTable Personal(AchievementSet set) => PersonalCache.GetOrAdd(set.Context, _ => set.Context switch
    {
        EntityContext.Gen3 => PersonalTable.FR,
        EntityContext.Gen6 => PersonalTable.AO,
        EntityContext.Gen7 => PersonalTable.USUM,
        EntityContext.Gen7b => PersonalTable.GG,
        EntityContext.Gen8 => PersonalTable.SWSH,
        EntityContext.Gen8a => PersonalTable.LA,
        EntityContext.Gen8b => PersonalTable.BDSP,
        EntityContext.Gen9 => PersonalTable.SV,
        _ => PersonalTable.ZA,
    });

    /// <summary>Can <c>n</c> different Pokémon that fit be had in this version?</summary>
    internal static IEnumerable<string> CheckFilter(Obtainable o, F f, int n, bool forms)
    {
        var pt = Personal(o.Set);
        var fit = o.All.Where(x => f.SpeciesOk(x.Species, x.Form, pt) && o.Has(x.Species, x.Form, f.Shiny || f.Square)).ToList();
        var count = forms ? fit.Count : fit.Select(x => x.Species).Distinct().Count();
        if (count < n)
        {
            var what = f.Species != null ? string.Join("/", f.Species.Select(s => (Species)s)) : "Pokémon that fit";
            yield return $"needs {n} {(f.Shiny || f.Square ? "shiny " : "")}{what}{(f.Form >= 0 ? $" (form {f.Form})" : "")} but {count} can be had in {o.Version}";
        }
    }
}

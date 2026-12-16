using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// "Where do I find this Pokémon?" for one game: every place PKHeX knows the Pokémon (or a Pokémon that evolves into it)
/// can be met in THAT game / version - wild areas, fixed encounters, gifts, raids, in-game trades, breeding - so the
/// player can walk there before starting a hunt. Event gifts are left out (they can't be hunted).
/// </summary>
public static class WhereToFind
{
    /// <summary>One place: where, how (wild in grass, Old Rod, Max Raid...), levels, and the Pokémon to catch if it isn't the target itself.</summary>
    public sealed record Place(string Location, string How, int LevelMin, int LevelMax, string? Catch, int Order)
    {
        public string Levels => LevelMin == LevelMax ? $"Lv. {LevelMin}" : $"Lv. {LevelMin}-{LevelMax}";

        /// <summary>The line shown in the drop-down: "Viridian Forest - wild (grass), Lv. 3-5".</summary>
        public override string ToString() =>
            Location + (Location.Equals(How, StringComparison.OrdinalIgnoreCase) ? "" : $" - {How}") + (LevelMin > 0 ? $", {Levels}" : "") + (Catch != null ? $" ({Catch})" : "");
    }

    private static readonly Dictionary<(string, ushort, int), List<Place>> Cache = new();
    private static readonly object Gate = new();

    /// <summary>The places for a species (form -1 = any form) in the game, best first: wild, fixed, raids, gifts, trades, eggs.</summary>
    public static List<Place> For(Game game, ushort species, int form = -1)
    {
        if (game.Versions.Length == 0 || species == 0) return new();
        lock (Gate)
        {
            if (Cache.TryGetValue((game.Id, species, form), out var hit)) return hit;
            var list = Compute(game, species, form);
            Cache[(game.Id, species, form)] = list;
            return list;
        }
    }

    private static List<Place> Compute(Game game, ushort species, int form)
    {
        var context = game.Versions[0].Context;
        var personal = GameData.GetPersonal(game.Versions[0]);
        var formCount = species <= personal.MaxSpeciesID ? Math.Max((byte)1, personal[species].FormCount) : (byte)1;
        // Gen 2/3 Unown: the letter comes from the DVs / PID, so every place gives every letter
        var anyForm = form < 0 || (species == (ushort)Species.Unown && game.Gen <= 3);
        var forms = anyForm ? Enumerable.Range(0, formCount).Select(f => (byte)f) : new[] { (byte)form };

        var raw = new List<(string Loc, string How, int Order, int Min, int Max, string? Catch)>();
        foreach (var f in forms)
        {
            var pk = EntityBlank.GetBlank(context, LanguageID.English);
            pk.Species = species;
            pk.Form = f;
            pk.SetGender(pk.GetSaneGender());
            List<IEncounterable> encs;
            try { encs = EncounterMovesetGenerator.GenerateEncounters(pk, ReadOnlyMemory<ushort>.Empty, game.Versions).ToList(); }
            catch { continue; }
            foreach (var e in encs)
            {
                // only this game / version (PKHeX also offers other games' encounters that could be traded over)
                if (!game.Versions.Any(v => e.Version == v || e.Version.Contains(v))) continue;
                // a different form of the target itself (Alolan vs. Kantonian...) - a random form (>= count) is fine
                if (!anyForm && e.Species == species && e.Form != f && e.Form < formCount) continue;
                if (Method(e) is not { } m) continue;
                var catchName = e.Species != species ? SpeciesName.GetSpeciesName(e.Species, 2) : null;
                string? catchText = catchName == null ? null : e.IsEgg ? $"hatch {catchName} and evolve it" : $"catch {catchName} and evolve it";
                var (min, max) = m.How == "in-game trade" ? (0, 0) : (e.LevelMin, e.LevelMax);
                raw.Add((LocationOf(e, m.How), m.How, m.Order, min, max, catchText));
            }
        }
        // one line per place + way + Pokémon, with the level range of all its slots
        return raw.GroupBy(r => (r.Loc, r.How, r.Catch))
            .Select(g => new Place(g.Key.Loc, g.Key.How, g.Min(x => x.Min), g.Max(x => x.Max), g.Key.Catch, g.Min(x => x.Order)))
            .OrderBy(p => p.Order).ThenBy(p => p.Catch != null).ThenBy(p => p.Location, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.LevelMin)
            .ToList();
    }

    private static string LocationOf(IEncounterable e, string how)
    {
        if (how == "gift Egg") return e.Generation <= 2 ? "Someone gives you an Egg" : "Gift Egg";
        if (e.IsEgg) return "Breeding";
        if (how == "in-game trade") return "In-game trade";
        if (how == "Tera Raid Battle") return "Tera Raid crystals";
        string name;
        try { name = GameInfo.GetLocationName(false, e.Location, e.Generation, e.Generation, e.Version) ?? ""; }
        catch { name = ""; }
        name = name.Trim();
        // PKHeX's stand-ins for "no real place" ("(None)", "——————", "a Link Trade (NPC)"...)
        // Gen 1 keeps no places for its gifts / fixed Pokémon (Eevee in Celadon, the Snorlax...)
        if (name.Length == 0 && e.Generation == 1) return "No place in the game's data (Gen 1 gift or fixed Pokémon)";
        if (name.Length == 0 || name.StartsWith('(') || name.StartsWith('—') || name.StartsWith('-') || name.StartsWith("a ", StringComparison.Ordinal))
            return "Special encounter (no fixed map spot)";
        return name;
    }

    /// <summary>How the encounter happens and its sort order, or null for ones a player can't go to (events, distributions).</summary>
    private static (string How, int Order)? Method(IEncounterable e)
    {
        var t = e.GetType().Name;
        if (e is MysteryGift || t.Contains("Dist") || t.Contains("Might") || t.EndsWith("8ND", StringComparison.Ordinal) || t is "EncounterGift1" or "EncounterGift2" or "EncounterGift3" || e.Location == 255 && e.Generation == 3)
            return null; // events and fateful encounters
        if (e.IsEgg && t.StartsWith("EncounterStatic", StringComparison.Ordinal)) return ("gift Egg", 4);
        if (e.IsEgg) return ("hatch from an Egg", 7);
        if (t.StartsWith("EncounterTrade", StringComparison.Ordinal)) return ("in-game trade", 6);
        if (t.Contains("GO", StringComparison.Ordinal)) return ("brought over from Pokémon GO", 8);
        if (t.StartsWith("EncounterSlot", StringComparison.Ordinal)) return (WildText(e), 0);
        if (t.StartsWith("EncounterStatic8N", StringComparison.Ordinal)) return ("Max Raid Battle", 2);
        if (t.StartsWith("EncounterStatic8U", StringComparison.Ordinal)) return ("Dynamax Adventure", 2);
        if (t.StartsWith("EncounterTera", StringComparison.Ordinal)) return ("Tera Raid Battle", 2);
        if (t.Contains("Pokewalker")) return ("Pokéwalker", 5);
        if (t.Contains("Entree")) return ("Entralink", 5);
        if (t.StartsWith("EncounterGift", StringComparison.Ordinal) || Prop(e, "Gift") is true) return ("gift", 4);
        var text = Prop(e, "Roaming") is true || Prop(e, "IsRoaming") is true ? "roaming (moves around the region)" : "fixed encounter";
        if (Prop(e, "Weather")?.ToString() is { } w && Interesting(w)) text += $", {w} weather";
        return (text, 1);
    }

    private static string WildText(IEncounterable e)
    {
        var parts = new List<string>();
        if (Prop(e, "Type")?.ToString() is { } type && type is not ("Standard" or "None" or "Any"))
            parts.Add(type switch
            {
                "Grass" => "grass",
                "Surf" => "surfing",
                "Old_Rod" => "Old Rod",
                "Good_Rod" => "Good Rod",
                "Super_Rod" => "Super Rod",
                "Rock_Smash" => "Rock Smash",
                "Headbutt" => "Headbutt trees",
                "BugContest" => "Bug-Catching Contest",
                "SOS" => "SOS call",
                "Horde" => "horde",
                "FriendSafari" => "Friend Safari",
                "HiddenGrotto" => "Hidden Grotto",
                "MassOutbreakRegular" => "Mass Outbreak",
                "MassOutbreakMassive" => "Massive Mass Outbreak",
                "Distortion" => "space-time distortion",
                // Sword / Shield: walking around in the overworld vs. the "!" in tall grass
                _ when type.StartsWith("Symbol", StringComparison.Ordinal) => "walking around in the overworld",
                _ when type.StartsWith("Hidden", StringComparison.Ordinal) => "hidden in tall grass (\"!\")",
                _ when type.StartsWith("Surfing", StringComparison.Ordinal) => "surfing",
                _ when type.StartsWith("Fishing", StringComparison.Ordinal) || type.StartsWith("OnlyFishing", StringComparison.Ordinal) => "fishing",
                _ when type.StartsWith("Sky", StringComparison.Ordinal) || type.StartsWith("Flying", StringComparison.Ordinal) => "flying",
                _ => Words(type.Replace('_', ' ')),
            });
        if (Prop(e, "IsAlpha") is true) parts.Add("Alpha");
        if (Prop(e, "Weather")?.ToString() is { } w && Interesting(w)) parts.Add($"{w} weather");
        return parts.Count == 0 ? "wild" : $"wild ({string.Join(", ", parts)})";
    }

    /// <summary>Weather worth telling (SwSh "Thunderstorm"), not "Normal" / "Standard" / every weather.</summary>
    private static bool Interesting(string weather) =>
        weather.Length > 0 && !weather.Contains("Normal") && !weather.Contains("Standard") && weather is not "None" && !weather.StartsWith("All", StringComparison.Ordinal) && !weather.Contains(',');

    private static string Words(string s) =>
        string.Concat(s.Select((c, i) => i > 0 && char.IsUpper(c) && char.IsLower(s[i - 1]) ? " " + c : c.ToString()));

    private static object? Prop(object o, string name)
    {
        try { return o.GetType().GetProperty(name)?.GetValue(o); } catch { return null; }
    }
}

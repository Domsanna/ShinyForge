using System.Collections.Concurrent;
using PKHeX.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// One kind of Pokémon a game's RoCs-PC folders hold: a species in one form and gender, shiny or not, and the files that have
/// it, all legal (best first: the Collection folder, then RNG &amp; Shiny, then Events). The first of them is given.
/// Every further file of the same kind (an event Charmander next to the Collection's) has an entry of its own, with just that file.
/// </summary>
public sealed record CatalogEntry(string Key, ushort Species, byte Form, byte Gender, bool Shiny, bool DualGender, string Label, IReadOnlyList<string> Files)
{
    /// <summary>One particular file, listed next to its kind's own entry.</summary>
    public bool OneFile => Key.Contains('@');

    /// <summary>Still an Egg: only given when it's ticked, never as a species of the Pokédex trade.</summary>
    public bool Egg => Key.Split('@')[0].EndsWith(GiveawayCatalog.EggKey, StringComparison.Ordinal);

    public override string ToString() => Label;
}

/// <summary>
/// Every Pokémon a game's RoCs-PC folders hold, one entry per species, form, gender and shininess and one for each further file of
/// the same kind, in National Dex order: the list the trade bot's "Chosen Pokémon" picks from, and the Pokédex trade's forms-and-genders list. Only files
/// PKHeX calls legal are in it (a second or so for a thousand files); they're checked again when a plan is made.
/// </summary>
public static class GiveawayCatalog
{
    private static readonly ConcurrentDictionary<string, (string Stamp, List<CatalogEntry> Entries, List<string> NotLegal)> Cache = new(StringComparer.OrdinalIgnoreCase);

    internal const string EggKey = "-egg";

    /// <summary>The key a chosen Pokémon is saved by.</summary>
    public static string KeyOf(ushort species, byte form, byte gender, bool shiny) => $"{species}-{form}-{gender}-{(shiny ? "s" : "n")}";

    public static List<CatalogEntry> For(string root, string gameId, GameVersion v) => Read(root, gameId, v).Entries;

    /// <summary>The game's files the list leaves out because they aren't legal: "file name: why".</summary>
    public static List<string> NotLegal(string root, string gameId, GameVersion v) => Read(root, gameId, v).NotLegal;

    private static (List<CatalogEntry> Entries, List<string> NotLegal) Read(string root, string gameId, GameVersion v)
    {
        var files = Giveaways.Files(root, gameId);
        var id = $"{root}|{gameId}|{v.Context}";
        // files added, removed or changed since: read again
        var stamp = $"{files.Count}|{files.Aggregate(0L, (sum, f) => unchecked(sum + File.GetLastWriteTimeUtc(f).Ticks))}";
        if (Cache.TryGetValue(id, out var hit) && hit.Stamp == stamp) return (hit.Entries, hit.NotLegal);
        var folders = Giveaways.Folders(root, gameId);
        int Rank(string f) => Math.Max(0, folders.FindIndex(d => f.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));

        var found = new Dictionary<string, List<(PKM Pk, string File)>>();
        var notLegal = new List<string>();
        foreach (var f in files.OrderBy(Rank).ThenBy(f => Path.GetFileName(f).Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (Giveaways.Load(f, v, out var why, eggs: true) is not { } pk) { notLegal.Add($"{Path.GetFileName(f)}: {why}"); continue; }
            var key = KeyOf(pk.Species, pk.Form, Gender(pk), pk.IsShiny) + (pk.IsEgg ? EggKey : ""); // an Egg is a kind of its own
            if (found.TryGetValue(key, out var have)) have.Add((pk, f));
            else found[key] = new() { (pk, f) };
        }
        var entries = found.SelectMany(kv => kv.Value
                .Select((x, i) => i == 0
                    ? Entry(kv.Key, x.Pk, "", kv.Value.Select(y => y.File).ToList())
                    : Entry($"{kv.Key}@{Path.GetFileName(x.File).Replace(',', ';')}", x.Pk, Source(x.Pk, folders[Rank(x.File)]), new[] { x.File }))
                .DistinctBy(e => e.Key)) // the same file in two folders
            .OrderBy(e => e.Species).ThenBy(e => e.Form).ThenBy(e => e.Gender).ThenBy(e => e.Shiny).ThenBy(e => e.Egg).ToList(); // stable: the kind's own entry first
        Cache[id] = (stamp, entries, notLegal);
        return (entries, notLegal);
    }

    private static CatalogEntry Entry(string key, PKM pk, string source, IReadOnlyList<string> files) =>
        new(key, pk.Species, pk.Form, Gender(pk), pk.IsShiny, pk.PersonalInfo.IsDualGender, Describe(pk, gender: true) + source, files);

    /// <summary>What tells a file from the others of its kind: " - SV Events, OT Paldea, Lv. 50".</summary>
    private static string Source(PKM pk, string folder)
    {
        var name = Path.GetFileName(folder);
        return $" - {name[(name.LastIndexOf(" - ", StringComparison.Ordinal) + 3)..]}, OT {pk.OriginalTrainerName}, Lv. {pk.CurrentLevel}";
    }

    /// <summary>The gender that tells two entries apart: only for species that come in both (2 = no gender to tell).</summary>
    private static byte Gender(PKM pk) => pk.PersonalInfo.IsDualGender ? (byte)Math.Min(pk.Gender, (byte)2) : (byte)2;

    /// <summary>"#0026 Raichu (Alolan) ♀ ★" - the form only when the species has more than one, the gender only when it has two.</summary>
    public static string Describe(PKM pk, bool gender, bool number = true)
    {
        var text = (number ? $"#{pk.Species:0000} " : "") + TradeEvolutionInfo.SpeciesName(pk.Species);
        var form = FormName(pk);
        if (form.Length > 0) text += $" ({form})";
        if (gender && pk.PersonalInfo.IsDualGender) text += pk.Gender switch { 0 => " ♂", 1 => " ♀", _ => "" };
        if (pk.IsEgg) text += " Egg";
        if (pk.IsShiny) text += " ★";
        return text;
    }

    private static string FormName(PKM pk)
    {
        try
        {
            var s = GameInfo.Strings;
            var forms = FormConverter.GetFormList(pk.Species, s.Types, s.forms, GameInfo.GenderSymbolUnicode, pk.Context);
            if (forms.Length <= 1) return "";
            if (pk.Form >= forms.Length) return $"form {pk.Form}";
            var name = forms[pk.Form];
            // the first form of most species is just "Normal" / the species' own name
            if (string.IsNullOrWhiteSpace(name) || name == "-" || (pk.Form == 0 && name is "Normal" or "Standard")) return "";
            return name;
        }
        catch { return pk.Form == 0 ? "" : $"form {pk.Form}"; }
    }

    /// <summary>
    /// The first legal file of each entry, in the entries' order (null entries skipped, with why in <paramref name="skipped"/>).
    /// </summary>
    public static List<Giveaway> Load(IEnumerable<CatalogEntry> entries, GameVersion v, Action<string>? skipped = null)
    {
        var list = new List<Giveaway>();
        foreach (var e in entries)
        {
            Giveaway? got = null;
            var why = "";
            foreach (var f in e.Files)
                if (Giveaways.Load(f, v, out why, eggs: e.Egg) is { } pk) { got = new Giveaway(pk, f); break; }
            if (got != null) list.Add(got);
            else skipped?.Invoke($"{e.Label}: {why}");
        }
        return list;
    }

    /// <summary>The chosen Pokémon (by key) that the folders have, in National Dex order; the keys they no longer have are left out.</summary>
    public static List<CatalogEntry> Chosen(List<CatalogEntry> catalog, IEnumerable<string> keys)
    {
        var want = keys.ToHashSet();
        return catalog.Where(e => want.Contains(e.Key)).ToList();
    }
}

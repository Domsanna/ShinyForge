using System.Collections.Concurrent;
using PKHeX.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// One kind of Pokémon a game's RoCs-PC folders hold: a species in one form and gender, shiny or not, and the files that have
/// it (best first: the Collection folder before the RNG &amp; Shiny one). Only the first of them that PKHeX calls legal is given.
/// </summary>
public sealed record CatalogEntry(string Key, ushort Species, byte Form, byte Gender, bool Shiny, bool DualGender, string Label, IReadOnlyList<string> Files)
{
    public override string ToString() => Label;
}

/// <summary>
/// The Pokémon a game's RoCs-PC folders hold, one entry per species, form, gender and shininess, in National Dex order: the list
/// the trade bot's "Chosen Pokémon" picks from, and the Pokédex trade's forms-and-genders list. The files are only read here
/// (fast); legality is checked when a plan is made.
/// </summary>
public static class GiveawayCatalog
{
    private static readonly ConcurrentDictionary<string, (int Files, List<CatalogEntry> Entries)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The key a chosen Pokémon is saved by.</summary>
    public static string KeyOf(ushort species, byte form, byte gender, bool shiny) => $"{species}-{form}-{gender}-{(shiny ? "s" : "n")}";

    public static List<CatalogEntry> For(string root, string gameId, GameVersion v)
    {
        var files = Giveaways.Files(root, gameId);
        var id = $"{root}|{gameId}|{v.Context}";
        if (Cache.TryGetValue(id, out var hit) && hit.Files == files.Count) return hit.Entries;
        var folders = Giveaways.Folders(root, gameId);
        int Rank(string f) => Math.Max(0, folders.FindIndex(d => f.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));

        var found = new Dictionary<string, (PKM Pk, List<string> Files)>();
        foreach (var f in files.OrderBy(Rank).ThenBy(f => Path.GetFileName(f).Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            PKM? pk;
            try { pk = EntityFormat.GetFromBytes(File.ReadAllBytes(f), v.Context); } catch { continue; }
            if (pk == null || pk.Species == 0 || pk.IsEgg || pk.Context != v.Context) continue;
            var key = KeyOf(pk.Species, pk.Form, Gender(pk), pk.IsShiny);
            if (found.TryGetValue(key, out var have)) have.Files.Add(f);
            else found[key] = (pk, new List<string> { f });
        }
        var entries = found.Select(kv => new CatalogEntry(kv.Key, kv.Value.Pk.Species, kv.Value.Pk.Form, Gender(kv.Value.Pk), kv.Value.Pk.IsShiny,
                                                           kv.Value.Pk.PersonalInfo.IsDualGender, Describe(kv.Value.Pk, gender: true), kv.Value.Files))
            .OrderBy(e => e.Species).ThenBy(e => e.Form).ThenBy(e => e.Gender).ThenBy(e => e.Shiny).ToList();
        Cache[id] = (files.Count, entries);
        return entries;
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
                if (Giveaways.Load(f, v, out why) is { } pk) { got = new Giveaway(pk, f); break; }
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

using System.Text;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.HomeSorter;

/// <summary>Where a missing Pokémon was found in one of the user's game saves.</summary>
public sealed record SaveHit(string Game, string Where, string What);

/// <summary>
/// The living dex spots no Pokémon in HOME could fill: their names, where they go, and which of the user's game saves
/// (the folders set on ShinyForge's game pages and the copied Checkpoint saves) hold one - so the user knows what to move
/// into HOME. A Pokémon moved into HOME lands in box 1, and the next run sorts it into its spot by itself.
/// </summary>
public static class HomeMissing
{
    /// <summary>"Minior (Red Core)", "Shiny Mew", "Pikachu ♀" - a living dex spot in words.</summary>
    public static string Name(DexEntry e, HomeSorterOptions o)
    {
        string species;
        try { species = SpeciesName.GetSpeciesName((ushort)e.NatId, (int)LanguageID.English); }
        catch { species = ""; }
        if (string.IsNullOrEmpty(species)) species = e.Species.Length > 0 ? Title(e.Species) : $"#{e.NatId}";
        var speciesWords = (e.Species.Length > 0 ? e.Species : e.Slug.Split('-')[0]).Split('-');
        var form = e.Slug.Split('-').Where(t => t.Length > 0 && !speciesWords.Contains(t) && t is not ("male" or "female" or "shiny")).ToList();
        var gender = e.GenderDifference ? e.Slug.EndsWith("-female") ? " ♀" : e.Slug.EndsWith("-male") ? " ♂" : "" : "";
        var shiny = e.Shiny ?? o.ShinyDex;
        return $"{(shiny ? "Shiny " : "")}{species}{(form.Count > 0 ? $" ({Title(string.Join(" ", form))})" : "")}{gender}";
    }

    private static string Title(string s) => string.Join(" ", s.Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>"box 12, row 3, column 4" - where the spot is in HOME.</summary>
    public static string SpotOf(int layoutIndex, HomeSorterOptions o) =>
        Slot.FromIndex((o.LivingDexStartBox - 1) * Slot.PerBox + layoutIndex).ToString();

    // ================================================================ game saves
    /// <summary>Every save ShinyForge knows of: each game page's folder and chosen save, and the copied Checkpoint saves.</summary>
    public static List<(string Game, SaveFile Save, string Path)> KnownSaves(Action<string>? progress = null)
    {
        var found = new List<(string Game, SaveFile Save, string Path)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string game, FoundSave s)
        {
            if (seen.Add(System.IO.Path.GetFullPath(s.Path))) found.Add((game, s.Save, s.Path));
        }
        foreach (var g in GameCatalog.All)
        {
            var gs = AppSettings.Current.Games.GetValueOrDefault(g.Id);
            // the game's own save folder (even for a game never opened in ShinyForge), its Checkpoint copies, the chosen game folder, the chosen save's folder
            var folders = new[] { GameSaveFolders.For(g), CheckpointService.GameFolder(g), gs?.GameFolder ?? "", System.IO.Path.GetDirectoryName(gs?.SaveFilePath ?? "") ?? "" }
                .Where(f => f.Length > 0 && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in folders)
            {
                progress?.Invoke($"Looking through your {g.Title} saves...");
                try { foreach (var s in SaveService.FindSaves(folder, g)) Add(g.Title, s); }
                catch (Exception e) { AppPaths.Log($"HOME sorter: saves in {folder}: {e.Message}"); }
            }
        }
        // Checkpoint copies older versions made (Documents\ShinyForge\Saves): any game, named by the save itself
        var copies = System.IO.Path.Combine(OsInfo.DocumentsDir, "ShinyForge", "Saves");
        if (Directory.Exists(copies))
        {
            progress?.Invoke("Looking through the copied Checkpoint saves...");
            try
            {
                foreach (var s in SaveService.FindSaves(copies, null))
                    Add(GameCatalog.All.FirstOrDefault(g => g.Versions.Contains(s.Save.Version))?.Title ?? s.Save.Version.ToString(), s);
            }
            catch (Exception e) { AppPaths.Log($"HOME sorter: saves in {copies}: {e.Message}"); }
        }
        return found;
    }

    /// <summary>
    /// Which saves hold a Pokémon that fills each missing spot (by layout index): the species, shiny-ness, gender difference,
    /// form and (if filtered) OT name must all fit.
    /// </summary>
    public static Dictionary<int, List<SaveHit>> SearchSaves(IReadOnlyList<(int Index, DexEntry Entry)> missing, HomeSorterOptions o,
                                                             List<(string Game, SaveFile Save, string Path)> saves)
    {
        var hits = missing.ToDictionary(m => m.Index, _ => new List<SaveHit>());
        var bySpecies = missing.GroupBy(m => m.Entry.NatId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var (game, sav, _) in saves)
        {
            IEnumerable<(string Where, PKM Pk)> all;
            try
            {
                all = SaveService.Party(sav).Select((p, i) => ($"party slot {i + 1}", p))
                    .Concat(SaveService.Boxes(sav).Select(b => ($"box {b.Box + 1}, slot {b.Slot + 1}", b.Pk))).ToList();
            }
            catch (Exception e) { AppPaths.Log($"HOME sorter: reading a {game} save: {e.Message}"); continue; }
            foreach (var (where, pk) in all)
            {
                if (!bySpecies.TryGetValue(pk.Species, out var wanted)) continue;
                foreach (var (index, e) in wanted)
                {
                    if (!Fits(e, pk, o)) continue;
                    var formName = FormName(pk);
                    hits[index].Add(new SaveHit(game, where, $"{SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English)}" +
                        $"{(formName.Length > 0 ? $" ({formName})" : "")}{(pk.IsShiny ? " ★" : "")} Lv.{pk.CurrentLevel}"));
                }
            }
        }
        return hits;
    }

    /// <summary>
    /// Does a Pokémon from a save (or a file) fill this living dex spot? Species, shiny-ness, gender difference, OT name (if
    /// filtered) and form must all fit. <paramref name="gmax"/>: a Gigantamax spot takes a Pokémon that can Gigantamax.
    /// </summary>
    public static bool Fits(DexEntry e, PKM pk, HomeSorterOptions o, bool gmax = false)
    {
        if (e.IsEmpty || e.NatId != pk.Species) return false;
        if (pk.IsShiny != (e.Shiny ?? o.ShinyDex)) return false;
        if (e.GenderDifference && (e.Slug.EndsWith("-female") && pk.Gender != 1 || e.Slug.EndsWith("-male") && pk.Gender != 0)) return false;
        var ot = Normalize(o.OtName);
        if (ot.Length > 0 && o.OtNameLanguage.Length > 0 && Normalize(pk.OriginalTrainerName) != ot) return false;
        // another form doesn't fill this spot (a Pikachu isn't a Kanto Cap Pikachu)
        return FormFits(e, pk, FormName(pk), gmax && pk is IGigantamax { CanGigantamax: true });
    }

    private static string FormName(PKM pk)
    {
        try
        {
            if (pk.Form == 0) return "";
            var names = FormConverter.GetFormList(pk.Species, GameInfo.Strings.types, GameInfo.Strings.forms, GameInfo.GenderSymbolASCII, pk.Context);
            return pk.Form < names.Length ? names[pk.Form] : $"form {pk.Form}";
        }
        catch { return ""; }
    }

    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["alolan"] = "alola", ["galarian"] = "galar", ["hisuian"] = "hisui", ["paldean"] = "paldea", ["gigantamax"] = "gmax",
    };

    /// <summary>Do the save Pokémon's form words cover the spot's (a spot without a form wants the first form)?</summary>
    private static bool FormFits(DexEntry e, PKM pk, string formName, bool gmax = false)
    {
        var speciesWords = (e.Species.Length > 0 ? e.Species : e.Slug.Split('-')[0]).Split('-');
        var want = e.Slug.Split('-').Select(t => Aliases.GetValueOrDefault(t, t))
            .Where(t => t.Length > 0 && !speciesWords.Contains(t) && t is not ("male" or "female" or "shiny")).ToHashSet();
        // G-Max isn't a form: only a Pokémon known to Gigantamax fills such a spot (and then the rest of the spot's form counts)
        if (want.Remove("gmax") && !gmax) return false;
        if (want.Count == 0) return pk.Form == 0;
        var have = formName.ToLowerInvariant().Split(new[] { ' ', '-', '(', ')', '\'' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => Aliases.GetValueOrDefault(t, t)).ToHashSet();
        return want.All(have.Contains);
    }

    private static string Normalize(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    /// <summary>
    /// Pokémon in HOME that would fill the spot if a setting didn't leave them out, and which setting: "from Pokémon GO",
    /// "excluded by its markings", "another OT".
    /// </summary>
    public static List<(int At, string Why)> LeftOut(DexEntry e, IReadOnlyDictionary<int, HomeMon?> home, HomeSorterOptions o)
    {
        // the same settings without the exclusions
        var relaxed = System.Text.Json.JsonSerializer.Deserialize<HomeSorterOptions>(System.Text.Json.JsonSerializer.Serialize(o))!;
        relaxed.ExcludeGo = false;
        relaxed.MarkRules = new MarkRule[6];
        relaxed.OtNameLanguage = "";
        var found = new List<(int, string)>();
        foreach (var (at, m) in home)
        {
            if (m == null || m.Unread || m.Dex != e.NatId) continue;
            var was = m.Excluded;
            m.Excluded = false;
            try { if (!HomeSortPlanner.Fits(e, m, relaxed)) continue; }
            finally { m.Excluded = was; }
            var why = o.ExcludeGo && m.FromGo ? "from Pokémon GO, which you exclude"
                : o.AnyMarkRule && o.IsExcluded(m) ? "excluded by its markings"
                : o.OtNameLanguage.Length > 0 && Normalize(o.OtName).Length > 0 && Normalize(m.OtName) != Normalize(o.OtName) ? $"OT {m.OtName}, not {o.OtName}"
                : null;
            if (why != null) found.Add((at, why));
        }
        return found;
    }

    // ================================================================ the report
    /// <summary>
    /// The text shown and written to "&lt;output&gt;-missing.txt": every open spot, where it is, and which saves hold one.
    /// </summary>
    public static string Report(IReadOnlyList<(int Index, DexEntry Entry)> missing, HomeSorterOptions o, bool searchedAllOfHome,
                                Dictionary<int, List<SaveHit>> hits, int savesChecked, IReadOnlyDictionary<int, HomeMon?>? home = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine(searchedAllOfHome
            ? $"{missing.Count} living dex spot(s) are still open: no Pokémon in HOME's boxes fits them with your settings."
            : $"{missing.Count} living dex spot(s) are still open (HOME's other boxes weren't searched for them).");
        // Pokémon that ARE in HOME but your settings leave out (GO, markings, another OT): say so, it's a setting away
        var leftOut = home == null ? new() : missing.ToDictionary(m => m.Index, m => LeftOut(m.Entry, home, o));
        var leftOutCount = leftOut.Count(kv => kv.Value.Count > 0);
        if (leftOutCount > 0)
            sb.AppendLine($"{leftOutCount} of them ARE in HOME, but your settings leave those Pokémon out (Pokémon GO, markings or another OT - see below). " +
                          "Change that setting if you want them used.");
        var inSaves = missing.Where(m => hits.GetValueOrDefault(m.Index) is { Count: > 0 }).ToList();
        if (savesChecked > 0)
            sb.AppendLine(inSaves.Count > 0
                ? $"{inSaves.Count} of them are in your game saves (see below): move them into Pokémon HOME and press Start again - they arrive in box 1 and are sorted into their spots automatically."
                : $"None of them are in the {savesChecked} game save(s) ShinyForge knows of.");
        sb.AppendLine("For the rest, check the saves of your other games, move them into Pokémon HOME (they arrive in box 1), then press Start again to have them sorted in automatically - or put them in their spots yourself.");
        sb.AppendLine();
        foreach (var (index, e) in missing)
        {
            sb.AppendLine($"• {Name(e, o)} - goes in {SpotOf(index, o)}");
            foreach (var group in leftOut.GetValueOrDefault(index, new()).GroupBy(x => x.Why))
                sb.AppendLine($"     in HOME but left out ({group.Key}): {string.Join(", ", group.Take(3).Select(x => Slot.FromIndex(x.At).ToString()))}" +
                              (group.Count() > 3 ? $" and {group.Count() - 3} more" : ""));
            var h = hits.GetValueOrDefault(index) ?? new();
            foreach (var hit in h.Take(3))
                sb.AppendLine($"     in your {hit.Game} save: {hit.What}, {hit.Where}");
            if (h.Count > 3) sb.AppendLine($"     ... and {h.Count - 3} more");
        }
        return sb.ToString();
    }
}

using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.HomeSorter;

namespace ShinyForge.Services.EventTrade;

/// <summary>One line of the details: "Types" - "Fire / Ice".</summary>
public sealed record DetailRow(string Label, string Value);

/// <summary>A heading and its lines.</summary>
public sealed record DetailSection(string Title, List<DetailRow> Rows);

/// <summary>
/// Everything about a received Pokémon that decides where it goes in Pokémon HOME - species and National Dex number, form,
/// gender, shiny, types, Gigantamax / Alpha, origin mark - plus its battle and trainer details, and the spot it fills in the
/// living dex set up in the HOME Box Sorter.
/// </summary>
public sealed class PokemonDetails
{
    /// <summary>"Shiny Vulpix (Alola)".</summary>
    public required string Title { get; init; }
    /// <summary>"#0037 · Ice · ♀ · Lv. 25" - the short line under the title.</summary>
    public required string Subtitle { get; init; }
    public required List<DetailSection> Sections { get; init; }
    /// <summary>Pokémon Automation's HOME sprite name for the picture ("vulpix-alola-shiny"), or null.</summary>
    public string? SpriteSlug { get; init; }

    private static readonly string[] Stats = { "HP", "Atk", "Def", "SpA", "SpD", "Spe" };

    /// <summary>The form's name ("Alola", "Red", "Gigantamax" isn't one), "" for a species' first form.</summary>
    public static string FormName(PKM pk)
    {
        try
        {
            if (pk.Form == 0) return "";
            var names = FormConverter.GetFormList(pk.Species, GameInfo.Strings.types, GameInfo.Strings.forms, GameInfo.GenderSymbolASCII, pk.Context);
            return pk.Form < names.Length && names[pk.Form].Length > 0 ? names[pk.Form] : $"Form {pk.Form}";
        }
        catch { return $"Form {pk.Form}"; }
    }

    private static string At(IReadOnlyList<string> list, int i, string fallback = "") => i >= 0 && i < list.Count && list[i].Length > 0 ? list[i] : fallback;

    private static string GenderText(PKM pk) => pk.Gender switch { 0 => "♂ Male", 1 => "♀ Female", _ => "Genderless" };

    /// <summary>
    /// The origin mark HOME shows on its summary (OriginMarks ids: "go", "galar", ...; "" = none) - games before
    /// Gen 6 and the Virtual Console have their own marks too.
    /// </summary>
    public static string OriginMark(PKM pk) => pk.Version switch
    {
        GameVersion.GO => "go",
        GameVersion.SW or GameVersion.SH => "galar",
        GameVersion.GP or GameVersion.GE => "lgpe",
        GameVersion.BD or GameVersion.SP => "bdsp",
        GameVersion.PLA => "la",
        GameVersion.SL or GameVersion.VL => "sv",
        GameVersion.ZA => "lza",
        GameVersion.SN or GameVersion.MN or GameVersion.US or GameVersion.UM => "alola",
        GameVersion.X or GameVersion.Y or GameVersion.OR or GameVersion.AS => "kalos",
        GameVersion.RD or GameVersion.GN or GameVersion.BU or GameVersion.YW or GameVersion.GD or GameVersion.SI or GameVersion.C => "gameboy",
        _ => pk.Generation == 3 ? "gba" : "",
    };

    public static PokemonDetails Of(PKM pk, HomeSorterOptions home)
    {
        var s = GameInfo.Strings;
        var species = ReceivedPokemon.SpeciesText(pk.Species);
        var form = FormName(pk);
        var pi = pk.PersonalInfo;
        var types = pi.Type1 == pi.Type2 ? At(s.types, pi.Type1) : $"{At(s.types, pi.Type1)} / {At(s.types, pi.Type2)}";
        var shiny = !pk.IsShiny ? "No" : pk.Format >= 8 && pk.ShinyXor == 0 ? "Yes - square sparkles" : "Yes - star sparkles";
        var gmax = pk is IGigantamax { CanGigantamax: true };
        var alpha = pk is IAlpha { IsAlpha: true };
        var mark = OriginMark(pk);

        var look = new List<DetailRow>
        {
            new("Species", $"{species}  (National Dex #{pk.Species:0000})"),
            new("Form", form.Length > 0 ? form : "Normal (first form)"),
            new("Gender", GenderText(pk)),
            new("Shiny", shiny),
            new("Types", types),
        };
        if (pk is ITeraType tera) look.Add(new("Tera Type", At(s.types, (int)tera.TeraType, "—")));
        if (pk is IGigantamax) look.Add(new("Gigantamax", gmax ? "Yes - can Gigantamax" : "No"));
        if (pk is IAlpha) look.Add(new("Alpha", alpha ? "Yes" : "No"));
        if (EvolvesInto(pk) is { } evo) look.Add(new("Evolves into", evo));
        if (pk.IsNicknamed) look.Add(new("Nickname", pk.Nickname));
        if (pk is IScaledSize size) look.Add(new("Size", size.HeightScalar == 0 ? "Smallest (XXXS)" : size.HeightScalar == 255 ? "Biggest (XXXL)" : $"Height {size.HeightScalar} of 255"));
        if (pk is IRibbonSetAffixed { AffixedRibbon: >= 0 } affixed)
            look.Add(new("Title (mark / ribbon)", ((RibbonIndex)affixed.AffixedRibbon).ToString()));

        var origin = new List<DetailRow>
        {
            new("Origin game", At(s.gamelist, (int)pk.Version, pk.Version.ToString())),
            new("Origin mark in HOME", mark.Length > 0 ? OriginMarks.Label(mark) : "None"),
            new("Event Pokémon", pk.FatefulEncounter ? "Yes (fateful encounter)" : "No"),
            new("Original Trainer", $"{pk.OriginalTrainerName} ({(pk.OriginalTrainerGender == 1 ? "♀" : "♂")})  ID {pk.DisplayTID}"),
            new("Language", ((LanguageID)pk.Language).ToString()),
            new("Met", $"{MetPlace(pk)}{(pk.MetLevel > 0 ? $", level {pk.MetLevel}" : "")}{(pk.MetDate is { } d ? $", {d:yyyy-MM-dd}" : "")}"),
            new("Ball", At(s.balllist, pk.Ball, "—")),
        };
        if (pk is IHomeTrack home1) origin.Add(new("Been in HOME", home1.HasTracker ? "Yes (has a HOME tracker)" : "No"));
        var legal = TryLegal(pk);
        if (legal != null) origin.Add(new("Legal (PKHeX check)", legal));

        var battle = new List<DetailRow>
        {
            new("Level", pk.CurrentLevel.ToString()),
            new("Nature", At(s.natures, (int)pk.Nature)),
            new("Ability", At(s.abilitylist, pk.Ability, "—")),
            new("Held item", pk.HeldItem > 0 ? At(s.itemlist, pk.HeldItem, $"item {pk.HeldItem}") : "None"),
            new("Moves", string.Join(", ", new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 }.Where(m => m > 0).Select(m => At(s.movelist, m)))),
            new("IVs", string.Join("  ", Stats.Select((n, i) => $"{n} {pk.GetIV(i)}"))),
            new("EVs", string.Join("  ", Stats.Select((n, i) => $"{n} {pk.GetEV(i)}"))),
        };

        var (placement, slug) = HomeSpot(pk, home, gmax, mark);
        var sections = new List<DetailSection>
        {
            new("Where it goes in Pokémon HOME", placement),
            new("What it is", look),
            new("Where it's from", origin),
            new("Battle", battle),
        };
        var title = $"{(pk.IsShiny ? "Shiny " : "")}{species}{(form.Length > 0 ? $" ({form})" : "")}";
        var sub = string.Join("  ·  ", new[]
        {
            $"#{pk.Species:0000}", types, pk.Gender switch { 0 => "♂", 1 => "♀", _ => "genderless" }, $"Lv. {pk.CurrentLevel}",
            gmax ? "Gigantamax" : "", alpha ? "Alpha" : "",
        }.Where(x => x.Length > 0));
        return new PokemonDetails { Title = title, Subtitle = sub, Sections = sections, SpriteSlug = slug };
    }

    /// <summary>
    /// The form a Tandemaus or Dunsparce will evolve into: fixed when it was caught, by its encryption constant - divisible by
    /// 100 (1 in 100) = Maushold Family of Three / three-segment Dudunsparce, otherwise Family of Four / two-segment.
    /// Null for every other species.
    /// </summary>
    public static string? EvolvesInto(PKM pk)
    {
        var (into, rareWord) = pk.Species switch
        {
            (ushort)Species.Tandemaus => (Species.Maushold, "Three"),
            (ushort)Species.Dunsparce => (Species.Dudunsparce, "Three"),
            _ => (Species.None, ""),
        };
        if (into == Species.None) return null;
        var rare = pk.EncryptionConstant % 100 == 0;
        string[] forms;
        try { forms = FormConverter.GetFormList((ushort)into, GameInfo.Strings.types, GameInfo.Strings.forms, GameInfo.GenderSymbolASCII, EntityContext.Gen9); }
        catch { forms = Array.Empty<string>(); }
        var rareForm = forms.FirstOrDefault(f => f.Contains(rareWord, StringComparison.OrdinalIgnoreCase));
        var usualForm = forms.FirstOrDefault(f => f.Length > 0 && f != rareForm);
        var name = ReceivedPokemon.SpeciesText((ushort)into);
        var fallback = into == Species.Maushold ? (rare ? "Family of Three" : "Family of Four") : (rare ? "Three-Segment" : "Two-Segment");
        var form = (rare ? rareForm : usualForm) ?? fallback;
        return $"{name} ({form})" + (rare ? " - the rare one (1 in 100)" : " - the usual one (the rare one is 1 in 100)") +
               ". Decided when it was caught; nothing changes it.";
    }

    private static string MetPlace(PKM pk)
    {
        try
        {
            var name = GameInfo.GetLocationName(false, pk.MetLocation, pk.Format, pk.Generation, pk.Version);
            return string.IsNullOrWhiteSpace(name) ? $"location {pk.MetLocation}" : name;
        }
        catch { return $"location {pk.MetLocation}"; }
    }

    private static string? TryLegal(PKM pk)
    {
        try
        {
            var la = new LegalityAnalysis(pk);
            return la.Valid ? "Yes" : "No - PKHeX finds problems (HOME may refuse it)";
        }
        catch { return null; }
    }

    /// <summary>
    /// Where the Pokémon goes: the spot in the living dex set up in the HOME Box Sorter (its style, starting box and shiny
    /// dex), plus the National Dex order and what makes it special (shiny, form, gender difference...). Also the sprite name.
    /// </summary>
    private static (List<DetailRow> Rows, string? Slug) HomeSpot(PKM pk, HomeSorterOptions o, bool gmax, string mark)
    {
        var rows = new List<DetailRow>();
        string? slug = null;
        var style = DexTemplates.Styles.FirstOrDefault(x => x.File == o.LivingDexStyle).Label ?? o.LivingDexStyle;
        List<DexEntry>? layout = null;
        try { if (DexTemplates.PathFor(o) is { } path && File.Exists(path)) layout = DexTemplates.Layout(DexTemplates.Load(path), o); }
        catch (Exception e) { AppPaths.Log("Received Pokémon: couldn't read the living dex style: " + e.Message); }

        if (layout != null)
        {
            // a Pokémon that can Gigantamax takes a G-Max spot first, if the style has one
            var spot = -1;
            if (gmax) spot = layout.FindIndex(e => e.Slug.Contains("gmax") && HomeMissing.Fits(e, pk, o, gmax: true));
            if (spot < 0) spot = layout.FindIndex(e => HomeMissing.Fits(e, pk, o));
            var markOk = o.OriginMarkFilter.Length == 0 || o.OriginMarkFilter == mark;
            if (spot >= 0 && markOk)
            {
                var e = layout[spot];
                rows.Add(new("Your living dex spot", $"{Where(Slot.FromIndex((o.LivingDexStartBox - 1) * Slot.PerBox + spot))}  -  the \"{HomeMissing.Name(e, o)}\" spot"));
                slug = SpriteFor(e.Slug, e.Shiny ?? o.ShinyDex, pk.Species);
            }
            else
            {
                var why = !markOk ? $"your living dex only takes Pokémon with the {OriginMarks.Label(o.OriginMarkFilter)} origin mark"
                        : pk.IsShiny && !o.ShinyDex ? "your living dex is set up for regular (non-shiny) Pokémon - turn on Shiny Dex in the HOME Box Sorter for a shiny spot"
                        : !pk.IsShiny && o.ShinyDex && !o.ShinyAfterRegular ? "your living dex is a shiny dex only"
                        : $"the \"{style}\" style has no spot for this form" + (o.OtName.Length > 0 && o.OtNameLanguage.Length > 0 ? " (or the OT name filter doesn't match)" : "");
                rows.Add(new("Your living dex spot", $"None - {why}. Keep it in a box outside the living dex (the reject boxes {o.RejectBoxStart}-{o.RejectBoxEnd})."));
            }
            rows.Add(new("Living dex set up as", $"{style}, from box {o.LivingDexStartBox}" +
                (o.ShinyDex ? o.ShinyAfterRegular ? ", then a shiny dex right after it" : ", shiny dex only" : "") +
                (o.OriginMarkFilter.Length > 0 ? $", {OriginMarks.Label(o.OriginMarkFilter)} only" : "") + " (HOME Box Sorter settings)"));
        }
        else
        {
            rows.Add(new("Your living dex spot", "Choose a living dex style in the HOME Box Sorter (it needs Pokémon Automation's Resources folder) to see the exact box and slot."));
        }

        // one spot per species, National Dex order, 30 per box - the plain way to sort, from the living dex's starting box
        var plain = Slot.FromIndex((o.LivingDexStartBox - 1) * Slot.PerBox + pk.Species - 1);
        rows.Add(new("National Dex order", $"#{pk.Species:0000} - with one spot per species (30 per box) from box {o.LivingDexStartBox}: {Where(plain)}"));

        var notes = new List<string>();
        if (pk.IsShiny) notes.Add("shiny - goes with your shiny Pokémon / shiny dex");
        if (pk.Form != 0) notes.Add($"a different form ({FormName(pk)}) - form dexes give it its own spot");
        if (HasGenderLook(pk)) notes.Add($"this species looks different as {(pk.Gender == 1 ? "a female" : "a male")} - gender dexes give each its own spot");
        if (gmax) notes.Add("can Gigantamax - G-Max dexes give it its own spot");
        if (alphaOf(pk)) notes.Add("Alpha");
        if (pk.FatefulEncounter) notes.Add("event Pokémon");
        if (mark == "go") notes.Add("from Pokémon GO - an origin-mark (GO) dex wants these");
        rows.Add(new("Sort notes", notes.Count > 0 ? Cap(string.Join("; ", notes)) + "." : "A regular Pokémon - its normal species spot."));
        slug ??= GuessSlug(pk);
        return (rows, slug);

        static bool alphaOf(PKM p) => p is IAlpha { IsAlpha: true };
    }

    /// <summary>The HOME sprite of a living dex spot (templates say "vulpix-alolan", the sprites "vulpix-alola-shiny"), or null.</summary>
    private static string? SpriteFor(string spot, bool shiny, ushort species)
    {
        var name = string.Join("-", spot.Split('-').Where(t => t is not ("shiny" or "")).Select(t => t switch
        {
            "alolan" => "alola", "galarian" => "galar", "hisuian" => "hisui", "paldean" => "paldea", "gigantamax" => "gmax", _ => t,
        })) + (shiny ? "-shiny" : "");
        return HomeVision.References.FormsOf(HomeVision.References.SpeciesSlug(species)).Contains(name) ? name : null;
    }

    private static string Where(Slot s) => $"Box {s.Box + 1}, row {s.Row + 1}, column {s.Col + 1}";

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Species whose males and females look different in HOME (Pikachu, Hippowdon...).</summary>
    private static bool HasGenderLook(PKM pk)
    {
        if (pk.Gender > 1) return false;
        var slug = HomeVision.References.SpeciesSlug(pk.Species);
        return slug.Length > 0 && HomeVision.References.FormsOf(slug).Any(f => f.EndsWith("-female") || f.Contains("-female-"));
    }

    /// <summary>The HOME sprite for a Pokémon no living dex spot named: the species (and gender look / shiny) sprite.</summary>
    internal static string? GuessSlug(PKM pk)
    {
        var species = HomeVision.References.SpeciesSlug(pk.Species);
        if (species.Length == 0) return null;
        var all = HomeVision.References.FormsOf(species);
        var shiny = pk.IsShiny ? "-shiny" : "";
        var gender = pk.Gender == 1 ? "-female" : pk.Gender == 0 ? "-male" : "";
        var words = FormName(pk).ToLowerInvariant().Split(new[] { ' ', '-', '(', ')', '\'' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w switch { "alolan" => "alola", "galarian" => "galar", "hisuian" => "hisui", "paldean" => "paldea", _ => w }).ToList();
        if (words.Count > 0 && all.FirstOrDefault(f => f.EndsWith(shiny == "" ? "" : "-shiny") && (shiny.Length > 0 || !f.EndsWith("-shiny"))
                                                        && words.All(w => f.Split('-').Contains(w))) is { } byForm)
            return byForm;
        foreach (var c in new[] { species + gender + shiny, species + shiny, species })
            if (all.Contains(c)) return c;
        return null;
    }
}

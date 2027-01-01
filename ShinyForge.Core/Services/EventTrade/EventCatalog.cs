using PKHeX.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// Where an event was handed out, judged by the languages its card can be received in. Switch-era cards (Gen 7 Let's Go and
/// newer) carry one OT/nickname table per language and leave the others empty for region-only events (e.g. a Korean-only
/// card only has KOR); older cards name one language, or 0 = "any language" (a worldwide card).
/// </summary>
public enum EventRegion { Japan, International, Europe, Korea, China }

public static class EventRegions
{
    public static readonly EventRegion[] All = Enum.GetValues<EventRegion>();

    /// <summary>The game languages (PKHeX LanguageID numbers) that belong to a region.</summary>
    public static int[] Languages(EventRegion r) => r switch
    {
        EventRegion.Japan => new[] { (int)LanguageID.Japanese },
        EventRegion.International => new[] { (int)LanguageID.English },
        EventRegion.Europe => new[] { (int)LanguageID.French, (int)LanguageID.Italian, (int)LanguageID.German, (int)LanguageID.Spanish },
        EventRegion.Korea => new[] { (int)LanguageID.Korean },
        _ => new[] { (int)LanguageID.ChineseS, (int)LanguageID.ChineseT },
    };

    public static string Label(EventRegion r) => r switch
    {
        EventRegion.Japan => "Japanese",
        EventRegion.International => "American / International (English)",
        EventRegion.Europe => "European (French, German, Italian, Spanish)",
        EventRegion.Korea => "Korean",
        _ => "Chinese",
    };

    public static string Short(EventRegion r) => r switch
    {
        EventRegion.Japan => "JPN", EventRegion.International => "ENG", EventRegion.Europe => "EUR", EventRegion.Korea => "KOR", _ => "CHN",
    };

    /// <summary>Every real game language (6 is unused by the games).</summary>
    public static readonly int[] AllLanguages = { 1, 2, 3, 4, 5, 7, 8, 9, 10 };
}

/// <summary>One Pokémon event card from PKHeX's built-in Mystery Gift database.</summary>
public sealed class EventEntry
{
    internal EventEntry(MysteryGift gift, int[] languages)
    {
        Gift = gift;
        Languages = languages;
        Regions = EventRegions.All.Where(r => EventRegions.Languages(r).Any(languages.Contains)).ToArray();
    }

    public MysteryGift Gift { get; }
    /// <summary>The languages the card can be received in (PKHeX LanguageID numbers).</summary>
    public int[] Languages { get; }
    public EventRegion[] Regions { get; }
    public int CardID => Gift.CardID;
    public string Title => Gift.CardTitle;
    public ushort Species => Gift.Species;
    public byte Form => Gift.Form;
    public bool Shiny => Gift.IsShiny;
    public string Format => Gift.Extension.ToUpperInvariant();
    public string SpeciesName => (uint)Species < GameInfo.Strings.Species.Count ? GameInfo.Strings.Species[Species] : $"#{Species}";
    /// <summary>"Flabébé (Yellow)" - the form's name when the species has several, so the colour/form cards aren't look-alikes.</summary>
    public string FullName
    {
        get
        {
            try
            {
                var s = GameInfo.Strings;
                var forms = FormConverter.GetFormList(Species, s.types, s.forms, GameInfo.GenderSymbolASCII, Gift.Context);
                return forms.Length > 1 && Form < forms.Length && forms[Form].Length > 0 ? $"{SpeciesName} ({forms[Form]})" : SpeciesName;
            }
            catch { return SpeciesName; }
        }
    }

    /// <summary>A name that stays the same between ShinyForge versions (saved in the settings).</summary>
    public string Key => $"{Gift.Extension}-{CardID}-{Species}-{Form}-{(Shiny ? 1 : 0)}-{Gift.Level}";
    /// <summary>
    /// Handed out in every region (Japan, the Americas / English, Europe, Korea, China) - also when a card misses one language of
    /// a region, e.g. one of the four European ones. A worldwide event belongs to every region's filter.
    /// </summary>
    public bool Worldwide => Regions.Length == EventRegions.All.Length;
    public string RegionText => Worldwide ? "Worldwide" : string.Join("/", Regions.Select(EventRegions.Short));
    public override string ToString() => $"#{CardID:0000} {Title} - {FullName}{(Shiny ? " ★" : "")} (Lv. {Gift.Level}, {RegionText})";
}

/// <summary>What the user wants to give out (the trade bot window's choices).</summary>
public sealed class EventFilter
{
    /// <summary>
    /// The regions to give out: their own distributions (cards handed out in one of them) plus every worldwide event - never
    /// events only other regions had. Empty = every region.
    /// </summary>
    public HashSet<EventRegion> Regions { get; set; } = new();
    public string Search { get; set; } = "";
    public bool ShinyOnly { get; set; }
}

/// <summary>
/// The event catalogue: every Pokémon (not item) card in PKHeX's Mystery Gift database, per game, filtered by region and
/// search, and turned into legal Pokémon for trading. Nothing is typed in by hand - new PKHeX versions bring new events.
/// </summary>
public static class EventCatalog
{
    private static Lazy<IReadOnlyList<EventEntry>> _allEntries = new(Load);

    /// <summary>Every event Pokémon card PKHeX knows (Gen 4 and newer), duplicates removed.</summary>
    public static IReadOnlyList<EventEntry> All => _allEntries.Value;

    /// <summary>Builds the list again at its next use (the event files folder was updated).</summary>
    public static void Reset()
    {
        _allEntries = new Lazy<IReadOnlyList<EventEntry>>(Load);
        lock (Receivable) Receivable.Clear();
    }

    private static IReadOnlyList<EventEntry> Load()
    {
        // PKHeX's own database first, then the cards from the event files folder (same cards are dropped below)
        EventFiles.EnsureLoaded();
        IEnumerable<MysteryGift> cards = EncounterEvent.MGDB_G4.Cast<MysteryGift>()
            .Concat(EncounterEvent.MGDB_G5).Concat(EncounterEvent.MGDB_G6).Concat(EncounterEvent.MGDB_G7).Concat(EncounterEvent.MGDB_G7GG)
            .Concat(EncounterEvent.MGDB_G8).Concat(EncounterEvent.MGDB_G8A).Concat(EncounterEvent.MGDB_G8B)
            .Concat(EncounterEvent.MGDB_G9).Concat(EncounterEvent.MGDB_G9A);
        var seen = new HashSet<string>();
        var builtIn = new HashSet<string>();
        var list = new List<EventEntry>();
        foreach (var g in cards)
        {
            if (!g.IsEntity || g.Species == 0) continue;
            var e = new EventEntry(g, LanguagesOf(g));
            builtIn.Add(e.Key + "|" + e.Title);
            if (e.Languages.Length > 0 && seen.Add(e.Key + "|" + string.Join(",", e.Languages) + "|" + e.Title)) list.Add(e);
        }
        // a folder card PKHeX already has is left out: PKHeX's copy keeps the language lock some downloaded files lack
        // (e.g. Gen 5 .wc5full cards of Japan-only events read as "any language")
        foreach (var g in EventFiles.All())
        {
            if (!g.IsEntity || g.Species == 0) continue;
            var e = new EventEntry(g, LanguagesOf(g));
            if (e.Languages.Length > 0 && !builtIn.Contains(e.Key + "|" + e.Title) && seen.Add(e.Key + "|" + string.Join(",", e.Languages) + "|" + e.Title)) list.Add(e);
        }
        return list;
    }

    /// <summary>The languages a card can be received in.</summary>
    internal static int[] LanguagesOf(MysteryGift g)
    {
        switch (g)
        {
            // Let's Go and every newer Switch game: one OT/nickname entry per language
            case WC9 c: return EventRegions.AllLanguages.Where(c.CanHaveLanguage).ToArray();
            case WA9 c: return EventRegions.AllLanguages.Where(c.CanHaveLanguage).ToArray();
            case WA8 c: return EventRegions.AllLanguages.Where(c.CanHaveLanguage).ToArray();
            case WB8 c: return EventRegions.AllLanguages.Where(c.CanHaveLanguage).ToArray();
            case WC8 c: return EventRegions.AllLanguages.Where(c.CanHaveLanguage).ToArray();
            case WB7 c: return EventRegions.AllLanguages.Where(c.CanHaveLanguage).ToArray();
            case WC7 w7: return One(w7.RestrictLanguage != 0 ? w7.RestrictLanguage : w7.Language);
            case WC6 w6: return One(w6.RestrictLanguage != 0 ? w6.RestrictLanguage : w6.Language);
            case PGF p5: return One(p5.RestrictLanguage != 0 ? p5.RestrictLanguage : p5.Language);
            case PCD p4: return One(p4.Gift.PK.Language);
            default: return EventRegions.AllLanguages;
        }

        static int[] One(int lang) => lang == 0 ? EventRegions.AllLanguages : EventRegions.AllLanguages.Contains(lang) ? new[] { lang } : EventRegions.AllLanguages;
    }

    /// <summary>The database whose cards are received IN a game (its own events - the ones it can trade as they came).</summary>
    public static bool IsNativeFormat(MysteryGift g, GameVersion v) => g switch
    {
        WC9 => v is GameVersion.SL or GameVersion.VL,
        WA9 => v is GameVersion.ZA,
        WA8 => v is GameVersion.PLA,
        WB8 => v is GameVersion.BD or GameVersion.SP,
        WC8 => v is GameVersion.SW or GameVersion.SH,
        WB7 => v is GameVersion.GP or GameVersion.GE,
        WC7 => v is GameVersion.SN or GameVersion.MN or GameVersion.US or GameVersion.UM,
        WC6 => v is GameVersion.X or GameVersion.Y or GameVersion.OR or GameVersion.AS,
        PGF => v is GameVersion.B or GameVersion.W or GameVersion.B2 or GameVersion.W2,
        PCD => v is GameVersion.D or GameVersion.P or GameVersion.Pt or GameVersion.HG or GameVersion.SS,
        _ => false,
    };

    private static readonly Dictionary<(string, GameVersion), bool> Receivable = new();

    /// <summary>
    /// Can this game receive the card? Version-specific cards are only for their version - e.g. the Shiny Koraidon card is
    /// received in Violet and the Shiny Miraidon card in Scarlet (PKHeX's RestrictVersion), so a Violet bot never offers
    /// the Scarlet-only one.
    /// </summary>
    public static bool CanBeReceivedBy(EventEntry e, GameVersion v)
    {
        if (!IsNativeFormat(e.Gift, v)) return false;
        var key = (e.Key + "|" + e.Title, v);
        lock (Receivable)
            if (Receivable.TryGetValue(key, out var known)) return known;
        bool ok;
        try
        {
            var blank = EntityBlank.GetBlank(new SimpleTrainerInfo(v));
            blank.Version = v;
            // every card type has its own CanBeReceivedByVersion (RestrictVersion / OriginGame rules)
            var check = e.Gift.GetType().GetMethod("CanBeReceivedByVersion", new[] { typeof(PKM) });
            ok = check == null || (bool)check.Invoke(e.Gift, new object[] { blank })!;
        }
        catch { ok = false; }
        lock (Receivable) Receivable[key] = ok;
        return ok;
    }

    /// <summary>The events a game can give out, filtered.</summary>
    public static IReadOnlyList<EventEntry> For(GameVersion v, EventFilter f)
    {
        var search = f.Search.Trim();
        return All.Where(e => CanBeReceivedBy(e, v) && Matches(e, f)
                              && (search.Length == 0 || e.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                                  || e.SpeciesName.Contains(search, StringComparison.OrdinalIgnoreCase)
                                  || e.CardID.ToString() == search))
                  .OrderBy(e => e.CardID).ThenBy(e => e.Species).ToList();
    }

    /// <summary>
    /// Region and shiny filters (no game check). A ticked region shows that region's distributions and the worldwide ones:
    /// ticking American / International shows the English-language cards (a JPN/ENG card too - it was handed out there) and
    /// every worldwide card, never a Japan-only, Korea-only or Europe-only one.
    /// </summary>
    public static bool Matches(EventEntry e, EventFilter f)
    {
        if (f.ShinyOnly && !e.Shiny) return false;
        if (f.Regions.Count == 0 || e.Worldwide) return true;   // a worldwide event was given out in every region
        return e.Regions.Any(f.Regions.Contains);
    }

    /// <summary>
    /// The language a traded copy gets: the first of the card's languages inside the chosen regions (English first, then
    /// Japanese, ...), else the card's first language.
    /// </summary>
    public static int LanguageFor(EventEntry e, EventFilter f)
    {
        var order = new[] { 2, 1, 3, 5, 4, 7, 8, 9, 10 };
        var wanted = f.Regions.Count == 0 ? order : order.Where(l => f.Regions.Any(r => EventRegions.Languages(r).Contains(l))).ToArray();
        foreach (var l in wanted) if (e.Languages.Contains(l)) return l;
        return e.Languages[0];
    }

    /// <summary>
    /// The Pokémon for one trade: generated from the card for <paramref name="trainer"/> (the bot's own trainer - cards
    /// without a fixed OT get it) in <paramref name="language"/>, then checked by PKHeX's legality analysis. Returns null
    /// with the reason when PKHeX says it isn't legal - such a Pokémon is never offered.
    /// </summary>
    public static PKM? Generate(EventEntry e, GameVersion v, ITrainerInfo trainer, int language, out string problem)
    {
        problem = "";
        if (!CanBeReceivedBy(e, v)) { problem = $"{e.Title} can't be received in Pokémon {v}."; return null; }
        try
        {
            var tr = new SimpleTrainerInfo(v)
            {
                OT = trainer.OT, TID16 = trainer.TID16, SID16 = trainer.SID16, Gender = trainer.Gender, Language = language,
            };
            var pk = e.Gift.ConvertToPKM(tr);
            if (pk.Language != language && e.Languages.Contains(language) && e.Gift.Generation < 7) pk.Language = language;
            var la = Legal(pk);
            if (!la.Valid)
            {
                // the usual fix-ups for gifts PKHeX makes for a save rather than for a trade
                var fixedPk = Repair(pk, e, tr);
                var la2 = Legal(fixedPk);
                if (la2.Valid) return fixedPk;
                problem = Reason(la2);
                return null;
            }
            return pk;
        }
        catch (Exception ex) { problem = ex.Message; return null; }
    }

    private static LegalityAnalysis Legal(PKM pk) { pk.RefreshChecksum(); return new LegalityAnalysis(pk); }

    private static string Reason(LegalityAnalysis la) =>
        string.Join("; ", la.Report().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(3));

    /// <summary>
    /// Fix-ups for what PKHeX's gift generator leaves for a save to do: HOME gifts get their HOME tracker, a Pokémon with
    /// the bot's own OT is handled by its OT, and relearn moves a card never had are cleared.
    /// </summary>
    private static PKM Repair(PKM pk, EventEntry e, ITrainerInfo tr)
    {
        var p = pk.Clone();
        if (p is IHomeTrack home && home.Tracker == 0) home.Tracker = (ulong)Random.Shared.NextInt64(1, long.MaxValue);        if (p.CurrentHandler != 0 && p.OriginalTrainerName == tr.OT) p.CurrentHandler = 0;
        else if (p.CurrentHandler == 0 && p.Format >= 8 && e.Gift.GetType().GetProperty("IsHOMEGift")?.GetValue(e.Gift) is true)
        {
            p.CurrentHandler = 1;
            p.HandlingTrainerName = tr.OT;
            p.HandlingTrainerGender = tr.Gender;
        }
        var la = new LegalityAnalysis(p);
        if (!la.Valid && la.Report().Contains("Relearn", StringComparison.OrdinalIgnoreCase))
            p.SetRelearnMoves(la);
        p.RefreshChecksum();
        return p;
    }
}

using System.Text;
using PKHeX.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// Everything PKHeX knows about one Pokémon, for the Pokémon inspector: the legality verdict (authentic or not, and why),
/// species and form (with what the form means - Antique or Phony Sinistea, Alcremie's cream and sweet, Pumpkaboo's size,
/// Minior's core...), size, battle details, origin and trainer, ID numbers, ribbons and marks, and memories.
/// </summary>
public static class PokemonReport
{
    private static readonly string[] Stats = { "HP", "Atk", "Def", "SpA", "SpD", "Spe" };

    /// <summary>Alcremie's sweet (its form argument), in the game's order.</summary>
    private static readonly string[] Sweets = { "Strawberry Sweet", "Berry Sweet", "Love Sweet", "Star Sweet", "Clover Sweet", "Flower Sweet", "Ribbon Sweet" };

    public static PokemonDetails Of(PKM pk)
    {
        var s = GameInfo.Strings;
        var species = ReceivedPokemon.SpeciesText(pk.Species);
        var form = FormLabel(pk);
        var pi = pk.PersonalInfo;
        var types = pi.Type1 == pi.Type2 ? At(s.types, pi.Type1) : $"{At(s.types, pi.Type1)} / {At(s.types, pi.Type2)}";
        LegalityAnalysis? la = null;
        try { la = new LegalityAnalysis(pk); } catch (Exception e) { ShinyForge.Core.AppPaths.Log("Pokémon inspector: legality check failed: " + e.Message); }

        var sections = new List<DetailSection>
        {
            new("Authentic? (PKHeX legality check)", Verdict(pk, la)),
            new("What it is", Look(pk, species, form, types)),
        };
        if (Size(pk) is { Count: > 0 } size) sections.Add(new("Size", size));
        sections.Add(new("Battle", Battle(pk)));
        sections.Add(new("Origin and trainer", Origin(pk)));
        sections.Add(new("ID numbers", Ids(pk)));
        sections.Add(new("Ribbons and marks", Ribbons(pk)));
        if (Memories(pk) is { Count: > 0 } mem) sections.Add(new("Memories", mem));

        var title = $"{(pk.IsShiny ? "Shiny " : "")}{species}{(form.Length > 0 ? $" ({form})" : "")}" + (pk.IsEgg ? " Egg" : "");
        var sub = string.Join("  ·  ", new[]
        {
            $"#{pk.Species:0000}", types, pk.Gender switch { 0 => "♂", 1 => "♀", _ => "genderless" }, $"Lv. {pk.CurrentLevel}",
            la == null ? "" : la.Valid ? "Legal" : "NOT legal",
        }.Where(x => x.Length > 0));
        return new PokemonDetails { Title = title, Subtitle = sub, Sections = sections, SpriteSlug = PokemonDetails.GuessSlug(pk) };
    }

    /// <summary>Whether PKHeX calls it legal (null = the check couldn't run).</summary>
    public static bool? Legal(PKM pk)
    {
        try { return new LegalityAnalysis(pk).Valid; } catch { return null; }
    }

    /// <summary>The report as plain text (saved next to the inspected file).</summary>
    public static string Text(PokemonDetails d)
    {
        var sb = new StringBuilder();
        sb.AppendLine(d.Title).AppendLine(d.Subtitle).AppendLine();
        foreach (var section in d.Sections)
        {
            sb.AppendLine("== " + section.Title);
            foreach (var r in section.Rows) sb.AppendLine($"{r.Label}: {r.Value}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>The form's name, the first form's too ("Phony", "Vanilla Cream", "Medium") - "" for species without forms.</summary>
    public static string FormLabel(PKM pk)
    {
        try
        {
            var names = FormConverter.GetFormList(pk.Species, GameInfo.Strings.types, GameInfo.Strings.forms, GameInfo.GenderSymbolASCII, pk.Context);
            if (names.Length <= 1) return pk.Form == 0 ? "" : $"Form {pk.Form}";
            return pk.Form < names.Length && names[pk.Form].Length > 0 ? names[pk.Form] : $"Form {pk.Form}";
        }
        catch { return pk.Form == 0 ? "" : $"Form {pk.Form}"; }
    }

    /// <summary>What a form means for the species that people ask about (authentic teacups, sweets, sizes, cores...), or null.</summary>
    public static string? FormMeaning(PKM pk)
    {
        var sp = (Species)pk.Species;
        switch (sp)
        {
            case Species.Sinistea or Species.Polteageist:
                return pk.Form == 1
                    ? "Antique (authentic) form - the rare one, with a mark of authenticity on the base of its teacup. Sinistea needs a Chipped Pot to evolve."
                    : "Phony form - the usual one (a fake, no mark of authenticity). Sinistea needs a Cracked Pot to evolve.";
            case Species.Poltchageist or Species.Sinistcha:
                return pk.Form == 1
                    ? "Artisan / Masterpiece form - the rare one (a real, valuable tea bowl with a stamp). Poltchageist needs a Masterpiece Teacup to evolve."
                    : "Counterfeit / Unremarkable form - the usual one (a fake tea bowl, no stamp). Poltchageist needs an Unremarkable Teacup to evolve.";
            case Species.Alcremie:
                var sweet = pk is IFormArgument fa && fa.FormArgument < Sweets.Length ? Sweets[fa.FormArgument] : pk is IFormArgument f2 ? $"sweet {f2.FormArgument} (not a real one)" : "unknown";
                return $"Cream: {FormLabel(pk)}  ·  Sweet: {sweet}" + (pk is IGigantamax { CanGigantamax: true } ? "  ·  can Gigantamax" : "");
            case Species.Milcery:
                return "Milcery has no cream or sweet yet - they're chosen when it evolves (the sweet it holds, how and when you spin).";
            case Species.Pumpkaboo or Species.Gourgeist:
                return $"Size form: {FormLabel(pk)} - its own form, separate from the height and weight below (Small, Medium, Large or Jumbo/Super size).";
            case Species.Minior:
                return pk.Form >= 7
                    ? $"Core colour: {FormLabel(pk)[2..]} - the colour you see once its meteor shell breaks in battle."
                    : $"Meteor form ({FormLabel(pk)}) - only seen in battle; a stored Minior is normally its core colour.";
            case Species.Vivillon or Species.Scatterbug or Species.Spewpa:
                return $"Wing pattern: {FormLabel(pk)}" + (sp != Species.Vivillon ? " (the pattern it will have as Vivillon)" : "") + ".";
            case Species.Spinda:
                return "Its spot pattern comes from its PID - every Spinda's spots are different.";
            case Species.Toxtricity:
                return $"{FormLabel(pk)} form - decided by its nature when Toxel evolved.";
            case Species.Tandemaus or Species.Dunsparce:
                return PokemonDetails.EvolvesInto(pk);
            case Species.Maushold or Species.Dudunsparce:
                return $"{FormLabel(pk)} - set by its encryption constant when it was caught (the rare one is 1 in 100).";
        }
        return null;
    }

    private static List<DetailRow> Verdict(PKM pk, LegalityAnalysis? la)
    {
        var rows = new List<DetailRow>();
        if (!pk.ChecksumValid) rows.Add(new("Checksum", "✖ Wrong - the data was changed without fixing its checksum (a game would show it as a Bad Egg)."));
        if (la == null) { rows.Add(new("Verdict", "PKHeX couldn't check this Pokémon.")); return rows; }
        var invalid = la.Results.Where(r => r.Judgement == Severity.Invalid).ToList();
        var fishy = la.Results.Where(r => r.Judgement == Severity.Fishy).ToList();
        rows.Add(new("Verdict", la.Valid
            ? "✔ LEGAL - nothing PKHeX checks is wrong. As far as PKHeX can tell it's authentic: it could have come from the game like this."
            : $"✖ NOT LEGAL - PKHeX finds {invalid.Count} problem(s). It can't have come from the games like this: it was made or edited (hacked), or damaged."));
        if (!la.Valid)
        {
            var lines = la.Report().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                          .Where(l => !l.StartsWith("===")).ToList();
            for (var i = 0; i < lines.Count; i++) rows.Add(new(i == 0 ? "Why" : "", lines[i]));
        }
        if (fishy.Count > 0) rows.Add(new("Suspicious", $"{fishy.Count} thing(s) PKHeX calls fishy (possible, but unusual) - see the full PKHeX report in the saved text file."));
        try
        {
            if (la.EncounterMatch is { } enc && la.Valid)
            {
                var name = LegalityFormatting.GetEncounterName(enc, GameInfo.Strings.specieslist);
                var where = LegalityFormatting.GetEncounterLocation(enc);
                rows.Add(new("Matching encounter", string.IsNullOrWhiteSpace(where) ? name : $"{name} - {where}"));
            }
        }
        catch { /* just no encounter line */ }
        rows.Add(new("Good to know", "A legal result means nothing impossible was found. A perfectly made copy (for example one generated in PKHeX for a real event) also passes - no tool can prove where a legal Pokémon came from."));
        return rows;
    }

    private static List<DetailRow> Look(PKM pk, string species, string form, string types)
    {
        var s = GameInfo.Strings;
        var shiny = !pk.IsShiny ? "No" : pk.Format >= 8 && pk.ShinyXor == 0 ? "Yes - square sparkles ■" : "Yes - star sparkles ★";
        var rows = new List<DetailRow>
        {
            new("Species", $"{species}  (National Dex #{pk.Species:0000})"),
            new("Form", form.Length > 0 ? $"{form}  (form {pk.Form})" : "Normal (this species has one form)"),
        };
        if (FormMeaning(pk) is { } meaning) rows.Add(new("What the form means", meaning));
        rows.Add(new("Gender", pk.Gender switch { 0 => "♂ Male", 1 => "♀ Female", _ => "Genderless" }));
        rows.Add(new("Shiny", shiny));
        rows.Add(new("Types", types));
        if (pk is ITeraType tera)
        {
            var orig = At(s.types, (int)tera.TeraTypeOriginal, tera.TeraTypeOriginal.ToString());
            var now = At(s.types, (int)tera.TeraType, tera.TeraType.ToString());
            rows.Add(new("Tera Type", orig == now ? now : $"{now} (changed from {orig})"));
        }
        if (pk is IGigantamax g) rows.Add(new("Gigantamax", g.CanGigantamax ? "Yes - can Gigantamax" : "No"));
        if (pk is IDynamaxLevel dl) rows.Add(new("Dynamax Level", dl.DynamaxLevel.ToString()));
        if (pk is IAlpha a) rows.Add(new("Alpha", a.IsAlpha ? "Yes" : "No"));
        if (pk is INoble { IsNoble: true }) rows.Add(new("Noble", "Yes"));
        rows.Add(new("Nickname", pk.IsNicknamed ? pk.Nickname : $"None ({pk.Nickname})"));
        if (pk.IsEgg) rows.Add(new("Egg", "Yes - still an Egg"));
        return rows;
    }

    private static List<DetailRow> Size(PKM pk)
    {
        var rows = new List<DetailRow>();
        if (pk is IScaledSize sz)
        {
            rows.Add(new("Height", $"{SizeWord(sz.HeightScalar)}  (height value {sz.HeightScalar} of 255)"));
            rows.Add(new("Weight", $"{SizeWord(sz.WeightScalar)}  (weight value {sz.WeightScalar} of 255)"));
            var (h, w) = Absolute(pk, sz);
            var avg = pk.PersonalInfo is IPersonalMisc pm ? $"{pm.Height / 100.0:0.00} m, {pm.Weight / 10.0:0.0} kg" : "?";
            if (h > 0) rows.Add(new("Height and weight", $"{h:0.00} m, {w:0.0} kg (the species' average: {avg})"));
        }
        if (pk is IScaledSize3 s3)
        {
            var mark = s3.Scale == 0 ? " - the smallest there is (Mini Mark size; \"teeny\" in Scarlet/Violet)"
                     : s3.Scale == 255 ? " - the biggest there is (Jumbo Mark size; \"jumbo\" in Scarlet/Violet)" : "";
            rows.Add(new("Scale (how big it looks)", $"{s3.Scale} of 255{mark}"));
        }
        return rows;
    }

    /// <summary>"XXS (very small)" from a 0-255 size value, the same bands as the games and PKHeX.</summary>
    public static string SizeWord(byte scalar) => PokeSizeDetailedUtil.GetSizeRating(scalar) switch
    {
        PokeSizeDetailed.XXXS => "XXXS - the smallest (0)",
        PokeSizeDetailed.XXS => "XXS - very small",
        PokeSizeDetailed.XS => "XS - small",
        PokeSizeDetailed.S => "S - a bit small",
        PokeSizeDetailed.M => "Average",
        PokeSizeDetailed.L => "L - a bit big",
        PokeSizeDetailed.XL => "XL - big",
        PokeSizeDetailed.XXL => "XXL - very big",
        PokeSizeDetailed.XXXL => "XXXL - the biggest (255)",
        var x => x.ToString(),
    };

    private static (double H, double W) Absolute(PKM pk, IScaledSize sz)
    {
        try
        {
            if (pk is IScaledSizeAbsolute abs && abs.HeightAbsolute > 0) return (abs.HeightAbsolute / 100.0, abs.WeightAbsolute / 10.0);
            if (pk.PersonalInfo is IPersonalMisc pm)
                return (PA8.GetHeightAbsolute(pm, sz.HeightScalar) / 100.0, PA8.GetWeightAbsolute(pm, sz.HeightScalar, sz.WeightScalar) / 10.0);
        }
        catch { }
        return (0, 0);
    }

    private static List<DetailRow> Battle(PKM pk)
    {
        var s = GameInfo.Strings;
        var rows = new List<DetailRow> { new("Level", pk.CurrentLevel.ToString()) };
        var nature = At(s.natures, (int)pk.Nature);
        rows.Add(new("Nature", pk.StatAlignment != pk.Nature ? $"{nature} - minted to {At(s.natures, (int)pk.StatAlignment)} (its stats follow the mint)" : nature));
        var slot = pk.AbilityNumber switch { 1 => "first ability", 2 => "second ability", 4 => "Hidden Ability", _ => "" };
        rows.Add(new("Ability", At(s.abilitylist, pk.Ability, "—") + (slot.Length > 0 ? $"  ({slot})" : "")));
        rows.Add(new("Held item", pk.HeldItem > 0 ? At(s.itemlist, pk.HeldItem, $"item {pk.HeldItem}") : "None"));
        var moves = new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 };
        var ppUps = new[] { pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps };
        rows.Add(new("Moves", string.Join(", ", moves.Select((m, i) => (m, i)).Where(x => x.m > 0)
            .Select(x => At(s.movelist, x.m) + (ppUps[x.i] > 0 ? $" (PP Up ×{ppUps[x.i]})" : "")))));
        var relearn = new[] { pk.RelearnMove1, pk.RelearnMove2, pk.RelearnMove3, pk.RelearnMove4 }.Where(m => m > 0).Select(m => At(s.movelist, m)).ToList();
        if (relearn.Count > 0) rows.Add(new("Relearn moves", string.Join(", ", relearn)));
        var ht = pk as IHyperTrain;
        bool Trained(int i) => ht != null && (ht.HyperTrainFlags >> i & 1) == 1;
        // PKHeX's IV order is HP, Atk, Def, Spe, SpA, SpD; the hyper training flags follow it too
        int[] order = { 0, 1, 2, 4, 5, 3 };
        rows.Add(new("IVs", string.Join("  ", order.Select((o, i) => $"{Stats[i]} {pk.GetIV(o)}{(Trained(o) ? " (HT)" : "")}"))
                         + (ht != null && ht.HyperTrainFlags != 0 ? "   (HT = Hyper Trained: shows as 31 in battle)" : "")));
        var evTotal = Enumerable.Range(0, 6).Sum(pk.GetEV);
        rows.Add(new("EVs", string.Join("  ", order.Select((o, i) => $"{Stats[i]} {pk.GetEV(o)}")) + $"   (total {evTotal} of 510)"));
        if (pk is IAwakened av) rows.Add(new("AVs", $"HP {av.AV_HP}  Atk {av.AV_ATK}  Def {av.AV_DEF}  SpA {av.AV_SPA}  SpD {av.AV_SPD}  Spe {av.AV_SPE}"));
        if (pk is IGanbaru gv) rows.Add(new("Effort levels", $"HP {gv.GV_HP}  Atk {gv.GV_ATK}  Def {gv.GV_DEF}  SpA {gv.GV_SPA}  SpD {gv.GV_SPD}  Spe {gv.GV_SPE}"));
        rows.Add(new("Friendship", $"{pk.CurrentFriendship} of 255" + (pk.CurrentHandler == 1 ? $" (with its current trainer; {pk.OriginalTrainerFriendship} with its OT)" : "")));
        if (pk is IObedienceLevel ob) rows.Add(new("Obedience level", ob.ObedienceLevel.ToString()));
        if (pk.IsPokerusInfected) rows.Add(new("Pokérus", pk.IsPokerusCured ? "Cured (keeps the EV boost)" : "Infected (still spreading)"));
        return rows;
    }

    private static List<DetailRow> Origin(PKM pk)
    {
        var s = GameInfo.Strings;
        var mark = PokemonDetails.OriginMark(pk);
        var rows = new List<DetailRow>
        {
            new("Origin game", At(s.gamelist, (int)pk.Version, pk.Version.ToString())),
            new("Origin mark", mark.Length > 0 ? ShinyForge.Services.HomeSorter.OriginMarks.Label(mark) : "None"),
            new("Original Trainer", $"{pk.OriginalTrainerName} ({(pk.OriginalTrainerGender == 1 ? "♀" : "♂")})"),
            new("Trainer ID", pk.Format >= 7 ? $"{pk.DisplayTID:000000}  (secret ID {pk.DisplaySID:0000})" : $"{pk.DisplayTID:00000}  (secret ID {pk.DisplaySID:00000})"),
            new("Language", ((LanguageID)pk.Language).ToString()),
            new("Met", $"{Place(pk, false, pk.MetLocation)}{(pk.MetLevel > 0 ? $", level {pk.MetLevel}" : "")}{(pk.MetDate is { } d ? $", {d:yyyy-MM-dd}" : "")}"),
        };
        if (pk.WasEgg || pk.EggLocation != 0 && pk.Format >= 4)
            rows.Add(new("Hatched", $"Egg from {Place(pk, true, pk.EggLocation)}{(pk.EggMetDate is { } e ? $", {e:yyyy-MM-dd}" : "")}"));
        rows.Add(new("Ball", At(s.balllist, pk.Ball, "—")));
        rows.Add(new("Event Pokémon", pk.FatefulEncounter ? "Yes (fateful encounter)" : "No"));
        if (pk.Format >= 6 && pk.HandlingTrainerName.Length > 0)
            rows.Add(new("Last trainer (not OT)", $"{pk.HandlingTrainerName} ({(pk.HandlingTrainerGender == 1 ? "♀" : "♂")})" +
                                                  (pk.CurrentHandler == 1 ? " - with them now" : " - back with its OT now")));
        if (pk is IHomeTrack home) rows.Add(new("Been in Pokémon HOME", home.HasTracker ? $"Yes (HOME tracker {home.Tracker:X16})" : "No"));
        if (pk is IBattleVersion { BattleVersion: not 0 } bv) rows.Add(new("Battle version", $"Can battle in {At(s.gamelist, (int)bv.BattleVersion, bv.BattleVersion.ToString())} (moves reset there)"));
        return rows;
    }

    private static List<DetailRow> Ids(PKM pk) => new()
    {
        new("PID", $"{pk.PID:X8}"),
        new("Encryption constant", $"{pk.EncryptionConstant:X8}"),
        new("Shiny value", pk.IsShiny ? $"{pk.ShinyXor} (0 = square in Gen 8+, 1-15 = star)" : $"{pk.ShinyXor} (16 or more = not shiny)"),
        new("File type", $"{pk.GetType().Name} ({pk.Extension}), checksum {(pk.ChecksumValid ? "OK" : "WRONG")}"),
    };

    private static List<DetailRow> Ribbons(PKM pk)
    {
        var rows = new List<DetailRow>();
        var strings = new RibbonStrings(GameInfo.Strings.ribbons);
        string Name(string prop) => strings.GetNameSafe(prop, out var n) ? n : prop.Replace("Ribbon", "");
        var all = RibbonInfo.GetRibbonInfo(pk).Where(r => r.HasRibbon || r.RibbonCount > 0).ToList();
        var marks = all.Where(r => r.Name.StartsWith("RibbonMark")).Select(r => Name(r.Name)).ToList();
        var ribbons = all.Where(r => !r.Name.StartsWith("RibbonMark"))
                         .Select(r => Name(r.Name) + (r.RibbonCount > 1 && r.MaxCount > 1 ? $" ×{r.RibbonCount}" : "")).ToList();
        if (pk is IRibbonSetAffixed { AffixedRibbon: >= 0 } affixed)
        {
            var prop = "Ribbon" + ((RibbonIndex)affixed.AffixedRibbon).ToString();
            rows.Add(new("Title shown (affixed)", Name(prop)));
        }
        rows.Add(new("Marks", marks.Count > 0 ? string.Join(", ", marks) : "None"));
        rows.Add(new("Ribbons", ribbons.Count > 0 ? $"{ribbons.Count}: " + string.Join(", ", ribbons) : "None"));
        return rows;
    }

    private static List<DetailRow> Memories(PKM pk)
    {
        var rows = new List<DetailRow>();
        if (pk.Format < 6) return rows;
        var gen = pk.Format >= 8 ? 8 : 6;
        var ms = new MemoryStrings(GameInfo.Strings);
        if (pk is IMemoryOT ot && ot.OriginalTrainerMemory != 0)
            rows.Add(new("With its OT", Memory(pk, ms, gen, ot.OriginalTrainerMemory, ot.OriginalTrainerMemoryVariable, ot.OriginalTrainerMemoryFeeling, ot.OriginalTrainerMemoryIntensity, pk.OriginalTrainerName)));
        if (pk is IMemoryHT ht && ht.HandlingTrainerMemory != 0)
            rows.Add(new("With its last trainer", Memory(pk, ms, gen, ht.HandlingTrainerMemory, ht.HandlingTrainerMemoryVariable, ht.HandlingTrainerMemoryFeeling, ht.HandlingTrainerMemoryIntensity, pk.HandlingTrainerName)));
        return rows;
    }

    private static string Memory(PKM pk, MemoryStrings ms, int gen, byte memory, ushort variable, byte feeling, byte intensity, string trainer)
    {
        try
        {
            var template = At(GameInfo.Strings.memories, memory, $"memory {memory}");
            var argText = "";
            try
            {
                var type = PKHeX.Core.Memories.GetMemoryArgType(memory, gen);
                argText = ms.GetArgumentStrings(type, gen).FirstOrDefault(c => c.Value == variable)?.Text ?? "";
            }
            catch { }
            var feelings = ms.GetMemoryFeelings(gen);
            var feel = feeling < feelings.Length ? feelings[feeling] : "";
            var quality = ms.GetMemoryQualities();
            var inten = intensity < quality.Length ? quality[intensity] : "";
            return string.Format(template, pk.Nickname, trainer, argText, feel, inten);
        }
        catch { return $"memory {memory} (variable {variable}, feeling {feeling}, intensity {intensity})"; }
    }

    private static string Place(PKM pk, bool egg, ushort location)
    {
        try
        {
            var name = GameInfo.GetLocationName(egg, location, pk.Format, pk.Generation, pk.Version);
            return string.IsNullOrWhiteSpace(name) ? $"location {location}" : name;
        }
        catch { return $"location {location}"; }
    }

    private static string At(IReadOnlyList<string> list, int i, string fallback = "") => i >= 0 && i < list.Count && list[i].Length > 0 ? list[i] : fallback;
}

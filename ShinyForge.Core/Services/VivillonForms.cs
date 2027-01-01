using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Scarlet / Violet: the pattern wild Scatterbug, Spewpa and Vivillon have (the one a Pokémon GO postcard sets), and a living dex
/// of every pattern. After matiasvelizb's PKHeX plugin (vivillon-pattern-change, AGPL-3.0). The save that was read is never changed: the
/// result is a copy in the game's "Edited saves" folder, which nothing in ShinyForge reads as the player's own save.
/// </summary>
public static class VivillonForms
{
    /// <summary>Icy Snow (0) to Fancy (18): the patterns wild ones can have. Poké Ball (19) was only ever given away.</summary>
    public const byte WildPatterns = 19, PokeBall = 19, Fancy = 18;

    // the save's Pokémon GO blocks (BibiyonFormNoSave_*): the pattern, whether one was sent, and when (Unix time)
    private const uint KForm = 0x22F70BCF, KHasForm = 0x0C125D5C, KSent = 0x867F0240;
    private const int GiftCard = 511;              // summer 2014, X / Y / Omega Ruby / Alpha Sapphire
    private const string GiftTrainer = "SUM2014";
    private const int Tries = 20;

    private static readonly ushort[] Line = { (ushort)Species.Scatterbug, (ushort)Species.Spewpa, (ushort)Species.Vivillon };

    public static bool Supports(Game game) => game.Id is "sw_scarlet" or "sw_violet";

    /// <summary>"Icy Snow", "Polar"... by pattern number, Poké Ball last.</summary>
    public static IReadOnlyList<string> Names { get; } = new[]
    {
        "Icy Snow", "Polar", "Tundra", "Continental", "Garden", "Elegant", "Meadow", "Modern", "Marine", "Archipelago",
        "High Plains", "Sandstorm", "River", "Monsoon", "Savanna", "Sun", "Ocean", "Jungle", "Fancy", "Poké Ball",
    };

    /// <summary>The picture of a pattern (the HOME sprites ShinyForge comes with).</summary>
    public static string Picture(int pattern) =>
        Path.Combine(AppPaths.AppDir, "Assets", "Dex", $"666-{Names[pattern].ToLowerInvariant().Replace('é', 'e').Replace(' ', '-')}.png");

    /// <summary>The pattern a postcard set in this save, or null when there is none or it ran out (wild ones are Fancy then).</summary>
    public static byte? Current(SAV9SV sav) =>
        sav.Accessor.GetBlock(KHasForm).Type == SCTypeCode.Bool2 && sav.Accessor.GetBlockValue(KForm) is byte b && b < WildPatterns ? b : null;

    private static void SetPattern(SAV9SV sav, byte pattern)
    {
        sav.Accessor.GetBlock(KHasForm).ChangeBooleanType(SCTypeCode.Bool2);
        sav.Accessor.SetBlockValue(KForm, pattern);
        sav.Accessor.SetBlockValue(KSent, (ulong)DateTimeOffset.Now.ToUnixTimeSeconds());
    }

    // ---------------------------------------------------------------- the living dex

    /// <summary>How many Pokémon the living dex has: every wild pattern (of all three species) and the Poké Ball Vivillon.</summary>
    public static int DexCount(bool fullLine) => WildPatterns * (fullLine ? Line.Length : 1) + 1;

    /// <summary>One of every pattern, by species and then pattern, the Poké Ball one last. Throws when one wouldn't be legal.</summary>
    public static List<PK9> MakeDex(SAV9SV sav, bool fullLine, bool shiny)
    {
        var list = new List<PK9>();
        foreach (var species in fullLine ? Line : Line[^1..])
        {
            var template = new PK9 { Species = species, CurrentLevel = 100, Version = sav.Version };
            var wild = EncounterMovesetGenerator.GenerateEncounters(template, sav, ReadOnlyMemory<ushort>.Empty, sav.Version)
                .OfType<EncounterSlot9>().First(e => e.Species == species && e.IsRandomUnspecificForm);
            for (byte pattern = 0; pattern < WildPatterns; pattern++)
                list.Add(Wild(sav, wild, pattern, shiny));
        }
        list.Add(Gift(sav));
        return list;
    }

    private static PK9 Wild(SAV9SV sav, EncounterSlot9 wild, byte pattern, bool shiny)
    {
        var criteria = EncounterCriteria.Unrestricted with { Shiny = shiny ? Shiny.Always : Shiny.Never };
        for (var i = 0; i < Tries; i++)
        {
            var pk = wild.ConvertToPKM(sav, criteria);   // made as Fancy: a postcard changes only the pattern
            pk.Form = pattern;
            Finish(sav, pk);
            if (pk.IsShiny == shiny && new LegalityAnalysis(pk).Valid) return pk;
        }
        throw new InvalidOperationException($"PKHeX couldn't make a legal {Names[pattern]} {(Species)wild.Species}.");
    }

    /// <summary>
    /// The only Poké Ball pattern that can be in Scarlet / Violet: the 2014 gift, moved up through Pokémon HOME. Always a Vivillon,
    /// never shiny. HOME's servers give each Pokémon they move a tracker; it's left empty, never made up, so PKHeX says it's missing.
    /// </summary>
    private static PK9 Gift(SAV9SV sav)
    {
        var card = EncounterEvent.GetAllEvents().OfType<WC6>()
            .First(c => c.CardID == GiftCard && c.Species == (ushort)Species.Vivillon && c.Form == PokeBall && c.OriginalTrainerName == GiftTrainer);
        for (var i = 0; i < Tries; i++)
        {
            if (EntityConverter.ConvertToType(card.ConvertToPKM(sav), typeof(PK9), out _) is not PK9 pk) continue;
            Finish(sav, pk);
            if (pk.Form == PokeBall && LegalButTracker(pk)) return pk;
        }
        throw new InvalidOperationException("PKHeX couldn't make the Poké Ball Vivillon.");
    }

    private static void Finish(SAV9SV sav, PK9 pk)
    {
        sav.AdaptToSaveFile(pk, isParty: false);
        pk.ResetPartyStats();
        pk.RefreshChecksum();
    }

    /// <summary>Is the missing HOME tracker the only thing wrong? Checked on a throwaway copy that has one.</summary>
    public static bool LegalButTracker(PK9 pk)
    {
        var copy = (PK9)pk.Clone();
        copy.Tracker = 1;
        copy.RefreshChecksum();
        return pk.Tracker == 0 && new LegalityAnalysis(copy).Valid;
    }

    // ---------------------------------------------------------------- room in the boxes

    public static int EmptySlots(SaveFile sav) => Enumerable.Range(0, sav.SlotCount).Count(i => IsEmpty(sav, i));

    /// <summary>Empty box slots: together from the start of a box when there's room, else the first empty ones. Null = not enough.</summary>
    public static int[]? FindRoom(SaveFile sav, int count)
    {
        var empty = Enumerable.Range(0, sav.SlotCount).Where(i => IsEmpty(sav, i)).ToHashSet();
        if (empty.Count < count) return null;
        for (var start = 0; start + count <= sav.SlotCount; start += sav.BoxSlotCount)
            if (Enumerable.Range(start, count).All(empty.Contains)) return Enumerable.Range(start, count).ToArray();
        return empty.Order().Take(count).ToArray();
    }

    private static bool IsEmpty(SaveFile sav, int i) => !sav.IsBoxSlotOverwriteProtected(i) && sav.GetBoxSlotAtIndex(i).Species == 0;

    /// <summary>"box 7" / "boxes 9 to 10".</summary>
    public static string Where(SaveFile sav, int[] slots)
    {
        var (first, last) = (slots[0] / sav.BoxSlotCount + 1, slots[^1] / sav.BoxSlotCount + 1);
        return first == last ? $"box {first}" : $"boxes {first} to {last}";
    }

    // ---------------------------------------------------------------- writing

    public sealed record Dex(bool FullLine, bool Shiny);
    public sealed record Result(string Path, int Added, string? Boxes);

    /// <summary>
    /// Reads <paramref name="savePath"/> again, sets the pattern (null = leave it) and adds the living dex (null = none), and writes the
    /// result as "main" in a new folder in the game's Edited saves, with the other files of the backup it came from, so the folder is a
    /// complete backup to restore. The written file is read back and checked before it's kept.
    /// </summary>
    public static Result SaveCopy(Game game, string savePath, byte? pattern, Dex? dex)
    {
        if (pattern >= WildPatterns) throw new ArgumentOutOfRangeException(nameof(pattern));
        var sav = Read(savePath);
        int[] slots = Array.Empty<int>();
        if (dex != null)
        {
            var set = MakeDex(sav, dex.FullLine, dex.Shiny);
            slots = FindRoom(sav, set.Count) ?? throw new InvalidOperationException($"The living dex needs {set.Count} empty box slots, and this save has {EmptySlots(sav)}.");
            for (var i = 0; i < set.Count; i++) sav.SetBoxSlotAtIndex(set[i], slots[i]);
        }
        if (pattern is { } p) SetPattern(sav, p);

        var folder = Path.Combine(GameFolders.Sub(game, GameFolders.EditedSaves), DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));
        for (var n = 2; Directory.Exists(folder); n++) folder = Path.Combine(Path.GetDirectoryName(folder)!, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss} ({n})");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "main");
        try
        {
            File.WriteAllBytes(path, sav.Write().ToArray());
            foreach (var other in new[] { "backup", "poke_trade" })
                if (Path.Combine(Path.GetDirectoryName(Path.GetFullPath(savePath))!, other) is var from && File.Exists(from))
                    File.Copy(from, Path.Combine(folder, other));
            var back = Read(path);
            if (!back.ChecksumsValid || (pattern is { } want && Current(back) != want) || slots.Any(i => back.GetBoxSlotAtIndex(i).Species == 0))
                throw new InvalidDataException("The edited save didn't read back right, so it wasn't kept.");
        }
        catch
        {
            try { Directory.Delete(folder, recursive: true); } catch { }   // only what was just written
            throw;
        }
        AppPaths.Log($"Vivillon patterns: {savePath} -> {path} (pattern {(pattern is { } x ? Names[x] : "unchanged")}, {slots.Length} Pokémon added)");
        return new Result(path, slots.Length, slots.Length > 0 ? Where(sav, slots) : null);
    }

    /// <summary>Saves the living dex as .pk9 files in <paramref name="folder"/>. Returns how many.</summary>
    public static int SaveFiles(string savePath, Dex dex, string folder)
    {
        var set = MakeDex(Read(savePath), dex.FullLine, dex.Shiny);
        foreach (var pk in set)
        {
            var data = new byte[pk.SIZE_PARTY];
            pk.WriteDecryptedDataParty(data);
            File.WriteAllBytes(Path.Combine(folder, SaveService.Sanitize(pk.FileName)), data);
        }
        return set.Count;
    }

    /// <summary>Reads a Scarlet / Violet save from disk; throws when it's another game's.</summary>
    public static SAV9SV Read(string path) =>
        SaveUtil.TryGetSaveFile(File.ReadAllBytes(path), out var sav) && sav is SAV9SV sv ? sv
            : throw new InvalidDataException("That file isn't a Pokémon Scarlet or Violet save.");
}

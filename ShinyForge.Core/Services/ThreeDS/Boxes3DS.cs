using PKHeX.Core;

namespace ShinyForge.Services.ThreeDS;

/// <summary>A Pokémon in the running game's boxes (Box 0-based) or party (Box = -1).</summary>
public sealed record BoxSlot(int Box, int Slot, PKM Pokemon)
{
    public bool InParty => Box < 0;
    public string Where => InParty ? $"Party {Slot + 1}" : $"Box {Box + 1}, slot {Slot + 1}";
}

/// <summary>
/// Reads the boxes and party of the Pokémon game running on the 3DS through ShinyForge Link - one 3DS, no trade.
/// The game keeps its save data in memory; the trainer block ShinyForge already reads (<see cref="Game3DS.TrainerTID"/>)
/// sits at a fixed distance from the boxes in PKHeX's save layout, but memory doesn't always keep that layout (Ultra Moon's
/// boxes are at PKMN-NTR's address instead), so both are tried; failing those the boxes are found by looking for Pokémon a box
/// slot (232 bytes) apart near the trainer block, and the address found is remembered per game. The party is found next to
/// the trainer block (Pokémon a party slot, 260 bytes, apart).
/// </summary>
public static class Boxes3DS
{
    public const int Slots = 30;
    private const int Stored = 232, PartySize = 260;

    /// <summary>Box count, box 1 slot 1 minus the trainer block (PKHeX save layout), and box addresses known from PKMN-NTR.</summary>
    private static (int Boxes, int FromTrainer, uint[] Known) Layout(Game3DS g) => g.ShinyForgeId switch
    {
        "3ds_x" or "3ds_y" => (31, 0x22600 - 0x14000, new uint[] { 0x08C861C8 }),
        "3ds_or" or "3ds_as" => (31, 0x33000 - 0x14000, new uint[] { 0x08C9E134 }),
        "3ds_sun" or "3ds_moon" => (32, 0x4E00 - 0x1200, new uint[] { 0x330D9838 }),
        "3ds_usun" or "3ds_umoon" => (32, 0x5200 - 0x1400, new uint[] { 0x33015AB0 }),
        _ => throw new InvalidOperationException($"{g.Name} has no boxes ShinyForge can read."),
    };

    public static bool Supported(Game3DS g) => g.Gb == null && g.Gen is 6 or 7;

    private static string Key(Game3DS g) => g.ShinyForgeId + ":boxes";

    /// <summary>How many of a box area's slots hold a Pokémon.</summary>
    private static int Count(I3DSMemory mem, Game3DS g, uint at, int boxes)
    {
        try
        {
            var d = mem.Read(at, boxes * Slots * Stored);
            var n = 0;
            for (int i = 0; i < boxes * Slots; i++) if (TradeOffer3DS.Decode(g, d, i * Stored) != null) n++;
            return n;
        }
        catch (IOException) { return 0; }
    }

    /// <summary>Box 1 slot 1's address in memory: remembered, from the save layout, known, or found near the trainer block.</summary>
    public static uint Find(I3DSMemory mem, Game3DS g, Action<string>? say)
    {
        var (boxes, fromTrainer, known) = Layout(g);
        var derived = g.TrainerTID + (uint)fromTrainer;
        var candidates = TradeOffer3DS.Learned(Key(g)).Concat(new[] { derived }).Concat(known).Distinct().ToList();
        var best = candidates.Select(a => (At: a, N: Count(mem, g, a, boxes))).OrderByDescending(c => c.N).First();
        if (best.N > 0)
        {
            if (TradeOffer3DS.Learned(Key(g)).FirstOrDefault() != best.At) TradeOffer3DS.Remember(Key(g), new[] { best.At });
            return best.At;
        }
        // not where expected: look near the trainer block for Pokémon a slot apart and line the slots up with the layout
        say?.Invoke("The boxes aren't where expected - looking for them near the trainer data (a few seconds)...");
        const uint Around = 0x80000;
        var found = new List<uint>();
        for (uint a = derived - Around; a < derived + Around; a += ShinyForgeLink.MaxIo)
        {
            byte[] d;
            try { d = mem.Read(a, ShinyForgeLink.MaxIo + Stored - 4); } catch (IOException) { continue; }
            for (int off = 0; off < ShinyForgeLink.MaxIo; off += 4)
                if (TradeOffer3DS.Decode(g, d, off) != null) found.Add(a + (uint)off);
        }
        if (found.Count == 0) throw new InvalidOperationException($"No Pokémon found in {g.Name}'s boxes - is the save loaded (past the title screen)?");
        // the party (next to the trainer block, see Read) isn't part of the boxes
        found.RemoveAll(a => a >= g.TrainerTID - 0x1000 && a < g.TrainerTID + 0x1000 + 6 * PartySize);
        if (found.Count == 0) throw new InvalidOperationException($"No Pokémon found in {g.Name}'s boxes - is the save loaded (past the title screen)?");
        // the boxes: the slot grid (a box slot apart) most Pokémon sit on; box 1 slot 1 = its first Pokémon (box 1 slot 1 is
        // filled in nearly every save - if it isn't, the slot numbers shown are early by the empty slots before it)
        var grid = found.GroupBy(a => a % Stored).OrderByDescending(x => x.Count()).First();
        var start = grid.Min();
        TradeOffer3DS.Remember(Key(g), new[] { start });
        say?.Invoke($"Found the boxes at 0x{start:X8} ({grid.Count()} Pokémon on that grid) - remembered for next time. " +
                    "Box 1 slot 1 is taken as the first Pokémon found there.");
        return start;
    }

    /// <summary>The party in its real order (slot 1 first), from the game's memory.</summary>
    public static List<PKM> ReadParty(I3DSMemory mem, Game3DS g)
    {
        // the party sits next to the trainer block, but not at the same distance as in the save file (Ultra Moon: trainer +
        // 0xCC in memory, +0x200 in the save): look around it for Pokémon a party slot (260 bytes) apart, first one = slot 1
        var party = new List<PKM>();
        const uint Around = 0x1000;
        var from = g.TrainerTID - Around;
        var near = mem.Read(from, (int)(2 * Around) + PartySize);
        var found = new List<(int Off, PKM Pk)>();
        for (int off = 0; off <= 2 * Around; off += 4)
            if (TradeOffer3DS.Decode(g, near, off) is { } pk) found.Add((off, pk));
        if (found.Count == 0) return party;
        var first = found.GroupBy(f => f.Off % PartySize).OrderByDescending(x => x.Count()).ThenBy(x => x.Min(f => f.Off)).First().Min(f => f.Off);
        for (int i = 0; i < 6; i++)
        {
            var at = found.FirstOrDefault(f => f.Off == first + i * PartySize);
            if (at.Pk == null) break;   // the party has no gaps: the first empty slot ends it
            party.Add(at.Pk);
        }
        return party;
    }

    /// <summary>Every Pokémon in the boxes (box by box) and the party.</summary>
    public static List<BoxSlot> Read(I3DSMemory mem, Game3DS g, uint boxAt)
    {
        var (boxes, _, _) = Layout(g);
        var list = new List<BoxSlot>();
        try { list.AddRange(ReadParty(mem, g).Select((pk, i) => new BoxSlot(-1, i, pk))); }
        catch (IOException) { }
        var d = mem.Read(boxAt, boxes * Slots * Stored);
        for (int i = 0; i < boxes * Slots; i++)
            if (TradeOffer3DS.Decode(g, d, i * Stored) is { } pk) list.Add(new BoxSlot(i / Slots, i % Slots, pk));
        return list;
    }
}

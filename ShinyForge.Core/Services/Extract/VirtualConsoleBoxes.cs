using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.Services.Extract;

/// <summary>
/// The party and boxes of Red / Blue / Yellow / Gold / Silver / Crystal running on the 3DS Virtual Console. The party (and Gen 1's
/// open box) are in the Game Boy's work RAM, which <see cref="VirtualConsoleGb"/> finds. The other boxes are only in the
/// cartridge's save memory; the emulator keeps those 32 KB in its own memory too, so they are found the same way: PKHeX must read
/// them as this trainer's save. Read only.
/// </summary>
internal static class VirtualConsoleBoxes
{
    private const int SaveSize = 0x8000;

    public static ExtractResult Read(Game game, string host, Action<string>? say, CancellationToken ct)
    {
        I3DSMemory mem;
        if (ShinyForgeLink.TryConnectShared(host, 2500) is { } link) mem = new LinkMemory(link, ownsLink: true);
        else
        {
            var gdb = new LumaGdb(host);
            try { gdb.Connect(); } catch { gdb.Dispose(); throw; }
            mem = gdb;
        }
        using (mem) return ReadFrom(mem, game, say, ct);
    }

    internal static ExtractResult ReadFrom(I3DSMemory mem, Game game, Action<string>? say, CancellationToken ct)
    {
        var want = Games3DS.All.First(g => g.ShinyForgeId == game.Id);
        var map = want.Gb!;
        uint? wram = null;
        foreach (var p in VirtualConsoleGb.Candidates(mem.ListProcesses()).Take(4))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                mem.Attach(p.Pid);
                wram = VirtualConsoleGb.FindWram(mem, map, say);
                if (wram != null) break;
                mem.Detach();
            }
            catch (Exception e) when (e is IOException or InvalidOperationException) { AppPaths.Log($"Extract: {p.Name}: {e.Message}"); }
        }
        if (wram is not { } w)
            throw new InvalidOperationException($"Pokémon {game.Title} wasn't found running on the 3DS. Open the English Virtual Console game, choose CONTINUE " +
                                                "and have at least one Pokémon in your party, then try again.");
        // Red and Blue (and Gold and Silver) look the same in memory: the running title says which it is, when the 3DS tells
        var other = Games3DS.All.FirstOrDefault(g => g.Gb != null && g.ShinyForgeId != game.Id &&
                                                     mem.ListProcesses().Any(p => p.Pid == mem.Pid && g.TitleIds.Any(t => p.Raw.Contains(t, StringComparison.OrdinalIgnoreCase))));
        if (other != null) throw new InvalidOperationException($"{other.Name} is running on the 3DS, not Pokémon {game.Title}. Nothing was saved.");

        var ram = mem.Read(w, 0x2000);
        var trainer = VirtualConsoleGb.ReadTrainer(mem, w, map);
        var party = List(ram.AsSpan(map.PartyCount - GbMap.WramStart), map.Gen, 6, party: true);
        var save = FindSave(mem, game, trainer, say, ct);
        var slots = party.Select((p, i) => new BoxSlot(-1, i, p.Pk)).ToList();
        // Gen 1 works on a copy of the open box and only writes it to the save when the box is changed or the game saved
        List<(int Slot, PKM Pk)>? open = null;
        if (map.Gen == 1)
        {
            var at = (want.Gb == GbMap.Yellow ? 0xDA7F : 0xDA80) - GbMap.WramStart;
            if (ValidList(ram.AsSpan(at), 1, 20)) open = List(ram.AsSpan(at), 1, 20, party: false);
        }
        var openBox = save?.CurrentBox ?? 0;
        if (save != null)
            foreach (var (box, slot, pk) in SaveService.Boxes(save))
                if (open == null || box != openBox) slots.Add(new BoxSlot(box, slot, pk));
        if (open != null) slots.AddRange(open.Select(o => new BoxSlot(openBox, o.Slot, o.Pk)));
        var notes = new List<string>();
        if (save == null)
            notes.Add("⚠ Your other boxes weren't found in the 3DS's memory, so only " + (open != null ? "the party and the box that's open were" : "the party was") +
                      " read. Save in the game and try again.");
        else if (map.Gen == 2) notes.Add("The boxes are as of the last time the game saved.");
        return new(slots, notes);
    }

    /// <summary>A Game Boy Pokémon list: how many, their species, an end marker.</summary>
    private static bool ValidList(ReadOnlySpan<byte> d, int gen, int capacity)
    {
        int n = d[0];
        if (n > capacity || d[1 + n] != 0xFF) return false;
        for (var i = 1; i <= n; i++)
            if (d[i] is 0 or 0xFF || (gen == 1 ? SpeciesConverter.GetNational1(d[i]) == 0 : d[i] > 251 && d[i] != 0xFD)) return false;
        return true;
    }

    private static List<(int Slot, PKM Pk)> List(ReadOnlySpan<byte> d, int gen, int capacity, bool party)
    {
        var list = new List<(int, PKM)>();
        const int nameLength = 11;   // the English games
        for (var i = 0; i < d[0]; i++)
        {
            PKM pk = gen == 1 ? PokeList1.ReadFromList(d, nameLength, capacity, party, i) : PokeList2.ReadFromList(d, nameLength, capacity, party, i);
            if (pk.Species > 0) list.Add((i, pk));
        }
        return list;
    }

    /// <summary>The cartridge's save memory in the attached process, read by PKHeX, or null.</summary>
    private static SaveFile? FindSave(I3DSMemory mem, Game game, (string Name, ushort Id) trainer, Action<string>? say, CancellationToken ct)
    {
        var key = game.Id + ":save";
        SaveFile? Parse(byte[] d)
        {
            if (!SaveUtil.TryGetSaveFile(d, out var s) || s == null) return null;
            return s.Generation == game.Gen && s.TID16 == trainer.Id && (trainer.Name.Contains('?') || s.OT == trainer.Name) ? s : null;
        }
        foreach (var a in TradeOffer3DS.Learned(key))
            try { if (Parse(mem.Read(a, SaveSize)) is { } s) return s; } catch (IOException) { }

        // the English saves: where the party list and the open box's list are
        var (partyAt, boxAt) = game.Id switch { "gbc_crystal" => (0x2865, 0x2D10), "gbc_gold" or "gbc_silver" => (0x288A, 0x2D6C), _ => (0x2F2C, 0x30C0) };
        var regions = mem.MemoryRegions().Where(r => r.Writable && r.Size >= SaveSize && r.Size <= 0x4000000)
            .OrderBy(r => r.State.Contains("Private", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(r => r.Start).ToList();
        long total = Math.Max(1, regions.Sum(r => (long)r.Size)), done = 0;
        const int step = 0x10000;
        foreach (var r in regions)
        {
            for (long off = 0; off + SaveSize <= r.Size; off += step)
            {
                ct.ThrowIfCancellationRequested();
                say?.Invoke($"Looking for your boxes in the 3DS's memory ({(done + off) * 100 / total}%)...");
                byte[] d;
                try { d = mem.Read(r.Start + (uint)off, (int)Math.Min(step + SaveSize, r.Size - off)); }
                catch (IOException) { continue; }
                for (var p = 0; p + SaveSize <= d.Length; p++)
                {
                    if (d[p + partyAt] is < 1 or > 6 || !ValidList(d.AsSpan(p + partyAt), game.Gen, 6) || !ValidList(d.AsSpan(p + boxAt), game.Gen, 20)) continue;
                    if (Parse(d.AsSpan(p, SaveSize).ToArray()) is not { } s) continue;
                    TradeOffer3DS.Remember(key, new[] { r.Start + (uint)off + (uint)p });
                    return s;
                }
            }
            done += r.Size;
        }
        return null;
    }
}

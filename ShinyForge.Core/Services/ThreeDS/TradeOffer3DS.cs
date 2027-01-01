using System.Buffers.Binary;
using System.Text.Json;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.ThreeDS;

/// <summary>A Pokémon found in the game's memory: where, and the Pokémon.</summary>
public sealed record FoundPokemon(uint Address, PKM Pokemon)
{
    /// <summary>Same Pokémon = same encryption constant and PID (the copies of one Pokémon in memory share both).</summary>
    public string Key => $"{Pokemon.EncryptionConstant:X8}:{Pokemon.PID:X8}";
}

/// <summary>
/// The Pokémon the other 3DS offers on a Gen 7 Link Trade screen, read from the bot 3DS's memory through ShinyForge Link.
/// Where the game keeps it isn't documented, so ShinyForge learns it once: a scan of the game's writable memory for every
/// Pokémon (PK7 data with a valid checksum, encrypted or not) while nothing is offered, then again after the other 3DS picks
/// one - the Pokémon that appeared in between is the offer, and its addresses are remembered per game
/// (DataDir\3ds_trade_offer.json). After that only those addresses are read.
/// </summary>
public static class TradeOffer3DS
{
    private const int Stored = 232;
    private const int Chunk = ShinyForgeLink.MaxIo;

    private static string SavedFile => Path.Combine(AppPaths.DataDir, "3ds_trade_offer.json");

    /// <summary>The addresses learned for a game (ShinyForge game id), or none.</summary>
    public static uint[] Learned(string gameId)
    {
        try
        {
            if (File.Exists(SavedFile) && JsonSerializer.Deserialize<Dictionary<string, uint[]>>(File.ReadAllText(SavedFile)) is { } d &&
                d.TryGetValue(gameId, out var a)) return a;
        }
        catch (Exception e) { AppPaths.Log("3DS trade offer: couldn't read the learned addresses: " + e.Message); }
        return Array.Empty<uint>();
    }

    public static void Remember(string gameId, IEnumerable<uint> addresses)
    {
        Dictionary<string, uint[]> d = new();
        try { if (File.Exists(SavedFile)) d = JsonSerializer.Deserialize<Dictionary<string, uint[]>>(File.ReadAllText(SavedFile)) ?? new(); }
        catch { }
        d[gameId] = addresses.Distinct().OrderBy(a => a).ToArray();
        SafeFile.WriteAllText(SavedFile, JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>The Pokémon stored at <paramref name="data"/>[<paramref name="at"/>], encrypted or not, or null.</summary>
    public static PKM? Decode(Game3DS game, ReadOnlySpan<byte> data, int at)
    {
        if (at + Stored > data.Length) return null;
        var d = data.Slice(at, Stored);
        // sanity word is 0 and the checksum isn't 0 in every stored PK6/PK7, encrypted or not
        if (d[4] != 0 || d[5] != 0 || (d[6] == 0 && d[7] == 0)) return null;
        if (BinaryPrimitives.ReadUInt32LittleEndian(d) == 0) return null;   // no encryption constant: zeroed memory
        return game.Decode(d.ToArray()) is { } pk && pk.Species > 0 && pk.Language != 0 && pk.CurrentLevel is > 0 and <= 100 ? pk : null;
    }

    /// <summary>
    /// Every Pokémon in the game's writable memory (4-byte aligned). Reads the regions in <see cref="Chunk"/> pieces with a
    /// Pokémon's length of overlap so none is cut in two; <paramref name="progress"/> gets 0-1.
    /// </summary>
    public static List<FoundPokemon> Scan(I3DSMemory mem, Game3DS game, Action<double>? progress, CancellationToken ct)
    {
        var regions = mem.MemoryRegions().Where(r => r.Writable && r.Size >= Stored && r.Start >= 0x08000000).ToList();
        var total = Math.Max(1, regions.Sum(r => (long)r.Size));
        long done = 0;
        var found = new List<FoundPokemon>();
        foreach (var r in regions)
        {
            for (uint a = r.Start; a < r.End; a += Chunk)
            {
                ct.ThrowIfCancellationRequested();
                var n = (int)Math.Min(Chunk + Stored - 4, r.End - a);
                byte[] buf;
                try { buf = mem.Read(a, n); }
                catch (IOException) { done += Math.Min(Chunk, r.End - a); continue; }   // a hole in the region
                var last = Math.Min(Chunk - 4, n - Stored);
                for (int off = 0; off <= last; off += 4)
                    if (Decode(game, buf, off) is { } pk) found.Add(new FoundPokemon(a + (uint)off, pk));
                done += Math.Min(Chunk, r.End - a);
                progress?.Invoke((double)done / total);
            }
        }
        return found;
    }

    /// <summary>The Pokémon at one remembered address, or null if there's none there right now.</summary>
    public static PKM? ReadAt(I3DSMemory mem, Game3DS game, uint address)
    {
        try { return Decode(game, mem.Read(address, Stored), 0); }
        catch (IOException) { return null; }
    }

    /// <summary>
    /// What's new in <paramref name="now"/> compared with <paramref name="before"/>: Pokémon that weren't in memory before and
    /// aren't the bot trainer's own (its party / boxes get copied around the trade screen too).
    /// </summary>
    public static List<FoundPokemon> Appeared(IEnumerable<FoundPokemon> before, IEnumerable<FoundPokemon> now, ushort tid, ushort sid, string? otName)
    {
        var old = before.Select(f => f.Key).ToHashSet();
        return now.Where(f => !old.Contains(f.Key) &&
                              !(f.Pokemon.TID16 == tid && f.Pokemon.SID16 == sid && (otName == null || f.Pokemon.OriginalTrainerName == otName)))
                  .ToList();
    }
}

using System.Buffers.Binary;
using PKHeX.Core;

namespace BadEggFixer;

/// <summary>How sure a restored Pokémon is the one that turned into the Bad Egg.</summary>
public enum Certainty
{
    /// <summary>Nothing usable is left: it can only be removed.</summary>
    None,
    /// <summary>Readable, but PKHeX finds something odd about it.</summary>
    Unsure,
    /// <summary>Readable and PKHeX calls it legal, but the checksum can't confirm every value.</summary>
    Likely,
    /// <summary>The Pokémon's own checksum confirms the data.</summary>
    Confirmed,
}

public sealed record Repair(Certainty Certainty, PKM? Pokemon, string Note);

/// <summary>
/// One Pokémon as it is stored in a save. A game shows a Bad Egg when the checksum doesn't match the data, or when it marked the
/// Pokémon as bad earlier. The data is often still there; this finds out how much of it can be used.
/// </summary>
public static class EggRepair
{
    /// <summary>"タマゴ" in the Generation 3 games' text: the name of every real Egg there.</summary>
    private static ReadOnlySpan<byte> EggName3 => [0x60, 0x6F, 0x8B, 0xFF];
    private const int Flags3 = 0x13, Misc3 = 0x48; // flags byte (1 = bad, 2 = has a Pokémon, 4 = Egg); IVs + the Egg bit, decrypted

    /// <summary>Encrypts the Pokémon in the same way the game stores it.</summary>
    public static void Encrypt(PKM pk, Span<byte> data)
    {
        switch (pk)
        {
            case PK3: PokeCrypto.Encrypt3(data); break;
            case BK4: PokeCrypto.Encrypt4BE(data[..pk.SIZE_STORED]); break;
            case RK4: PokeCrypto.Encrypt45(data[..136]); break;
            case PK4 or PK5: PokeCrypto.Encrypt45(data); break;
            case PK6 or PK7 or PB7: PokeCrypto.Encrypt67(data); break;
            case PA8: PokeCrypto.Encrypt8A(data); break;
            case PK8 or PB8 or PK9 or PA9: PokeCrypto.Encrypt8(data); break;
            default: throw new NotSupportedException(pk.GetType().Name);
        }
    }

    private static void Decrypt(PKM pk, Span<byte> data)
    {
        switch (pk)
        {
            case PK3: PokeCrypto.Decrypt3(data); break;
            case BK4: PokeCrypto.Decrypt4BE(data[..pk.SIZE_STORED]); break;
            case RK4: PokeCrypto.Decrypt45(data[..136]); break;
            case PK4 or PK5: PokeCrypto.Decrypt45(data); break;
            case PK6 or PK7 or PB7: PokeCrypto.Decrypt67(data); break;
            case PA8: PokeCrypto.Decrypt8A(data); break;
            case PK8 or PB8 or PK9 or PA9: PokeCrypto.Decrypt8(data); break;
            default: throw new NotSupportedException(pk.GetType().Name);
        }
    }

    /// <summary>
    /// Reads a stored Pokémon. PKHeX's own way guesses from the data whether it's still encrypted, and a damaged one is then decrypted
    /// twice; so it's decrypted here and put into an empty Pokémon.
    /// </summary>
    public static PKM Read(SaveFile sav, ReadOnlySpan<byte> raw)
    {
        var pk = sav.BlankPKM;
        var data = raw.ToArray();
        Decrypt(pk, data);
        pk.Data.Clear();
        data.CopyTo(pk.Data);
        return pk;
    }

    private static ushort Sanity(PKM pk) => pk switch { G4PKM p => p.Sanity, ISanityChecksum p => p.Sanity, _ => 0 };
    /// <summary>The checksum covers the Pokémon up to here (Let's Go also counts the stats behind it as stored).</summary>
    private static int ChecksumEnd(PKM pk) => pk is PB7 ? 0xE8 : pk.SIZE_STORED;

    public static bool IsSupported(PKM blank) => blank is PK3 or PK4 or BK4 or RK4 or PK5 or PK6 or PK7 or PB7 or PK8 or PB8 or PA8 or PK9 or PA9;

    /// <summary>Why the game shows this as a Bad Egg, or null when it doesn't.</summary>
    public static string? WhyBad(PKM pk)
    {
        const string marked = "The game marked it as a Bad Egg", sum = "Its checksum doesn't match its data";
        if (pk is BK4) return pk.Valid ? null : sum; // Battle Revolution uses the other bits for its own notes
        var flag = pk is PK3 g3 ? g3.FlagIsBadEgg : Sanity(pk) != 0;
        return (flag, pk.ChecksumValid) switch
        {
            (false, true) => null,
            (true, true) => marked,
            (false, false) => sum,
            _ => marked + ", and its checksum doesn't match its data",
        };
    }

    /// <param name="raw">the slot as stored (encrypted), without bytes that belong to the slot and not to the Pokémon</param>
    public static Repair Find(byte[] raw, SaveFile sav)
    {
        PKM Load(byte[] bytes) => Read(sav, bytes);
        var pk = Load(raw);

        if (pk.ChecksumValid)
        {
            FixEggFlags(pk);
            if (Fits(pk, sav) && pk.ChecksumValid) return Done(pk, Certainty.Confirmed, "Only marked as bad: its data is undamaged.");
        }
        else
        {
            if (pk is PK3 && UndoEggBit(Load(raw)) is { } whole && Fits(whole, sav))
                return Done(whole, Certainty.Confirmed, "The game had turned it into an Egg: that's undone, and the rest of its data is undamaged.");
            if (FindKey(raw, pk, sav) is { } found)
                return Done(found, Certainty.Confirmed, pk is PK4 or PK5 or RK4 ? "Only its checksum was damaged: it's worked out again." : "Its ID number was damaged: it's worked out again.");
        }

        pk = Load(raw);
        FixEggFlags(pk);
        var fixes = FixValues(pk, sav);
        if (fixes == null || !Fits(pk, sav)) return new(Certainty.None, null, "Its data is too damaged to read.");
        var note = fixes.Count > 0 ? $"Damaged and taken off or reset: {string.Join(", ", fixes)}. " : "";
        pk.RefreshChecksum();
        return new LegalityAnalysis(pk).Valid
            ? Done(pk, Certainty.Likely, note + "It's readable and legal, but a value in it may have changed. Check it in the game.")
            : Done(pk, Certainty.Unsure, note + "It's readable, but PKHeX says it isn't legal, so a value in it has probably changed. Check it in the game.");
    }

    private static Repair Done(PKM pk, Certainty c, string note)
    {
        if (pk is G4PKM and not BK4) ((G4PKM)pk).Sanity = 0;
        else if (pk is not (PK3 or BK4) && pk is ISanityChecksum s) s.Sanity = 0;
        if (pk is PK3 g3) g3.FlagHasSpecies = true;
        pk.RefreshChecksum(); // also takes the Bad Egg mark off a Generation 3 Pokémon
        return new(c, pk, note);
    }

    // ------------------------------------------------------------ Generation 3: the game also turns a bad Pokémon into an Egg

    private static uint Iv3(PKM pk) => BinaryPrimitives.ReadUInt32LittleEndian(pk.Data[Misc3..]);
    private static void SetEgg3(PKM pk, bool egg)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(pk.Data[Misc3..], egg ? Iv3(pk) | 1u << 30 : Iv3(pk) & ~(1u << 30));
        pk.Data[Flags3] = (byte)(pk.Data[Flags3] & ~4 | (egg ? 4 : 0));
    }

    /// <summary>A hatched Pokémon the game marked as an Egg becomes itself again; real Eggs (they have the Egg name) stay Eggs.</summary>
    private static void FixEggFlags(PKM pk)
    {
        if (pk is PK3) SetEgg3(pk, (Iv3(pk) >> 30 & 1) != 0 && pk.Data[8..12].SequenceEqual(EggName3));
    }

    private static PKM? UndoEggBit(PKM pk)
    {
        if ((Iv3(pk) >> 30 & 1) == 0) return null;
        SetEgg3(pk, false);
        return pk.ChecksumValid ? pk : null;
    }

    // ------------------------------------------------------------ a damaged key: the data is fine but decrypts to nonsense

    /// <summary>
    /// The data is encrypted with the Pokémon's ID number (Generation 3: and its Trainer's; 4 and 5: with the checksum). When half of that
    /// number is damaged, every value of that half is tried: only the real one gives data that matches the checksum and makes sense.
    /// </summary>
    private static PKM? FindKey(byte[] raw, PKM pk, SaveFile sav)
    {
        PKM Load(byte[] bytes) => Read(sav, bytes);
        var hits = new List<PKM>();
        void Try(byte[] source, int offset, int value)
        {
            var copy = (byte[])source.Clone();
            BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(offset), (ushort)value);
            var p = Load(copy);
            if (p.ChecksumValid && (p is not PK3 || EggNameFits(p)) && Fits(p, sav) && IsTidy(p)) hits.Add(p);
        }

        var stored = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(pk is PK3 ? 0x1C : 6));
        switch (pk)
        {
            case PK3:
                var sources = new List<byte[]> { raw };
                if ((Iv3(pk) >> 30 & 1) != 0) // the game may have set the Egg bit in the wrongly decrypted data
                {
                    var other = Load(raw);
                    BinaryPrimitives.WriteUInt32LittleEndian(other.Data[Misc3..], Iv3(other) & ~(1u << 30));
                    var enc = other.Data.ToArray();
                    Encrypt(other, enc);
                    sources.Add(enc);
                }
                foreach (var source in sources)
                {
                    var words = Words(source, 0x20, 80);
                    for (var half = 0; half < 2; half++)
                    {
                        int pid = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(half * 2)), tid = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(4 + half * 2));
                        var otherKey = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(2 - half * 2)) ^ BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(6 - half * 2));
                        ushort fixedSum = 0;
                        for (var i = 1 - half; i < words.Length; i += 2) fixedSum += (ushort)(words[i] ^ otherKey);
                        for (var key = 0; key <= 0xFFFF; key++)
                        {
                            var sum = fixedSum;
                            for (var i = half; i < words.Length; i += 2) sum += (ushort)(words[i] ^ key);
                            if (sum != stored) continue;
                            Try(source, half * 2, key ^ tid);
                            Try(source, 4 + half * 2, key ^ pid);
                        }
                    }
                }
                break;
            case PK4 or PK5 or RK4:
                var w = Words(raw, 8, 136);
                for (var c = 0; c <= 0xFFFF; c++)
                    if (Sum(w, (uint)c) == c) Try(raw, 6, c);
                break;
            case BK4: break; // not encrypted
            default:
                var all = Words(raw, 8, ChecksumEnd(pk));
                var id = BinaryPrimitives.ReadUInt32LittleEndian(raw);
                for (var half = 0; half < 2; half++)
                    for (uint v = 0; v <= 0xFFFF; v++)
                        if (Sum(all, half == 0 ? id & 0xFFFF0000 | v : id & 0xFFFF | v << 16) == stored) Try(raw, half * 2, (int)v);
                break;
        }

        if (hits.Count <= 1) return hits.FirstOrDefault();
        // the Pokémon's or its Trainer's ID can both fit: take the one that's legal, then the one that belongs to this player
        var best = hits.OrderByDescending(Score).Take(2).ToArray();
        return Score(best[0]) > Score(best[1]) ? best[0] : null;
        int Score(PKM p) => (new LegalityAnalysis(p).Valid ? 2 : 0) + (p.ID32 == sav.ID32 ? 1 : 0);
    }

    private static bool EggNameFits(PKM p) => (Iv3(p) >> 30 & 1) != 0 == p.Data[8..12].SequenceEqual(EggName3);

    private static ushort[] Words(byte[] data, int from, int to)
    {
        var words = new ushort[(to - from) / 2];
        for (var i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(from + i * 2));
        return words;
    }

    private static ushort Sum(ushort[] words, uint seed)
    {
        ushort sum = 0;
        foreach (var w in words)
        {
            seed = 0x41C64E6D * seed + 0x6073;
            sum += (ushort)(w ^ seed >> 16);
        }
        return sum;
    }

    // ------------------------------------------------------------ does the data make sense

    /// <summary>Everything the game needs to show this Pokémon is in range.</summary>
    private static bool Fits(PKM pk, SaveFile sav)
    {
        if (pk.Species == 0 || pk.Species > sav.MaxSpeciesID || !sav.Personal.IsPresentInGame(pk.Species, pk.Form)) return false;
        if (pk.EXP > Experience.GetEXP(Experience.MaxLevel, pk.PersonalInfo.EXPGrowth)) return false;
        if (pk.Move1 == 0 || Moves(pk).Any(m => m > sav.MaxMoveID)) return false;
        if (pk.HeldItem < 0 || pk.HeldItem > sav.MaxItemID) return false;
        if (pk.Format >= 4 && (pk.Ability <= 0 || pk.Ability > sav.MaxAbilityID)) return false;
        if (pk.Ball > sav.MaxBallID || pk.MetLevel > Experience.MaxLevel || (int)pk.Nature > 24) return false;
        return !string.IsNullOrWhiteSpace(pk.Nickname) && !string.IsNullOrWhiteSpace(pk.OriginalTrainerName);
    }

    /// <summary>Stricter, for a guessed ID number: also nothing a game would never write.</summary>
    private static bool IsTidy(PKM pk)
    {
        var moves = Moves(pk).Where(m => m != 0).ToArray();
        return moves.Distinct().Count() == moves.Length && pk.EVTotal <= 510 && pk.Language is >= 0 and <= 11;
    }

    private static ushort[] Moves(PKM pk) => [pk.Move1, pk.Move2, pk.Move3, pk.Move4];

    /// <summary>Resets single values that are out of range. Null when there are too many of them: then it's all nonsense.</summary>
    private static List<string>? FixValues(PKM pk, SaveFile sav)
    {
        var fixes = new List<string>();
        if (pk.Species == 0 || pk.Species > sav.MaxSpeciesID) return null;
        if (pk.HeldItem < 0 || pk.HeldItem > sav.MaxItemID) { pk.HeldItem = 0; fixes.Add("held item"); }
        var moves = Moves(pk);
        if (moves.Any(m => m > sav.MaxMoveID))
        {
            if (moves[0] > sav.MaxMoveID) pk.Move1 = 0;
            if (moves[1] > sav.MaxMoveID) pk.Move2 = 0;
            if (moves[2] > sav.MaxMoveID) pk.Move3 = 0;
            if (moves[3] > sav.MaxMoveID) pk.Move4 = 0;
            pk.FixMoves();
            fixes.Add("a move");
        }
        if (pk.Format >= 4 && (pk.Ability <= 0 || pk.Ability > sav.MaxAbilityID)) { pk.RefreshAbility(0); fixes.Add("Ability"); }
        if (pk.Ball > sav.MaxBallID) { pk.Ball = (byte)Ball.Poke; fixes.Add("Poké Ball"); }
        return fixes.Count <= 2 ? fixes : null;
    }
}

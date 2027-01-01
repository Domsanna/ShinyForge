using System.Buffers.Binary;
using System.Text;
using PKHeX.Core;

namespace ShinyForge.Services.OpenHome;

/// <summary>
/// Pokémon from the Game Boy to the DS. Game Boy Pokémon have no PID, which OpenHome's names are made of: OpenHome makes one
/// up from the trainer, DVs, species and experience, so it's another one after a level. ShinyForge therefore recognises them
/// by their trainer and DVs and keeps the PID the Pokémon got first.
/// </summary>
public static partial class OpenHomeFile
{
    /// <summary>The Pokémon in the format OpenHome keeps for its generation (Colosseum/XD, Battle Revolution and Stadium files are converted).</summary>
    public static PKM Usable(PKM pk) => pk switch
    {
        CK3 c => c.ConvertToPK3(), XK3 x => x.ConvertToPK3(), BK4 b => b.ConvertToPK4(), RK4 r => r.ConvertToPK4(), SK2 s => s.ConvertToPK2(), _ => pk,
    };

    /// <summary>Which Game Boy Pokémon this is, the same after it levels up or evolves: family, trainer ID, trainer and DVs. Null for the others.</summary>
    public static string? GameBoyKey(PKM pk) => pk is GBPKM gb ? Key(BaseSpecies(pk), pk.TID16, gb.DV16, TrainerOf(pk)) : null;

    /// <summary>The same for one that's in OpenHome already; null when it isn't from a Game Boy game.</summary>
    public static string? GameBoyKey(byte[] file)
    {
        if (Read(file) is not { } s || s.FirstOrDefault(x => x.Tag == (ushort)Tag.GameBoy).Data is not { Length: >= 2 } gb) return null;
        var m = s.First(x => x.Tag == (ushort)Tag.Main).Data;
        // 0 = OpenHome doesn't know the game; a Pokémon from a later game that visited a Game Boy one has the section too
        if (m[24] is not (0 or >= (byte)GameVersion.RD and <= (byte)GameVersion.C)) return null;
        return Key(U16(m, 250), U16(m, 12), BinaryPrimitives.ReadUInt16BigEndian(gb), Encoding.Unicode.GetString(m, 272, 26).Split('\0')[0]);
    }

    /// <summary>The trainer's name. In-game trades have one sign for "TRAINER": PKHeX shows it as *, OpenHome as ?.</summary>
    private static string TrainerOf(PKM pk) => pk is GBPKM ? pk.OriginalTrainerName.Replace('*', '?') : pk.OriginalTrainerName;

    private static string Key(int family, ushort tid, ushort dvs, string trainer) => $"{family:0000}-{tid:x4}-{dvs:x4}-{trainer.Trim()}";

    private static bool IsOld(PKM pk) => pk is GBPKM or G3PKM or G4PKM or PK5;

    /// <summary>
    /// The PID. Generation 3-5: as Poké Transporter does it, one that would become shiny in a later game gets its first bit
    /// turned, so it stays as it is. Game Boy: the one OpenHome makes up, except that a shiny one gets a shiny PID and
    /// any other one never does (by chance, 1 in 4,096 would).
    /// </summary>
    private static uint PidOf(PKM pk)
    {
        if (pk is GBPKM gb) return GameBoyPid(gb);
        if (pk is G3PKM or G4PKM or PK5 && Xor(pk.PID, pk.TID16, pk.SID16) is >= 8 and < 16) return pk.PID ^ 0x80000000;
        return pk.PID;
    }

    private static int Xor(uint pid, ushort tid, ushort sid) => (int)(pid >> 16 ^ pid & 0xFFFF ^ tid ^ sid);

    internal static uint GameBoyPid(GBPKM pk)
    {
        int atk = pk.DV16 >> 12, def = pk.DV16 >> 8 & 15, spe = pk.DV16 >> 4 & 15, spc = pk.DV16 & 15;
        var hp = (atk & 1) << 3 | (def & 1) << 2 | (spe & 1) << 1 | spc & 1;
        var tid = pk.TID16;
        // the generator OpenHome uses ("prando"), started with the same text
        static int Step(int v) { v ^= v << 13; v ^= v >> 17; return v ^ v << 5; }
        var seed = 0;
        foreach (var c in $"{TrainerOf(pk)}{pk.Species}{hp}~{atk}~{def}~{spc}~{spe}{tid}") seed = Step(unchecked((seed << 5) - seed + c));
        var pid = (uint)(ulong)Math.Floor(((double)Step(seed == 0 ? 1 : seed) + 2147483648.0) / 4294967295.0 * 4294967296.0);

        // then changed until nature, gender, shininess and Unown's letter are the Pokémon's own
        var shiny = pk.IsShiny;
        if (shiny) pid = pid & 0xFFFF | (uint)(tid ^ (ushort)pid) << 16;
        else if (Xor(pid, tid, 0) < 16) pid ^= 0x80000000;
        var nature = pk.EXP % 25;
        var ratio = PersonalTable.USUM[pk.Species].Gender;
        var start = pid;
        for (var i = 0; i < 0xFFFF; i++)
        {
            if (pid % 25 == nature && (shiny ? Xor(pid, tid, 0) < 8 : Xor(pid, tid, 0) >= 16) && EntityGender.GetFromPIDAndRatio(pid, ratio) == pk.Gender
                && (pk.Species != (int)Species.Unown || EntityPID.GetUnownForm3(pid) == pk.Form)) return pid;
            var low = (ushort)(pid ^ (uint)i);
            pid = (shiny ? (uint)(tid ^ low) : pid >> 16) << 16 | low;
        }
        return start;
    }

    /// <summary>The number of the ability in OpenHome's list, which goes by the newest game the species is in.</summary>
    private static int NewestAbility(PKM pk, int slot)
    {
        foreach (var t in new IPersonalTable[] { PersonalTable.SV, PersonalTable.ZA, PersonalTable.SWSH, PersonalTable.BDSP, PersonalTable.USUM })
        {
            if (!t.IsPresentInGame(pk.Species, pk.Form)) continue;
            var info = t.GetFormEntry(pk.Species, pk.Form);
            if (info is IPersonalAbility12H a && a.Ability1 != 0) return slot switch { 0 => a.Ability1, 1 => a.Ability2, _ => a.AbilityH != 0 ? a.AbilityH : a.Ability1 };
        }
        return pk.Ability;
    }

    /// <summary>The Game Boy game it's from: the original file doesn't say it, the game's folder does.</summary>
    private static byte GameBoyOrigin(PKM pk, GameVersion game)
    {
        if (pk is PK1)
            return (byte)(game is GameVersion.RD or GameVersion.GN or GameVersion.YW ? game
                : game == GameVersion.BU ? pk.Japanese ? GameVersion.BU : GameVersion.GN   // OpenHome: "Blue/Green" and "Blue (Japan)"
                : GameVersion.RD);
        return (byte)(pk.MetLevel > 0 ? GameVersion.C : game is GameVersion.GD or GameVersion.SI or GameVersion.C ? game : GameVersion.GD);
    }

    /// <summary>Changes the main section (filled the way of the later games) to what OpenHome makes of an older Pokémon.</summary>
    private static void OldMain(PKM pk, byte[] m, GameVersion game)
    {
        void W16(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(m.AsSpan(at), (ushort)v);
        void W32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(m.AsSpan(at), v);
        var pid = PidOf(pk);
        W32(0, pid);
        W32(256, pid);
        W32(4, pk is GBPKM ? 0 : pk is G3PKM ? pk.PID : pid);
        m[80] = m[81] = 0;
        m[82] = 127;

        // a Pokémon without a nickname has its name in capitals in these games
        var name = SpeciesName.GetSpeciesNameGeneration(pk.Species, pk.Language is > 0 and <= (int)LanguageID.ChineseT and not 6 ? pk.Language : 2, 9);
        if (!pk.IsEgg && (!pk.IsNicknamed || name.Equals(pk.Nickname, StringComparison.OrdinalIgnoreCase)))
        {
            m.AsSpan(96, 26).Clear();
            Encoding.Unicode.GetBytes(name.Length > 12 ? name[..12] : name).CopyTo(m, 96);
            m[151] &= 0x7F;
        }

        if (pk is GBPKM)
        {
            m.AsSpan(272, 24).Clear();
            Encoding.Unicode.GetBytes(TrainerOf(pk)).CopyTo(m, 272);
            m[22] = (byte)(m[22] & ~0x27 | 4 | (pk.Species is (int)Species.Mew or (int)Species.Celebi ? 32 : 0));   // Hidden Ability, as Pokémon Bank does
            W16(20, NewestAbility(pk, 2));
            m[24] = GameBoyOrigin(pk, game);
            m[29] = (byte)Ball.Poke;
            m[32] = m[33] = (byte)(pk.EXP % 25);
            m.AsSpan(38, 6).Clear();   // its stat experience is in the Game Boy section
            W16(36, Item(pk));
            var dv = ((GBPKM)pk).DV16;
            uint Iv(int shift) => (uint)(dv >> shift & 15) * 2 + 1;
            uint atk = Iv(12), def = Iv(8), spe = Iv(4), spc = Iv(0), hp = ((uint)(dv >> 12 & 1) << 3 | (uint)(dv >> 8 & 1) << 2 | (uint)(dv >> 4 & 1) << 1 | (uint)dv & 1) * 2 + 1;
            W32(148, hp | atk << 5 | def << 10 | spe << 15 | spc << 20 | spc << 25 | BinaryPrimitives.ReadUInt32LittleEndian(m.AsSpan(148)) & 0xC0000000);
            if (pk is PK1) m[298] = 40;
            if (m[242] is 0 or > 11) m[242] = 2;
            return;
        }

        if (pk is G3PKM)
        {
            W16(36, Item(pk));
            // OpenHome takes the species' abilities of today, and the first one when that didn't exist yet (Air Lock was the last)
            var second = pk.AbilityNumber == 2;
            var ability = NewestAbility(pk, second ? 1 : 0);
            if (ability > (int)Ability.AirLock) (ability, second) = (NewestAbility(pk, 0), second && NewestAbility(pk, 0) == ability);
            W16(20, ability);
            m[22] = (byte)(m[22] & ~7 | (second ? 2 : 1));
            if (pid != pk.PID) m[22] |= 0x80;
        }
        var set = pk is G3PKM ? Ribbons3(pk) : Ribbons45(pk);
        int contest = 0, battle = 0;
        foreach (var r in set)
        {
            if (r >= 0) m[60 + r / 8] |= (byte)(1 << (r & 7));
            else { var old = ~r; m[54 + old / 8] |= (byte)(1 << (old & 7)); if (old < 8) battle++; else contest++; }
        }
        if (pk is not G3PKM) { m[52] = (byte)contest; m[53] = (byte)battle; }
    }

    /// <summary>The item it holds, by today's number; 0 when that item doesn't exist any more.</summary>
    private static int Item(PKM pk)
    {
        // Red, Blue and Yellow have no held items: Gold and Silver read one out of the catch rate
        var item = pk is PK1 one ? one.CatchRate : pk.HeldItem;
        // where OpenHome's list differs from PKHeX's
        var differs = (pk.Format, item) switch
        {
            (1, 135 or 195 or 220 or 250 or 255) or (1 or 2, 53) or (3, 79) => 0, (1, 127) => 155, (1 or 2, 55) => 471, (1 or 2, 60) => 891, (1 or 2, 70) => 474,
            (1 or 2, 75) => 890, (1 or 2, 104) => 251, (1 or 2, 116) => 472, (1 or 2, 130) => 479, (1 or 2, 160) => 494, (1 or 2, 249) => 737, _ => -1,
        };
        if (differs >= 0) return differs;
        if (pk is PK1) item = ItemConverter.GetItemFuture1((byte)item);
        if (item == 0) return 0;
        var now = pk is G3PKM ? ItemConverter.GetItemFuture3((ushort)item) : ItemConverter.GetItemFuture2((byte)item);
        return now == 128 ? 0 : now;   // PKHeX's "doesn't exist"; no game has an item 128
    }

    // Ribbons: n = the games' ribbon number since X/Y, ~n = OpenHome's own number for one that only exists in the older games
    // (0-7 Battle Tower, 8-27 Hoenn contests, 28-47 Sinnoh contests).
    private static readonly int[] Hoenn = [1, ~0, ~1, 18, 7, 33, 34, 35, 22, 23, 24, 25];
    private static readonly int[] Sinnoh = [2, ~2, ~3, ~4, ~5, ~6, ~7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 19, 20, 28, 21, 36, 29, 30, 31, 32, 26, 27];

    private static List<int> Ribbons3(PKM pk)
    {
        var bits = BinaryPrimitives.ReadUInt32LittleEndian(pk.Data[0x4C..]);
        var list = new List<int>();
        for (var c = 0; c < 5; c++)
            for (var level = 0; level < Math.Min(4, bits >> (c * 3) & 7); level++) list.Add(~(8 + c * 4 + level));
        for (var i = 0; i < 12; i++) if ((bits >> (15 + i) & 1) != 0) list.Add(Hoenn[i]);
        return list;
    }

    private static List<int> Ribbons45(PKM pk)
    {
        uint a = BinaryPrimitives.ReadUInt32LittleEndian(pk.Data[0x24..]), b = BinaryPrimitives.ReadUInt32LittleEndian(pk.Data[0x3C..]), c = BinaryPrimitives.ReadUInt32LittleEndian(pk.Data[0x60..]);
        var list = new List<int>();
        for (var i = 0; i < 28; i++) if ((a >> i & 1) != 0) list.Add(Sinnoh[i]);
        for (var i = 0; i < 32; i++) if ((b >> i & 1) != 0) list.Add(i < 20 ? ~(8 + i) : Hoenn[i - 20]);
        for (var i = 0; i < 20; i++) if ((c >> i & 1) != 0) list.Add(~(28 + i));
        return list;
    }

    private static byte[] GameBoySection(GBPKM pk)
    {
        var s = new byte[13];
        BinaryPrimitives.WriteUInt16BigEndian(s, pk.DV16);
        if (pk is PK2 two) s[2] = (byte)two.MetTimeOfDay;
        ReadOnlySpan<int> evs = [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPE, pk.EV_SPC];
        for (var i = 0; i < 5; i++) BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(3 + i * 2), (ushort)evs[i]);
        return s;
    }

    private static byte[] Gen45Section(PKM pk)
    {
        var s = new byte[33];
        var d = pk.Data;
        s[0] = d[0x85];                                            // the ground it was met on
        if (pk is PK5) { s[3] = d[0x87]; s[4] = (byte)(d[0x42] >> 1 & 1); }   // Pokéstar fame, N's Pokémon
        else { s[1] = d[0x87]; s[2] = d[0x41]; }                   // Pokéathlon, Shiny Leaves
        return s;
    }

    /// <summary>Every move it was seen with, in order.</summary>
    private static byte[] MovesSection(PKM pk, byte[]? before)
    {
        var moves = new SortedSet<ushort>(new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 }.Where(m => m != 0));
        if (before is { Length: >= 2 }) for (var i = 0; i < U16(before, 0) && 4 + i * 2 <= before.Length; i++) moves.Add(U16(before, 2 + i * 2));
        var s = new byte[2 + moves.Count * 2];
        BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)moves.Count);
        foreach (var (m, i) in moves.Select((m, i) => (m, i))) BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(2 + i * 2), m);
        return s;
    }

    /// <summary>The original as OpenHome keeps it, always at the size it has in the party. Game Boy: with the trainer's name and nickname behind it.</summary>
    private static byte[] Original(PKM pk)
    {
        var size = pk switch { PK1 => 66, PK2 => 73, PK5 => 236, _ => pk.SIZE_PARTY };
        byte[] data = pk is GBPKML gb ? [.. pk.Data[..(pk is PK1 ? 44 : 48)], .. gb.OriginalTrainerTrash, .. gb.NicknameTrash] : pk.Data.ToArray();
        Array.Resize(ref data, size);
        return data;
    }
}

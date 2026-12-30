using System.Buffers.Binary;
using System.Text;
using PKHeX.Core;

namespace ShinyForge.Services.OpenHome;

/// <summary>
/// One Pokémon in OpenHome's own file format (.ohpkm, version 2): numbered sections, of which only the main one is required.
/// Every generation; what's special about the ones before X and Y is in OpenHomeFile.Old.cs. The fields are filled the way OpenHome fills them when a Pokémon is dropped on one of its boxes,
/// and the Pokémon's original file is kept inside, so nothing of it is lost.
/// </summary>
public static partial class OpenHomeFile
{
    private const uint Magic = 0x57575757;
    public const ushort Version = 2;
    private const int MainSize = 305;

    /// <summary>The sections ShinyForge knows (OpenHome has more; those are kept as they are).</summary>
    private enum Tag : ushort
    {
        Main = 0, GameBoy = 1, Gen45 = 2, Gen67 = 3, SwordShield = 4, LegendsArceus = 6, PastHandlerV1 = 8, MostRecentSave = 0xB, Original = 0xD,
        ScarletViolet = 7, PastHandlerV2 = 0xF, LearnedMoves = 0x10, LegendsZa = 0x11,
    }

    /// <summary>OpenHome's number for the original file's format; null = a format ShinyForge doesn't convert.</summary>
    private static ushort? FormatTag(PKM pk) => pk switch
    {
        PK1 => 1, PK2 => 2, PK3 => 3, PK4 => 4, PK5 => 5, PK6 => 6, PK7 => 7, PB7 => 8, PK8 => 9, PA8 => 10, PB8 => 11, PK9 => 12, PA9 => 13, _ => null,
    };

    public static bool CanConvert(PKM pk) => FormatTag(pk) != null;

    /// <summary>
    /// OpenHome's name for a Pokémon, the same after it levels up or evolves: its family's first Pokémon, trainer ID and PID.
    /// </summary>
    public static string IdOf(PKM pk) => $"{BaseSpecies(pk):0000}-{pk.TID16:x4}{pk.SID16:x4}-{PidOf(pk):x8}";

    /// <summary>
    /// The first Pokémon of its family. OpenHome goes by the species' normal form (a cap Pikachu is Pichu's family too) and by every
    /// game's evolutions, where PKHeX's tree of one game misses the ones that game doesn't have (Mime Jr. in Sword, Scyther's Kleavor in Violet).
    /// </summary>
    private static ushort BaseSpecies(PKM pk)
    {
        var species = pk.Species;
        for (var i = 0; i < Trees.Length; i++)
        {
            var b = EvolutionTree.GetEvolutionTree(Trees[i]).GetBaseSpeciesForm(species, 0).Species;
            if (b != species) (species, i) = (b, -1);   // one step down: the rest may be in another game
        }
        return species;
    }
    private static readonly EntityContext[] Trees = [EntityContext.Gen9, EntityContext.Gen8a, EntityContext.Gen8b, EntityContext.Gen8, EntityContext.Gen9a, EntityContext.Gen7];

    /// <summary>
    /// The Pokémon as a new OpenHome file. <paramref name="met"/> is used when it has no met date (eggs, and every Pokémon before
    /// Diamond and Pearl), as OpenHome needs one; <paramref name="game"/> is the game it was read from, for Game Boy Pokémon.
    /// </summary>
    public static byte[] Create(PKM pk, DateOnly met, GameVersion game = default) => Pack(Sections(pk, met, game));

    private static List<(ushort Tag, byte[] Data)> Sections(PKM pk, DateOnly met, GameVersion game)
    {
        var tag = FormatTag(pk) ?? throw new NotSupportedException($"{pk.GetType().Name} can't go into OpenHome yet.");
        var list = new List<(ushort, byte[])> { ((ushort)Tag.Main, Main(pk, met)) };
        if (IsOld(pk)) OldMain(pk, list[0].Item2, game);
        if (GameSection(pk) is { } own) list.Add(((ushort)own.Tag, own.Data));
        if (IsOld(pk)) list.Add(((ushort)Tag.LearnedMoves, MovesSection(pk, null)));
        // the original, always at the size it has in the party
        var data = Original(pk);
        var original = new byte[2 + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(original, tag);
        data.CopyTo(original, 2);
        list.Add(((ushort)Tag.Original, original));
        return list;
    }

    /// <summary>
    /// Is this file that Pokémon? Event Pokémon with a fixed PID and trainer (the shiny Treasures of Ruin) have the same OpenHome
    /// name in every game that received them; only the encryption constant tells them apart. A Pokémon from before X and Y has none
    /// of its own, and Game Boy ones are matched by <see cref="GameBoyKey(PKM)"/>.
    /// </summary>
    public static bool IsSame(byte[] file, PKM pk)
    {
        if (pk.Format < 6 || Read(file) is not { } s) return true;
        if (s.FirstOrDefault(x => x.Tag == (ushort)Tag.Original).Data is { Length: >= 2 } o && U16(o, 0) < 6) return true;
        return BinaryPrimitives.ReadUInt32LittleEndian(s.First(x => x.Tag == (ushort)Tag.Main).Data.AsSpan(4)) == pk.EncryptionConstant;
    }

    /// <summary>
    /// <paramref name="existing"/> (a file ShinyForge added earlier) with the Pokémon's data as it is in the game now. What the
    /// user did in OpenHome stays: notes, tags, favorite, colour. Null when it must be left alone: OpenHome has put it in a
    /// save since (its own copy is then the newer one), or the game's copy has less experience.
    /// </summary>
    public static byte[]? Update(byte[] existing, PKM pk, DateOnly met, GameVersion game = default)
    {
        if (Read(existing) is not { } old || !IsSame(existing, pk)) return null;
        if (old.Any(s => s.Tag is (ushort)Tag.MostRecentSave or (ushort)Tag.PastHandlerV1 or (ushort)Tag.PastHandlerV2)) return null;
        var was = old.First(s => s.Tag == (ushort)Tag.Main).Data;
        if (BinaryPrimitives.ReadUInt32LittleEndian(was.AsSpan(16)) > pk.EXP) return null;
        var fresh = Sections(pk, met, game);
        var main = fresh[0].Data;
        if (pk is GBPKM)
        {
            // what isn't in the game but made up when it was added: PID, ability, nature
            was.AsSpan(0, 8).CopyTo(main);
            was.AsSpan(256, 4).CopyTo(main.AsSpan(256));
            was.AsSpan(32, 2).CopyTo(main.AsSpan(32));
        }
        if (pk.MetDate == null && pk.EggMetDate == null) was.AsSpan(125, 3).CopyTo(main.AsSpan(125));
        if (old.FirstOrDefault(s => s.Tag == (ushort)Tag.LearnedMoves).Data is { } moves && fresh.FindIndex(s => s.Tag == (ushort)Tag.LearnedMoves) is >= 0 and var at)
            fresh[at] = ((ushort)Tag.LearnedMoves, MovesSection(pk, moves));
        main[22] = (byte)((main[22] & ~0x18) | (was[22] & 0x18));   // favorite, shadow
        was.AsSpan(160, 4).CopyTo(main.AsSpan(160));                 // display colour
        was.AsSpan(223, 8).CopyTo(main.AsSpan(223));                 // in OpenHome since
        was.AsSpan(250, 10).CopyTo(main.AsSpan(250));                // its OpenHome name
        foreach (var s in old) if (fresh.All(f => f.Tag != s.Tag)) fresh.Add(s);
        return Pack(fresh);
    }

    /// <summary>A stored Pokémon's National Dex number and form; null when the file isn't one ShinyForge can read.</summary>
    public static (int Species, int Form)? DexOf(byte[] file) =>
        Read(file)?.First(s => s.Tag == (ushort)Tag.Main).Data is { } main ? (U16(main, 8), U16(main, 10)) : null;

    /// <summary>True for a file in the version ShinyForge writes.</summary>
    public static bool IsKnownFormat(byte[] file) => Read(file) != null;

    private static List<(ushort Tag, byte[] Data)>? Read(byte[] f)
    {
        if (f.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(f) != Magic || U16(f, 4) != Version) return null;
        var list = new List<(ushort, byte[])>();
        for (int i = 0, n = U16(f, 6); i < n; i++)
        {
            var at = 8 + i * 6;
            if (at + 6 > f.Length) return null;
            int offset = U16(f, at + 2), length = U16(f, at + 4);
            if (offset + length > f.Length) return null;
            list.Add((U16(f, at), f.AsSpan(offset, length).ToArray()));
        }
        return list.Any(s => s.Item1 == (ushort)Tag.Main && s.Item2.Length >= MainSize) ? list : null;
    }

    private static ushort U16(byte[] b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at));

    private static byte[] Pack(List<(ushort Tag, byte[] Data)> sections)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Magic); w.Write(Version); w.Write((ushort)sections.Count);
        var offset = 8 + 6 * sections.Count;
        foreach (var (tag, data) in sections)
        {
            w.Write(tag); w.Write(checked((ushort)offset)); w.Write(checked((ushort)data.Length));
            offset += data.Length;
        }
        foreach (var (_, data) in sections) w.Write(data);
        return ms.ToArray();
    }

    /// <summary>The data only the Pokémon's own games have (Tera Type, Gigantamax, effort levels, learned TMs...).</summary>
    private static (Tag Tag, byte[] Data)? GameSection(PKM pk)
    {
        var d = pk.Data;
        switch (pk)
        {
            case GBPKM gb: return (Tag.GameBoy, GameBoySection(gb));
            case PK4 or PK5: return (Tag.Gen45, Gen45Section(pk));
            case PK6 or PK7 or PB7:
            {
                var s = new byte[33];
                if (pk is not PB7)
                {
                    if (pk is PK6) { s[0] = d[0x16]; s[1] = d[0x17]; }   // training bag
                    d.Slice(0x2C, 4).CopyTo(s.AsSpan(2));                 // super training
                    s[6] = d[0x3A];
                    // OpenHome reads these two flags one bit higher in a .pk6
                    s[7] = (byte)((d[0x72] >> (pk is PK6 ? 1 : 0)) & 3);
                    s[8] = d[0xE0]; s[9] = d[0xE1];                       // country, region
                    d.Slice(0x94, 10).CopyTo(s.AsSpan(10));               // where it has been
                }
                if (pk is not PK6) s[20] = d[0x2A];                       // Poké Pelago
                if (pk is PB7) for (var i = 0; i < 6; i++) s[21 + i * 2] = d[0x24 + i];   // awakening values
                return (Tag.Gen67, s);
            }
            case PK8:
            {
                var s = new byte[20];
                s[0] = (byte)(d[0x16] >> 4 & 1);                          // Gigantamax
                s[1] = d[0x90];
                d.Slice(0x98, 4).CopyTo(s.AsSpan(2));
                d.Slice(0x127, 14).CopyTo(s.AsSpan(6));                   // TRs used
                return (Tag.SwordShield, s);
            }
            case PA8:
            {
                var s = new byte[44];
                d.Slice(0xA4, 6).CopyTo(s);                               // effort levels
                d.Slice(0x3E, 2).CopyTo(s.AsSpan(6));                     // alpha move
                d.Slice(0x13F, 14).CopyTo(s.AsSpan(8));
                d.Slice(0x155, 16).CopyTo(s.AsSpan(22));                  // tutored, mastered moves
                s[38] = (byte)((d[0x16] >> 5 & 1) | (d[0x16] >> 5 & 2) | (d[0x22] << 1 & 4));   // alpha, noble, unknown
                s[39] = d[0xF3];
                d.Slice(0xA0, 4).CopyTo(s.AsSpan(40));
                return (Tag.LegendsArceus, s);
            }
            case PK9:
            {
                var s = new byte[37];
                s[0] = d[0x94]; s[1] = d[0x95];                           // Tera Types
                d.Slice(0x12F, 22).CopyTo(s.AsSpan(2));                   // TMs
                d.Slice(0x4B, 13).CopyTo(s.AsSpan(24));
                return (Tag.ScarletViolet, s);
            }
            case PA9:
            {
                var s = new byte[83];
                d.Slice(0x12F, 25).CopyTo(s);                             // TMs
                d.Slice(0x4B, 13).CopyTo(s.AsSpan(25));
                d.Slice(0xD6, 33).CopyTo(s.AsSpan(38));                   // plus moves
                d.Slice(0x94, 12).CopyTo(s.AsSpan(71));
                return (Tag.LegendsZa, s);
            }
            default: return null;
        }
    }

    private static byte[] Main(PKM pk, DateOnly noMetDate)
    {
        var m = new byte[MainSize];
        var d = pk.Data;
        void W16(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(m.AsSpan(at), (ushort)v);
        void W32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(m.AsSpan(at), v);
        void Text(int at, string s) => Encoding.Unicode.GetBytes(s.Length > 12 ? s[..12] : s).CopyTo(m, at);
        void Date(int at, DateOnly x) { m[at] = (byte)(x.Year - 2000); m[at + 1] = (byte)x.Month; m[at + 2] = (byte)x.Day; }

        W32(0, pk.PID);
        W32(4, pk.EncryptionConstant);
        W16(8, pk.Species);
        // Omega Ruby / Alpha Sapphire's Cosplay Pikachu aren't forms anywhere else: OpenHome keeps them apart
        var cosplay = pk is PK6 { Species: (int)Species.Pikachu, Form: > 0 and <= 6 };
        W16(10, cosplay ? 0 : pk.Form);
        if (cosplay) m[264] = pk.Form;
        W16(12, pk.TID16);
        W16(14, pk.SID16);
        W32(16, pk.EXP);
        W16(20, pk.Ability);
        m[22] = (byte)((pk.AbilityNumber is 1 or 2 or 4 ? pk.AbilityNumber : 1)
                       | (pk is IFavorite { IsFavorite: true } ? 8 : 0)
                       | (pk.FatefulEncounter ? 32 : 0) | (pk.OriginalTrainerGender == 1 ? 64 : 0));

        // Pokémon HOME marks a Pokémon from a later game in Sword/Shield with a met location that says which game it's from
        var (origin, metAt, eggAt) = ((int)pk.Version, (int)pk.MetLocation, (int)pk.EggLocation);
        if (pk is PK8 && metAt is >= 59996 and <= 60000)
        {
            if (eggAt == 65534) eggAt = 60001;
            (origin, metAt) = metAt switch
            {
                59996 => ((int)GameVersion.VL, 2), 59997 => ((int)GameVersion.SL, 2), 59998 => ((int)GameVersion.SP, 345),
                59999 => ((int)GameVersion.BD, 345), _ => ((int)GameVersion.PLA, 2),
            };
        }
        if (pk is PB8 && eggAt == 0xFFFF) eggAt = 0;   // Brilliant Diamond / Shining Pearl's "none"
        m[24] = (byte)origin;
        if (pk is IBattleVersion bv) m[25] = (byte)bv.BattleVersion;

        var marks = 0;
        for (var i = 0; pk is IAppliedMarkings am && i < am.MarkingCount; i++)
            marks |= (pk is IAppliedMarkings<MarkingColor> c ? (int)c.GetMarking(i) : pk is IAppliedMarkings<bool> b && b.GetMarking(i) ? 1 : 0) << (i * 2);
        W16(26, marks);
        m[29] = pk.Ball;
        m[32] = (byte)pk.Nature;
        m[33] = (byte)pk.StatAlignment;   // the mint's nature
        m[34] = pk.Gender;
        W16(36, pk.HeldItem);
        m[38] = (byte)pk.EV_HP; m[39] = (byte)pk.EV_ATK; m[40] = (byte)pk.EV_DEF;
        m[41] = (byte)pk.EV_SPE; m[42] = (byte)pk.EV_SPA; m[43] = (byte)pk.EV_SPD;
        if (pk is IContestStatsReadOnly cs)
        {
            m[44] = cs.ContestCool; m[45] = cs.ContestBeauty; m[46] = cs.ContestCute;
            m[47] = cs.ContestSmart; m[48] = cs.ContestTough; m[49] = cs.ContestSheen;
        }
        if (pk is not (PK9 or PA9)) m[50] = (byte)(pk.PokerusStrain << 4 | pk.PokerusDays);

        // ribbons and marks: OpenHome's own 6 bytes for old ribbons come first, then the games' ribbon numbers in order
        if (pk is PK6 or PK7)
        {
            d.Slice(0x30, 7).CopyTo(m.AsSpan(60));
            m[52] = d[0x38]; m[53] = d[0x39];
        }
        else if (pk is not PB7 && !IsOld(pk))
        {
            d.Slice(0x34, 8).CopyTo(m.AsSpan(60));
            d.Slice(0x40, 6).CopyTo(m.AsSpan(68));
            m[52] = d[0x3C]; m[53] = d[0x3D];
        }
        if (pk is IAlpha { IsAlpha: true }) { const int mark = (int)RibbonIndex.MarkAlpha; m[60 + mark / 8] |= 1 << (mark % 8); }
        if (pk is ISociability so) W32(76, so.Sociability);
        if (pk is IScaledSize z) { m[80] = z.HeightScalar; m[81] = z.WeightScalar; }
        m[82] = pk switch { IScaledSize3 z3 => z3.Scale, PK6 => 127, _ => m[80] };   // no scale of its own: its height, as in Pokémon HOME

        ReadOnlySpan<ushort> moves = [pk.Move1, pk.Move2, pk.Move3, pk.Move4];
        ReadOnlySpan<int> pp = [pk.Move1_PP, pk.Move2_PP, pk.Move3_PP, pk.Move4_PP], ups = [pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps];
        ReadOnlySpan<ushort> relearn = [pk.RelearnMove1, pk.RelearnMove2, pk.RelearnMove3, pk.RelearnMove4];
        for (var i = 0; i < 4; i++)
        {
            W16(84 + i * 2, moves[i]);
            m[92 + i] = Pp(pk.Context, moves[i], pp[i], ups[i]);
            m[134 + i] = (byte)ups[i];
            W16(138 + i * 2, relearn[i]);
        }
        Text(96, pk.Nickname);
        if (pk.EggMetDate is { } egg) Date(122, egg);
        Date(125, pk.MetDate ?? pk.EggMetDate ?? noMetDate);
        m[128] = pk.MetLevel;
        W16(129, eggAt);
        W16(131, metAt);
        W32(148, (uint)(pk.IV_HP | pk.IV_ATK << 5 | pk.IV_DEF << 10 | pk.IV_SPE << 15 | pk.IV_SPA << 20 | pk.IV_SPD << 25)
                 | (pk.IsEgg ? 1u << 30 : 0) | (pk.IsNicknamed ? 1u << 31 : 0));
        if (pk is IHyperTrain h) m[153] = h.HyperTrainFlags;
        if (pk is IHomeTrack t)
        {
            // OpenHome reads the tracker of these three formats back to front, and writes it back the same way
            if (pk is PB8 or PA8 or PA9) BinaryPrimitives.WriteUInt64BigEndian(m.AsSpan(172), t.Tracker);
            else BinaryPrimitives.WriteUInt64LittleEndian(m.AsSpan(172), t.Tracker);
        }

        if (pk.HandlingTrainerName is { Length: > 0 } handler)
        {
            Text(184, handler);
            if (pk is IHandlerLanguage hl) m[211] = hl.HandlingTrainerLanguage;
            m[212] = (byte)(pk.CurrentHandler & 1);
            m[216] = pk.HandlingTrainerFriendship;
            m[234] = (byte)((pk.HandlingTrainerGender & 1) << 7);
            if (pk is IMemoryHT mh)
            {
                m[217] = mh.HandlingTrainerMemoryIntensity; m[218] = mh.HandlingTrainerMemory; m[219] = mh.HandlingTrainerMemoryFeeling;
                W16(220, mh.HandlingTrainerMemoryVariable);
            }
            if (pk is IAffection ah) m[222] = ah.HandlingTrainerAffection;
        }
        BinaryPrimitives.WriteInt64LittleEndian(m.AsSpan(223), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        if (pk is IObedienceLevel ob) m[233] = ob.ObedienceLevel;
        if (pk is IFullnessEnjoyment fe) { m[235] = fe.Fullness; m[236] = fe.Enjoyment; }
        if (pk is PK6 or PK7) m[240] = d[0xE2];   // console region
        m[242] = (byte)pk.Language;
        if (pk is IFormArgument fa) W32(244, fa.FormArgument);
        m[248] = pk is IRibbonSetAffixed ra ? (byte)ra.AffixedRibbon : (byte)0xFF;
        W16(250, BaseSpecies(pk));
        W16(252, pk.TID16);
        W16(254, pk.SID16);
        W32(256, pk.PID);
        Text(272, pk.OriginalTrainerName);
        m[298] = pk.OriginalTrainerFriendship;
        if (pk is IMemoryOT mo and not PA8)
        {
            m[299] = mo.OriginalTrainerMemoryIntensity; m[300] = mo.OriginalTrainerMemory;
            W16(301, mo.OriginalTrainerMemoryVariable); m[303] = mo.OriginalTrainerMemoryFeeling;
        }
        if (pk is IAffection ao) m[304] = ao.OriginalTrainerAffection;
        return m;
    }

    /// <summary>A move's PP the way OpenHome stores it: Scarlet/Violet's maximum less the PP that are missing.</summary>
    private static byte Pp(EntityContext context, ushort move, int pp, int ups)
    {
        if (move == 0) return 0;
        int here = MoveInfo.GetPP(context, move), there = MoveInfo.GetPP(EntityContext.Gen9, move);
        if (here == 0 || there == 0) return (byte)pp;
        // the Game Boy games give a move with 40 PP one less for each PP Up
        var most = here == 40 && context is (EntityContext.Gen1 or EntityContext.Gen2) ? 40 + ups * 7 : here * (5 + ups) / 5;
        return (byte)Math.Clamp(pp + there * (5 + ups) / 5 - most, 0, 255);
    }
}

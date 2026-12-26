using System.Buffers.Binary;
using System.ComponentModel;
using System.Text.Json;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.EncounterBot;

/// <summary>The three Crown Tundra dens whose raids can be an Antique Sinistea.</summary>
public enum AntiqueDenPlace { Old_Cemetery, Giants_Bed, Ballimere_Lake }

/// <summary>The shiny Antique Sinistea bot's choices.</summary>
public sealed class AntiqueDenSettings : IBotStateSettings
{
    bool IBotStateSettings.ScreenOff => false;
    private const string Hunt = nameof(Hunt), Raid = nameof(Raid);
    public override string ToString() => "Shiny Antique Sinistea settings";

    [Category(Hunt), Description("How many shiny Antique Sinistea to catch before the bot stops.")]
    public int HowMany { get; set; } = 2;

    [Category(Hunt), Description("The den you stand in front of. The bot checks it when it collects the Watts, and corrects it if it's another one of the three.")]
    public AntiqueDenPlace Den { get; set; } = AntiqueDenPlace.Old_Cemetery;

    [Category(Hunt), Description("Also take a shiny Antique Polteageist (only in 5-star raids of a purple beam). It counts as one of them.")]
    public bool PolteageistToo { get; set; }

    [Category(Hunt), Description("Throw in a Wishing Piece when the den has no beam. The game saves by itself when that happens.")]
    public bool UseWishingPieces { get; set; } = true;

    [Category(Raid), Description("Fight the raid and catch the Pokémon. Off = the bot saves in front of the shiny raid and stops, so you can do it yourself. Then press Start again.")]
    public bool FightAndCatch { get; set; } = true;
}

/// <summary>One den as the game keeps it in memory: 0x18 bytes.</summary>
public readonly record struct DenState(ulong Seed, int Stars, int Roll, int Type, int Flags)
{
    public const int Size = 0x18;
    public static DenState From(ReadOnlySpan<byte> d) => new(BinaryPrimitives.ReadUInt64LittleEndian(d[8..]), d[0x10], d[0x11], d[0x12], d[0x13]);

    public bool Active => Type > 0;
    /// <summary>A purple beam.</summary>
    public bool Rare => Active && (Type & 1) == 0;
    public bool WattsTaken => (Flags & 1) != 0;
    public bool Event => Active && (Flags & 2) != 0;
}

/// <summary>
/// What is known about these raids. A den's seed goes up by the same number every day, so which day is shiny is certain; which
/// Pokémon it is (stars and a roll from 1 to 100) is only decided three days ahead.
/// Chances and den numbers: the game's own tables, as in pkTeraRaid and PKHeX_Raid_Plugin (both list the same three dens).
/// </summary>
public static class AntiqueDens
{
    /// <summary>What a den's seed goes up by each day.</summary>
    public const ulong Day = 0x82A2B175229D6A5B;
    /// <summary>The Pokémon of the day is decided this many days ahead.</summary>
    public const int Locked = 3;

    // Sword / Shield 1.3.2: the Crown Tundra's dens
    private const uint CrownTundra = 0x450C9F40;
    public static uint Offset(AntiqueDenPlace place) => CrownTundra + DenState.Size * (place switch
    {
        AntiqueDenPlace.Giants_Bed => 14u,
        AntiqueDenPlace.Old_Cemetery => 33u,
        _ => 79u,
    });

    public static string Name(AntiqueDenPlace place) => place switch
    {
        AntiqueDenPlace.Giants_Bed => "Giant's Bed",
        AntiqueDenPlace.Old_Cemetery => "Old Cemetery",
        _ => "Ballimere Lake",
    };

    /// <summary>The rolls that give the Antique Form, by stars (0 = one star). The same in Sword and Shield.</summary>
    private static readonly (int From, int To)[]
        Common = { (0, -1), (0, -1), (98, 100), (97, 100), (96, 100) },
        Purple = { (100, 100), (98, 100), (96, 100), (94, 100), (77, 85) };

    /// <summary>The Antique Pokémon of this raid (Sinistea or Polteageist), or none.</summary>
    public static Species Antique(DenState d)
    {
        if (!d.Active || d.Event || d.Stars is < 0 or > 4) return Species.None;
        var (from, to) = (d.Rare ? Purple : Common)[d.Stars];
        if (d.Roll < from || d.Roll > to) return Species.None;
        return d.Rare && d.Stars == 4 ? Species.Polteageist : Species.Sinistea;
    }

    /// <summary>Whether a raid with this seed is shiny (the raid's own trainer ID decides, so it's the same for everyone).</summary>
    public static bool IsShiny(ulong seed)
    {
        var rng = new Xoroshiro128Plus(seed);
        rng.NextInt();                           // encryption constant
        var id = (uint)rng.NextInt();
        var pid = (uint)rng.NextInt();
        var x = id ^ pid;
        return ((x >> 16) ^ (x & 0xFFFF)) < 16;
    }

    /// <summary>The den's seed after so many days (fewer than 0 = before).</summary>
    public static ulong Later(ulong seed, int days) => unchecked(seed + Day * (ulong)(long)days);

    /// <summary>Days until the first shiny raid that is at least <paramref name="from"/> days away.</summary>
    public static int DaysToShiny(ulong seed, int from)
    {
        for (var i = from; i < 1_000_000; i++)
            if (IsShiny(Later(seed, i))) return i;
        throw new InvalidOperationException("No shiny raid found.");
    }

    /// <summary>Days from one seed to another, or -1 when it isn't within <paramref name="max"/> days.</summary>
    public static int DaysBetween(ulong from, ulong to, int max)
    {
        for (var i = 0; i <= max; i++, from = Later(from, 1))
            if (from == to) return i;
        return -1;
    }

    public static bool IsAntique(PKM pk) => pk is { Species: (ushort)Species.Sinistea or (ushort)Species.Polteageist, Form: 1 };
}

/// <summary>Where the hunt is, kept in EncounterBot\Dens so that it goes on after a stop, a dropped connection or a restart.</summary>
public sealed class AntiqueDenSession
{
    public bool Done { get; set; }
    public int Caught { get; set; }
    /// <summary>The save in front of a shiny Antique raid; the raid isn't over yet.</summary>
    public bool InRaid { get; set; }
    /// <summary>The save a restart goes back to: its seed (0 = none) and the console's time when it was made.</summary>
    public ulong SavedSeed { get; set; }
    public long SavedTime { get; set; }
    /// <summary>The seed of the shiny raid that's being rolled for.</summary>
    public ulong Target { get; set; }
    /// <summary>The shiny Antique ones that were there before the raid.</summary>
    public HashSet<ulong> Before { get; set; } = new();

    internal static string Folder => Path.Combine(EncounterBotService.Folder, "Dens");
    private string _path = "";

    public static AntiqueDenSession Open(string name)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name + ".json");
        AntiqueDenSession? s = null;
        if (File.Exists(path))
            try { s = JsonSerializer.Deserialize<AntiqueDenSession>(File.ReadAllText(path)); }
            catch (JsonException e) { AppPaths.Log("Antique Sinistea: the saved hunt was unreadable, a new one starts: " + e.Message); }
        if (s is not { Done: false }) s = new AntiqueDenSession();
        s._path = path;
        return s;
    }

    public void Forget() => (InRaid, SavedSeed, SavedTime, Target) = (false, 0, 0, 0);
    public void Save() { if (_path.Length > 0) SafeFile.WriteAllText(_path, JsonSerializer.Serialize(this)); }
}

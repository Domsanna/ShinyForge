using System.Text.Json;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.EncounterBot;

/// <summary>
/// What the egg box program knows about its run, kept in EncounterBot\Eggs so that it goes on counting after a stop, a dropped
/// connection or a restart: which eggs are new, and which Pokémon and eggs were there before.
/// </summary>
public sealed class EggSession
{
    /// <summary>The eggs are collected; the next start is a new run.</summary>
    public bool Done { get; set; }
    /// <summary>From versions that also hatched: 0 = collecting. What was past that isn't gone on with.</summary>
    public int At { get; set; }
    /// <summary>Every Pokémon and egg that was there before the first egg was collected.</summary>
    public HashSet<ulong> Before { get; set; } = new();
    /// <summary>The eggs this run collected (the key stays the same when they hatch).</summary>
    public HashSet<ulong> Mine { get; set; } = new();
    /// <summary>How many eggs were collected (can be more than <see cref="Mine"/>: two eggs can be exact copies).</summary>
    public int Collected { get; set; }
    /// <summary>The eggs already seen hatched in the party, so that none is announced twice.</summary>
    public HashSet<ulong> Seen { get; set; } = new();
    /// <summary>The cheat was seen at work in the game's memory.</summary>
    public bool CheatSeen { get; set; }

    /// <summary>A Pokémon's encryption constant and PID: they don't change when it hatches or moves.</summary>
    public static ulong Key(PKM pk) => (ulong)pk.EncryptionConstant << 32 | pk.PID;
    public bool IsMine(PKM pk) => Mine.Contains(Key(pk)) && !Before.Contains(Key(pk));

    internal static string Folder => Path.Combine(EncounterBotService.Folder, "Eggs");
    private string _path = "";

    /// <summary>The unfinished run of this game and trainer, or a new one.</summary>
    public static EggSession Open(string name)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name + ".json");
        EggSession? s = null;
        if (File.Exists(path))
            try { s = JsonSerializer.Deserialize<EggSession>(File.ReadAllText(path)); }
            catch (JsonException e) { AppPaths.Log("Egg boxes: the saved run was unreadable, a new one starts: " + e.Message); }
        if (s is not { Done: false, At: 0 }) s = new EggSession();
        s._path = path;
        return s;
    }

    public void Restart()
    {
        (Collected, CheatSeen) = (0, false);
        Before.Clear(); Mine.Clear(); Seen.Clear();
    }

    public void Save() { if (_path.Length > 0) SafeFile.WriteAllText(_path, JsonSerializer.Serialize(this)); }
}

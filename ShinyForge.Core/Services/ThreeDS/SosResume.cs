using System.Text.Json;

namespace ShinyForge.Services.ThreeDS;

/// <summary>
/// What the SOS bot had done in a battle, kept on disk so a chain that was stopped (by hand, or by closing ShinyForge) goes on
/// where it was. The game is always read first; this only fills in what the game doesn't show: which set-up moves were used,
/// whether Imprison is in effect, the order of the battle's Pokémon screen, which helpers were checked and a chain past 255.
/// It belongs to one wild Pokémon (<see cref="Caller"/>): another battle never uses it.
/// </summary>
public sealed class SosResume
{
    public string Caller { get; set; } = "";
    public int Chain { get; set; }
    public bool SkillDone { get; set; }
    public bool GiveDone { get; set; }
    /// <summary>The party slot in battle, and the battle's Pokémon screen (position → party slot).</summary>
    public int Active { get; set; }
    public int[] Order { get; set; } = Array.Empty<int>();
    public bool Swiped { get; set; }
    public bool Imprisoned { get; set; }
    /// <summary>Imprison's PP before it was chosen, when it still has to be checked (-1 = nothing to check).</summary>
    public int ImprisonPp { get; set; } = -1;
    /// <summary>The helpers in memory that were checked already.</summary>
    public List<string> Seen { get; set; } = new();

    /// <summary>The real chain from the noted one and the game's one-byte counter: past 255 it stands still on Ultra Sun / Ultra
    /// Moon and starts over from 0 on Sun / Moon. Null when they don't fit together (the counter is lower than noted).</summary>
    public static int? RealChain(int noted, int counter, bool rollsOver)
    {
        if (!rollsOver) return counter < Math.Min(noted, SosChain7.GameChainTop) ? null : Math.Max(noted, counter);
        int more = ((counter - noted) % 256 + 256) % 256;
        return more > 100 ? null : noted + more;   // a few more called while the bot was stopped; nearly a whole round = it went back
    }

    /// <summary>The note for this wild Pokémon's battle with its chain brought up to date, or null (none, another battle, or a
    /// chain lower than noted).</summary>
    public static SosResume? Load(string? file, string caller, int counter, bool rollsOver)
    {
        if (file == null) return null;
        try
        {
            if (!File.Exists(file) || JsonSerializer.Deserialize<SosResume>(File.ReadAllText(file)) is not { } r || r.Caller != caller) return null;
            if (RealChain(r.Chain, counter, rollsOver) is not { } chain) return null;
            r.Chain = chain;
            return r;
        }
        catch { return null; }
    }

    public static bool IsOrder(IReadOnlyList<int>? order) => order is { Count: 6 } && order.OrderBy(x => x).SequenceEqual(Enumerable.Range(0, 6));
}

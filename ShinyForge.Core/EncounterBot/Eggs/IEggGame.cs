using PKHeX.Core;

namespace ShinyForge.EncounterBot;

/// <summary>How long a game's menus take, in ms (Pokémon Automation's tested values, a little longer for WiFi).</summary>
public sealed record EggTimings(int Scroll, int OpenMenu, int ToPokemon, int ToBoxes, int BoxMenu, int PickUp, int ChangeBox, int LeaveBoxes);

/// <summary>What the egg box program needs from a game. Reads throw <see cref="IOException"/> rather than answer "empty" when they fail.</summary>
public interface IEggGame
{
    string RunName { get; }
    int Boxes { get; }
    EggTimings Timings { get; }
    EggBoxSettings Settings { get; }

    Task<List<PKM>> ReadParty(CancellationToken token);
    /// <summary>The 30 slots of a box; null = empty.</summary>
    Task<PKM?[]> ReadBox(int box, CancellationToken token);
    /// <summary>The open box (it changes the moment R or L is pressed in the boxes) or the one the PC opens on; null when the game's memory doesn't say.</summary>
    Task<int?> CurrentBox(CancellationToken token);
    Task<bool> InOverworld(CancellationToken token);
    /// <summary>
    /// Whether an egg waits at the Nursery, for a game that has to be walked in before each egg (<see cref="WalkLap"/> must then stay
    /// beside the person who hands them out); null = the game doesn't need it, A alone is enough.
    /// </summary>
    Task<bool?> EggReady(CancellationToken token);
    /// <summary>Changes the nursery's egg data for a moment and puts it back: true when something (the cheat) rewrote it.</summary>
    Task<bool> CheatIsWriting(CancellationToken token);
    /// <summary>One lap of walking (a second or two), pressing through what a hatching egg shows. Only for a game with <see cref="EggReady"/>.</summary>
    Task WalkLap(CancellationToken token) => Task.CompletedTask;

    /// <summary>Back to the person who hands out the eggs, when a hatching egg cut a lap short and left the character beside them.</summary>
    Task BackToNursery(CancellationToken token) => Task.CompletedTask;

    void Hatched(PKM pk);
    void KeptShiny(PKM pk);
}

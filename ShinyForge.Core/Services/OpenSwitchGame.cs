using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// The game ShinyForge last saw running on the Switch, for reads nobody asked for (achievements, live monitoring).
/// Every sys-botbase command attaches to the running game, asking which one runs too, and doing that while a game with a cheat file
/// starts can crash the whole Switch (see <see cref="EncounterBot.GameLaunch"/>). So a timer can't look whether a game is open: it only
/// reads a game that was seen running a short while ago, and stops as soon as something else (or nothing) was seen.
/// </summary>
public static class OpenSwitchGame
{
    /// <summary>Longer than the slowest timer that reads by itself, short enough to forget the game when the PC slept.</summary>
    public static readonly TimeSpan Remembered = TimeSpan.FromMinutes(20);
    private static readonly object Gate = new();
    private static string? _title;
    private static DateTime _seen;

    /// <summary>For the self-test.</summary>
    internal static Func<DateTime> Now = () => DateTime.UtcNow;

    /// <summary>What the Switch answered (null = no game, or it can't be told any more).</summary>
    public static void Saw(string? titleId) { lock (Gate) (_title, _seen) = (titleId, Now()); }

    /// <summary>The game is still in use (a hunt is running in it): don't forget it.</summary>
    public static void StillOpen(Game game) { lock (Gate) if (IsOpen(game)) _seen = Now(); }

    public static bool IsOpen(Game game, TimeSpan? within = null) => SwitchGameLauncher.TitleIds(game).Any(t => IsOpen(t, within ?? Remembered));

    public static bool IsOpen(string titleId, TimeSpan within)
    {
        lock (Gate) return titleId.Equals(_title, StringComparison.OrdinalIgnoreCase) && Now() - _seen < within;
    }
}

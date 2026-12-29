using static ShinyForge.EncounterBot.SwitchButton;

namespace ShinyForge.EncounterBot;

/// <summary>
/// Opens the closed game from the HOME menu, and sends nothing to the Switch while it starts. sys-botbase attaches to the game for
/// every command, also for a button. When it does that while Atmosphère's cheat manager (dmnt) attaches to load a cheat file, dmnt
/// aborts and the whole Switch goes down (2026-12-29, 010000000000000d, std::abort).
/// Which press starts the game depends on the Switch: some ask for the user, an update or the DLC first, some don't. So every press
/// is followed by the quiet time until the same one has started the game twice in a row; the ones before it are quick from then on.
/// </summary>
public sealed class GameLaunch
{
    /// <summary>How long nothing is sent after a press that can start the game.</summary>
    public const int QuietMs = 10_000;
    private const int Tries = 8;
    private int _last = -1, _known;

    /// <param name="press">Presses a button, without waiting after it.</param>
    /// <returns>false when the game didn't open.</returns>
    public async Task<bool> Open(TimingSettings timing, Func<SwitchButton, Task> press, Func<Task<bool>> running, CancellationToken token)
    {
        // Update prompt -> user -> DLC check -> "can't use the DLC". In the first and the last one, the button to start is above.
        for (var i = 0; i < Tries; i++)
        {
            token.ThrowIfCancellationRequested();
            if (i > (timing.AvoidSystemUpdate ? 2 : 1) || (i == 1 && timing.AvoidSystemUpdate))
            {
                await press(DUP).ConfigureAwait(false);
                await EggInput.Wait(600, token).ConfigureAwait(false);
            }
            await press(A).ConfigureAwait(false);
            if (i < _known)
            {
                await EggInput.Wait(1200 + timing.ExtraTimeLoadProfile + (i > 0 ? timing.ExtraTimeCheckDLC : 0), token).ConfigureAwait(false);
                continue;
            }
            // not cut short by Stop: letting go of the controller is a command too
            await EggInput.Wait(QuietMs + Math.Max(0, timing.ExtraTimeCheckDLC), CancellationToken.None).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!await running().ConfigureAwait(false)) continue;
            (_known, _last) = (_last == i ? i : 0, i);
            return true;
        }
        (_known, _last) = (0, -1);
        return false;
    }
}

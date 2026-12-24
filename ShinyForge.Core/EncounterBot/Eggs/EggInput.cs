using static ShinyForge.EncounterBot.SwitchButton;

namespace ShinyForge.EncounterBot;

/// <summary>Button presses for the egg box program: held long enough not to get lost, with the user's extra time added.</summary>
public sealed class EggInput
{
    /// <summary>Makes every wait shorter (the self test plays against a made-up Switch).</summary>
    internal static double Speed { get; set; } = 1;

    /// <summary>The same for spins, where a PC that's busy for a moment must not change the outcome of the test.</summary>
    internal static double SpinSpeed { get; set; } = 1;

    private const int HoldMs = 110;
    private readonly PokeRoutineExecutorBase _bot;
    private readonly int _extra;
    public EggInput(PokeRoutineExecutorBase bot, int extraMs) => (_bot, _extra) = (bot, Math.Max(0, extraMs));

    public static Task Wait(int ms, CancellationToken token) => Task.Delay((int)(ms * Speed), token);

    public async Task Press(SwitchButton b, int wait, CancellationToken token, int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            await _bot.Connection.SendAsync(SwitchCommand.Hold(b), token).ConfigureAwait(false);
            try { await Wait(HoldMs, token).ConfigureAwait(false); }
            finally { await _bot.Connection.SendAsync(SwitchCommand.Release(b), CancellationToken.None).ConfigureAwait(false); }
            await Wait(wait + _extra, token).ConfigureAwait(false);
        }
    }

    /// <summary>Holds a stick for a time, pressing <paramref name="mash"/> meanwhile, and lets go of it.</summary>
    public async Task Walk(short x, short y, int ms, CancellationToken token, SwitchButton? mash = null, SwitchStick stick = SwitchStick.LEFT)
    {
        try
        {
            await _bot.Connection.SendAsync($"setStick {stick} {x} {y}", token).ConfigureAwait(false);
            if (mash is { } b)
            {
                await Press(b, 0, token).ConfigureAwait(false);
                ms -= HoldMs + _extra;
            }
            if (ms > 0) await Wait(ms, token).ConfigureAwait(false);
        }
        finally { await _bot.Connection.SendAsync($"setStick {stick} 0 0", CancellationToken.None).ConfigureAwait(false); }
    }

    /// <summary>
    /// Turns the left stick round and round, so the character spins on the spot. The time is measured, not added up: the commands
    /// take a moment of their own over WiFi, and how long the spin lasts decides what a Milcery becomes.
    /// </summary>
    public async Task Spin(bool clockwise, int ms, CancellationToken token)
    {
        const int steps = 12, stepMs = 45, far = 30000;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            for (var i = 0; clock.Elapsed.TotalMilliseconds < ms * SpinSpeed; i++)
            {
                var a = 2 * Math.PI * (i % steps) / steps * (clockwise ? 1 : -1);      // from the top; to the right is clockwise
                await _bot.Connection.SendAsync($"setStick {SwitchStick.LEFT} {(int)(far * Math.Sin(a))} {(int)(far * Math.Cos(a))}", token).ConfigureAwait(false);
                await Task.Delay((int)(stepMs * SpinSpeed), token).ConfigureAwait(false);
            }
        }
        finally { await _bot.Connection.SendAsync($"setStick {SwitchStick.LEFT} 0 0", CancellationToken.None).ConfigureAwait(false); }
    }
}

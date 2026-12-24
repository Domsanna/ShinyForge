using PKHeX.Core;
using ShinyForge.Services;

namespace ShinyForge.EncounterBot;

/// <summary>Memory reads for the egg box program. "Couldn't be read" is never taken for "empty": it throws <see cref="IOException"/>.</summary>
internal static class EggMemory
{
    public const int Stored = 0x148;

    /// <summary>A slot's Pokémon (null = empty). False when it's neither: the game is writing it right now, or it's the wrong place.</summary>
    public static bool Slot(byte[] d, int at, Func<byte[], PKM> make, out PKM? pk)
    {
        pk = null;
        if (at + Stored > d.Length) return false;
        var p = make(d.AsSpan(at, Stored).ToArray());
        if (p.Species == 0) return true;
        if (p.Species > (ushort)Species.MAX_COUNT || !p.ChecksumValid) return false;
        pk = p;
        return true;
    }

    /// <summary>Repeats a read until it makes sense (null = not yet), for about two seconds.</summary>
    public static async Task<T> Settled<T>(Func<T?> read, string what, CancellationToken token) where T : class
    {
        for (var i = 0; ; i++)
        {
            token.ThrowIfCancellationRequested();
            if (read() is { } ok) return ok;
            if (i == 12) throw new IOException($"Couldn't read {what} from the game's memory. Is your save loaded?");
            await EggInput.Wait(150, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether something keeps writing to these places: each is changed a little, and after a moment looked at again. What
    /// nobody rewrote is put back, also when the program is stopped meanwhile.
    /// </summary>
    public static async Task<bool> Rewrites(IReadOnlyList<(Func<byte[]?> Read, Action<byte[]> Write)> places, CancellationToken token)
    {
        var changed = new List<(int At, byte[] Was, byte[] Now)>();
        var rewritten = false;
        try
        {
            for (var i = 0; i < places.Count; i++)
            {
                // a zero stays: "no egg is waiting" must not become "an egg is waiting"
                if (places[i].Read() is not { } was || was.All(b => b == 0)) continue;
                var now = was.ToArray();
                now[0] ^= 1;
                changed.Add((i, was, now));
                places[i].Write(now);
            }
            await EggInput.Wait(700, token).ConfigureAwait(false);
        }
        finally
        {
            foreach (var (i, was, now) in changed)
            {
                if (places[i].Read() is not { } seen) continue;
                if (seen.SequenceEqual(now)) places[i].Write(was);
                else rewritten = true;
            }
        }
        return rewritten;
    }

    /// <summary>
    /// The part both games share: hardware set up, the program run, and whatever happens the stick
    /// and the controller let go. Errors go on to <see cref="EncounterBotService"/>, which reconnects when the connection dropped.
    /// </summary>
    public static async Task Play(PokeRoutineExecutorBase bot, IEggGame game, int extraMs, Func<Task> identify, Action<string> done, CancellationToken token)
    {
        try
        {
            bot.Connection.Use(s => s.NoDelay = true);      // a release must not wait for the press before it to be confirmed
            var run = new EggBoxRun(bot, game, extraMs, bot.Log);
            await identify().ConfigureAwait(false);
            var summary = await run.Run(token).ConfigureAwait(false);
            bot.Log(summary);
            done(summary);
        }
        finally
        {
            try { await bot.HardStop().ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or ObjectDisposedException) { }
        }
    }
}

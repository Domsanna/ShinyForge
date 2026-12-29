using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// The encounter viewer's connection. A read the user asks for always goes out. The timer's reads on a Switch stop once the game was
/// seen closed or the connection was lost, and go on when the game was seen open again: by the user's own read, or by the bot or opener
/// that restarted it. Looking whether it's back could crash the Switch while a game starts (see <see cref="OpenSwitchGame"/>).
/// </summary>
public sealed class EncounterWatch(Game game, Func<EncounterReader> connect) : IDisposable
{
    /// <summary>The viewer reads every 2 seconds, so a game that wasn't seen for this long may have been closed (the PC slept).</summary>
    public static readonly TimeSpan Remembered = TimeSpan.FromMinutes(1);
    private string? _title;     // the running game can be another one than the page's
    private bool _switch = game.Platform == Platform.Switch;

    public EncounterReader? Reader { get; private set; }

    /// <summary>What's in front of the player, or null when the timer has to wait.</summary>
    public EncounterSnapshot? Read(bool asked)
    {
        if (!asked && _switch && !(_title is { } t ? OpenSwitchGame.IsOpen(t, Remembered) : OpenSwitchGame.IsOpen(game, Remembered))) return null;
        try
        {
            if (Reader == null)
            {
                Reader = connect();
                _switch = Reader is SwitchEncounters;
                _title = (Reader as SwitchEncounters)?.Title;
            }
            return Reader.Read();
        }
        catch (Exception e)
        {
            // a dropped connection: connect again next time
            if (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException) Dispose();
            if (_switch && e is (IOException or System.Net.Sockets.SocketException)) OpenSwitchGame.Saw(null);
            throw;
        }
    }

    public void Dispose()
    {
        var r = Reader;
        Reader = null;
        if (r != null) _ = Task.Run(r.Dispose);
    }
}

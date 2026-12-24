using System.Text;
using ShinyForge.Services;

// ShinyForge's built-in copy of Sys-EncounterBot.NET 2.7.1's bots (Manu098vm, AGPL-3.0; based on kwsch's SysBot.NET). The bot
// files in this folder are theirs, ported to PKHeX 26 and to ShinyForge's own sys-botbase connection (SysBotSession: WiFi or
// USB, sys-botbase 2.x or sys-botbase-cpp). This file stands in for the parts of SysBot.Base the bots use.
namespace ShinyForge.EncounterBot;

public enum SwitchButton { A, B, X, Y, RSTICK, LSTICK, L, R, ZL, ZR, PLUS, MINUS, DUP, DDOWN, DLEFT, DRIGHT, HOME, CAPTURE }

public enum SwitchStick { LEFT, RIGHT }

public enum ScreenState { On, Off }

public enum HidDeviceType { JoyRight1 = 1, JoyLeft2 = 2, FullKey3 = 3, JoyLeft4 = 4, JoyRight5 = 5, FullKey6 = 6 }

public enum SwitchConfigureParameter { mainLoopSleepTime, buttonClickSleepTime, echoCommands, pollRate, keySleepTime, controllerType }

public interface IBotStateSettings
{
    bool ScreenOff { get; }
}

/// <summary>sys-botbase command lines (sent as text; the connection adds the line end or the USB framing).</summary>
public static class SwitchCommand
{
    public static string Configure(SwitchConfigureParameter p, int value, bool crlf = true) => $"configure {p} {value}";
    public static string Click(SwitchButton b) => $"click {b}";
    public static string Hold(SwitchButton b) => $"press {b}";
    public static string Release(SwitchButton b) => $"release {b}";
}

/// <summary>Where the bots' "Saved file" messages go (DumpPokemon is static).</summary>
public static class LogUtil
{
    private static readonly AsyncLocal<Action<string>?> Current = new();
    internal static Action<string>? Sink { get => Current.Value; set => Current.Value = value; }
    public static void LogInfo(string message, string identity) => Sink?.Invoke(message);
}

/// <summary>
/// The bot's link to the Switch, with the calls Sys-EncounterBot's bots make (heap / main / absolute reads and writes, pointers,
/// raw commands). Reads that sys-botbase refuses come back as zeros of the asked length, the way sys-botbase-cpp answers them,
/// so a bot waiting for a value keeps waiting instead of crashing. A dropped connection throws <see cref="IOException"/>.
/// </summary>
public sealed class BotConnection : IDisposable
{
    // big reads in pieces: sys-botbase-cpp has a fixed 3 MB heap and stops answering after big requests
    private const int Chunk = 0x4000;
    private readonly SysBotSession _s;
    private readonly object _lock = new();

    internal BotConnection(SysBotSession session, string name)
    {
        _s = session;
        Name = Label = name;
    }

    public string Name { get; }
    public string Label { get; set; }
    public bool IsUsb => _s.IsUsb;

    private T Locked<T>(Func<T> f) { lock (_lock) return f(); }
    private void Locked(Action f) { lock (_lock) f(); }

    /// <summary>When the bot last pressed a button or moved a stick.</summary>
    public DateTime LastInput { get; private set; }

    public async Task SendAsync(string command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Locked(() => _s.Send(command));
        if (command.StartsWith("click", StringComparison.Ordinal) || command.StartsWith("press", StringComparison.Ordinal) || command.StartsWith("setStick", StringComparison.Ordinal))
            LastInput = DateTime.Now;
        // the next press attaches a new virtual controller: give the Switch time to let go of the old one first (attaching
        // right after detaching can fail, and sys-botbase-cpp then drops every press without saying so)
        if (command.StartsWith("detachController", StringComparison.Ordinal)) await Task.Delay(1000, token).ConfigureAwait(false);
    }

    /// <summary>
    /// Detaches the virtual controller so the next press attaches a fresh one. sys-botbase-cpp keeps a controller whose attach
    /// failed as if it were attached, and then ignores every press (it only writes that to its log on the SD card) until it's
    /// detached.
    /// </summary>
    public void Reattach() => Locked(() => { _s.Send("detachController"); Thread.Sleep(1000); });

    /// <summary>Turbo presses (the turbo button's own) for a time.</summary>
    public async Task Turbo(string button, int perSecond, TimeSpan time, CancellationToken token, double clock = 1)
    {
        LastInput = DateTime.Now;
        await Task.Run(() => Locked(() => TurboService.PressFor(_s, button, perSecond, time, token, clock)), token).ConfigureAwait(false);
        LastInput = DateTime.Now;
    }

    /// <summary>Something done with the connection itself, one at a time.</summary>
    internal T Use<T>(Func<SysBotSession, T> f) => Locked(() => f(_s));

    /// <summary>A read that must work: tried twice, then <see cref="IOException"/> (the other reads answer zeros).</summary>
    internal byte[] Strict(Func<SysBotSession, byte[]?> read) =>
        Use(read) ?? Use(read) ?? throw new IOException("sys-botbase couldn't read the game's memory.");

    internal void Poke(uint offset, byte[] data) => Locked(() => _s.Poke(offset, data));

    private byte[] Read(ulong offset, int length, Func<ulong, int, byte[]?> peek)
    {
        var result = new byte[length];
        for (var i = 0; i < length; i += Chunk)
        {
            var len = Math.Min(Chunk, length - i);
            var part = Locked(() => peek(offset + (ulong)i, len));
            part?.CopyTo(result, i);
        }
        return result;
    }

    public Task<byte[]> ReadBytesAsync(uint offset, int length, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(Read(offset, length, (o, l) => _s.Peek((uint)o, l)));
    }

    public Task<byte[]> ReadBytesMainAsync(ulong offset, int length, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(Read(offset, length, (o, l) => _s.PeekMain(o, l)));
    }

    public Task<byte[]> ReadBytesAbsoluteAsync(ulong offset, int length, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(Read(offset, length, (o, l) => _s.PeekAbsolute(o, l)));
    }

    private Task Write(byte[] data, ulong offset, string cmd, string fmt, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        for (var i = 0; i < data.Length; i += 0x200)
        {
            var slice = data.AsSpan(i, Math.Min(0x200, data.Length - i)).ToArray();
            var at = offset + (ulong)i;
            Locked(() => _s.Send($"{cmd} 0x{at.ToString(fmt)} 0x{Convert.ToHexString(slice)}"));
        }
        return Task.CompletedTask;
    }

    public Task WriteBytesAsync(byte[] data, uint offset, CancellationToken token) => Write(data, offset, "poke", "X8", token);
    public Task WriteBytesMainAsync(byte[] data, ulong offset, CancellationToken token) => Write(data, offset, "pokeMain", "X16", token);
    public Task WriteBytesAbsoluteAsync(byte[] data, ulong offset, CancellationToken token) => Write(data, offset, "pokeAbsolute", "X16", token);

    /// <summary>Follows the chain (sys-botbase pointerAll); 0 when it can't be followed right now.</summary>
    public Task<ulong> PointerAll(IEnumerable<long> jumps, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var list = jumps.ToList();
        return Task.FromResult(Locked(() => _s.PointerAll(list)));
    }

    public async Task<byte[]> PointerPeek(int size, IEnumerable<long> jumps, CancellationToken token)
    {
        var at = await PointerAll(jumps, token).ConfigureAwait(false);
        return at == 0 ? new byte[size] : await ReadBytesAbsoluteAsync(at, size, token).ConfigureAwait(false);
    }

    public Task<ulong> GetHeapBaseAsync(CancellationToken token) => Task.FromResult(Locked(() => _s.HeapBase()));
    public Task<ulong> GetMainNsoBaseAsync(CancellationToken token) => Task.FromResult(Locked(() => _s.MainBase()));

    /// <summary>The running game's title ID ("0100ABF008968000"), or "" when no game runs.</summary>
    public Task<string> GetTitleID(CancellationToken token) => Task.FromResult(Locked(() => _s.TitleId()) ?? "");

    public void Dispose() => _s.Dispose();
}

/// <summary>Bot state as Sys-EncounterBot keeps it: which routine runs, and where the bot's messages go.</summary>
public sealed class PokeBotState
{
    public PokeBotState(BotConnection connection, PokeRoutineType routine, Action<string> log)
    {
        Connection = connection;
        InitialRoutine = CurrentRoutineType = NextRoutineType = routine;
        Log = log;
    }

    public BotConnection Connection { get; }
    public Action<string> Log { get; }
    public PokeRoutineType InitialRoutine { get; }
    public PokeRoutineType CurrentRoutineType { get; private set; }
    public PokeRoutineType NextRoutineType { get; private set; }
    public void IterateNextRoutine() => CurrentRoutineType = NextRoutineType;
    public void Pause() => NextRoutineType = PokeRoutineType.Idle;
}

/// <summary>The settings every bot reads (Sys-EncounterBot's hub).</summary>
public sealed class PokeBotHub<T> where T : PKHeX.Core.PKM
{
    public PokeBotHub(PokeBotHubConfig config) => Config = config;
    public PokeBotHubConfig Config { get; }
}

/// <summary>The resource files the BDSP bots read (encounter tables and place names).</summary>
internal static class Resources
{
    private static string Text(string name)
    {
        var asm = typeof(Resources).Assembly;
        var res = asm.GetManifestResourceNames().First(n => n.EndsWith(name, StringComparison.Ordinal));
        using var r = new StreamReader(asm.GetManifestResourceStream(res)!, Encoding.UTF8);
        return r.ReadToEnd();
    }

    public static string text_bdsp_00000_en => Text("text_bdsp_00000_en.txt");
    public static string FieldEncountTable_d => Text("FieldEncountTable_d.json");
    public static string FieldEncountTable_p => Text("FieldEncountTable_p.json");
}

/// <summary>Helpers the bots used from PKHeX 22 that PKHeX 26 no longer has.</summary>
internal static class Pkhex22
{
    public static byte[] Slice(this byte[] a, int start, int length) => a.AsSpan(start, length).ToArray();

    public static byte[] EncryptedParty(this PKHeX.Core.PKM pk)
    {
        var b = new byte[pk.SIZE_PARTY];
        pk.WriteEncryptedDataParty(b);
        return b;
    }

    public static byte[] DecryptedParty(this PKHeX.Core.PKM pk)
    {
        var b = new byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(b);
        return b;
    }

    /// <summary>A name that's safe for a file (PKHeX 22's Util.CleanFileName).</summary>
    public static string CleanFileName(string name) =>
        string.Concat(name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
}

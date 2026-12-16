using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using ShinyForge.Core;

namespace ShinyForge.Services.ThreeDS;

/// <summary>What the 3DS hunter needs from the console's memory: Luma's debugger (<see cref="LumaGdb"/>) or
/// ShinyForge Link (<see cref="LinkMemory"/>).</summary>
public interface I3DSMemory : IDisposable
{
    int Pid { get; }
    List<GdbProcess> ListProcesses();
    void Attach(int pid);
    void Detach();
    byte[] Read(uint address, int length);
    List<GdbRegion> MemoryRegions();
}

/// <summary>What ShinyForge Link reports about the 3DS.</summary>
public sealed record LinkStatus(
    int Protocol, uint LumaVersion, uint KernelVersion, bool IsNew3DS, bool InputRedirectionOn, int BatteryPercent,
    bool Charging, ulong GameTitleId, int GamePid, int WifiBars, bool KeepAwake, int FrozenValues, DateTime ConsoleTime)
{
    public string LumaText => $"{LumaVersion >> 24}.{(LumaVersion >> 16) & 0xFF}" + ((LumaVersion >> 8 & 0xFF) is var p and > 0 ? $".{p}" : "");
    public bool GameRunning => GamePid != 0;
}

public sealed record LinkProcess(int Pid, string Name, ulong TitleId);

/// <summary>One step of an input macro: the whole controller (20-byte InputRedirection state) for some milliseconds.</summary>
public readonly record struct LinkStep(byte[] State, int Milliseconds);

/// <summary>
/// Client for ShinyForge Link, ShinyForge's own 3DS sysmodule (ThreeDS/sflink, loaded by Luma from /luma/sysmodules/000401300F5F0102.cxi and started with the
/// ShinyForge-Link.3dsx launcher). TCP 4960; every request gets a reply. Compared with stock Rosalina it adds: input that the
/// 3DS itself keeps sending (and releases when the computer goes away), macros timed on the console, memory reads and
/// writes without pausing the game, frozen values, process list, battery / Wi-Fi status, clock, reboot, power off, reboot
/// into a title and keeping the 3DS awake while connected. Input still goes through Rosalina's InputRedirection on the 3DS,
/// so that has to be on.
/// <para>The connection looks after itself: a ping every few seconds finds a dead link early (the 3DS also lets go of every
/// button when the computer goes quiet), and when the link drops (Wi-Fi hiccup, the 3DS's address changing, the Link being
/// restarted) it reconnects for up to <see cref="ReconnectFor"/>, puts back the held buttons and the keep-awake setting, and
/// repeats the request that failed - a hunt carries on instead of stopping.</para>
/// </summary>
public sealed class ShinyForgeLink : IDisposable
{
    public const int Port = 4960;
    public const int MaxIo = 0x8000;
    private const uint Magic = 0x314C4653;
    private const int ProtoVersion = 1;          // oldest Link this client works with
    private const int PingIntervalMs = 3000;     // the 3DS drops a computer that is silent for 15 s
    private static readonly byte[] Neutral = { 0xFF, 0x0F, 0, 0, 0, 0, 0, 0x02, 0xFF, 0xF7, 0x7F, 0, 0x81, 0, 0x80, 0x80, 0, 0, 0, 0 };
    private static readonly DateTime Y2K = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);

    private enum Cmd : ushort
    {
        Hello = 0x01, SetState = 0x02, Macro = 0x03, Release = 0x04, Status = 0x05, Ping = 0x06,
        Processes = 0x10, Read = 0x11, Write = 0x12, Regions = 0x13, Freeze = 0x14, Unfreeze = 0x15,
        Reboot = 0x20, PowerOff = 0x21, GetTime = 0x22, SetTime = 0x23, RebootToTitle = 0x24, SleepPolicy = 0x25,
        RecStart = 0x30, RecStop = 0x31,
    }

    private readonly int _port;
    private readonly object _lock = new();
    private TcpClient _tcp = null!;
    private NetworkStream _s = null!;
    private bool _open;                    // false after the connection broke and wasn't restored
    private uint _seq;
    private volatile bool _disposed;
    private long _lastCall = Environment.TickCount64;
    private byte[] _lastState = Neutral;   // what the buttons should be, put back after a reconnect
    private bool? _keepAwake;              // set by the computer, put back after a reconnect
    private readonly Timer _pinger;

    private ShinyForgeLink(string host, int port, int timeoutMs)
    {
        Host = host;
        _port = port;
        Open(timeoutMs);
        if (Hello.Protocol < ProtoVersion)
            throw new IOException($"ShinyForge Link on the 3DS is too old (protocol {Hello.Protocol}). Put the new ShinyForge Link on the SD card (3DS controller window).");
        _pinger = new Timer(_ => Ping(), null, 1000, 1000);   // checks every second, pings after PingIntervalMs of quiet
        // the 3DS's Wi-Fi dozes between packets when the line is quiet (measured: every other ping took ~1.15 s), which
        // made a stick tilt land up to a second late; a tiny request every few dozen milliseconds keeps it awake (1-8 ms)
        _radio = new Timer(_ => KeepRadioAwake(), null, RadioMs, RadioMs);
    }

    private const int RadioMs = 30;
    private readonly Timer _radio;

    /// <summary>Keeps the 3DS's Wi-Fi out of power saving: a ping whenever nothing was sent for <see cref="RadioMs"/>.</summary>
    private void KeepRadioAwake()
    {
        if (_disposed || !_open || Hello.Protocol < 2 || Environment.TickCount64 - Interlocked.Read(ref _lastCall) < RadioMs) return;
        if (!Monitor.TryEnter(_lock)) return;
        try { if (_open) Call(Cmd.Ping, default, reconnect: false); }
        catch { /* the next real request reconnects / reports it */ }
        finally { Monitor.Exit(_lock); }
    }

    public string Host { get; }

    /// <summary>The 3DS as it was when (re)connecting.</summary>
    public LinkStatus Hello { get; private set; } = null!;

    /// <summary>How long to keep trying when the connection drops before giving up (0 = don't reconnect).</summary>
    public TimeSpan ReconnectFor { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Lost / reconnected messages for a log or status line (raised on a background thread).</summary>
    public event Action<string>? ConnectionChanged;

    /// <summary>How many times the connection was restored.</summary>
    public int Reconnects { get; private set; }

    private void Open(int timeoutMs)
    {
        var tcp = new TcpClient { NoDelay = true, ReceiveTimeout = 5000, SendTimeout = 5000 };
        try
        {
            if (!tcp.ConnectWithin(Host, _port, timeoutMs))
                throw new IOException($"ShinyForge Link doesn't answer at {Host}:{_port}.");
        }
        catch (AggregateException ex) when (ex.InnerException is SocketException se)
        {
            tcp.Dispose();
            throw new IOException($"ShinyForge Link doesn't answer at {Host}:{_port} ({se.SocketErrorCode}).", se);
        }
        catch { tcp.Dispose(); throw; }
        _tcp = tcp;
        _s = tcp.GetStream();
        _open = true;
        Hello = Status(reconnect: false);
    }

    /// <summary>Called with the lock held after the connection broke: tries again until <see cref="ReconnectFor"/> runs out.</summary>
    private void Reconnect(Exception why)
    {
        _open = false;
        try { _tcp.Dispose(); } catch { }
        if (_disposed || ReconnectFor <= TimeSpan.Zero) throw Lost(why);
        Notify($"Lost the connection to ShinyForge Link ({why.Message}) - reconnecting...");
        var deadline = Environment.TickCount64 + (long)ReconnectFor.TotalMilliseconds;
        var tries = 0;
        while (!_disposed)
        {
            tries++;
            try
            {
                Open(2500);
                if (_keepAwake is { } k) Call(Cmd.SleepPolicy, new[] { k ? (byte)1 : (byte)0 }, reconnect: false);
                if (!_lastState.AsSpan().SequenceEqual(Neutral)) Call(Cmd.SetState, _lastState, reconnect: false);
                Reconnects++;
                Notify($"Reconnected to ShinyForge Link (try {tries}).");
                return;
            }
            catch (LinkException) { throw; }
            catch (Exception ex) when (Environment.TickCount64 < deadline)
            {
                _open = false;
                try { _tcp.Dispose(); } catch { }
                why = ex;
                Thread.Sleep(1500);
            }
            catch (Exception ex) { _open = false; throw Lost(ex); }
        }
        throw Lost(why);
    }

    private IOException Lost(Exception why) => new(
        $"Lost the connection to ShinyForge Link at {Host} ({why.Message}). Is the 3DS on, on Wi-Fi, and was the launcher run after its last boot?", why);

    private void Notify(string text)
    {
        try { ConnectionChanged?.Invoke(text); } catch { }
    }

    /// <summary>Keeps the link warm and finds a dead one before the hunter needs it (skipped while a request runs).</summary>
    private void Ping()
    {
        if (_disposed || Environment.TickCount64 - Interlocked.Read(ref _lastCall) < PingIntervalMs) return;
        if (!Monitor.TryEnter(_lock)) return;
        try
        {
            if (Hello.Protocol >= 2) Call(Cmd.Ping, default); else Call(Cmd.Status, default);
        }
        catch { /* Call already tried to reconnect; the next request reports it */ }
        finally { Monitor.Exit(_lock); }
    }

    /// <summary>Connects, or throws with a reason.</summary>
    public static ShinyForgeLink Connect(string host, int timeoutMs = 2500, int port = Port) => new(host, port, timeoutMs);

    /// <summary>Connects if ShinyForge Link runs on the 3DS, else null (stock Rosalina is used then).</summary>
    public static ShinyForgeLink? TryConnect(string host, int timeoutMs = 1500, int port = Port)
    {
        try { return new ShinyForgeLink(host, port, timeoutMs); }
        catch { return null; }
    }

    // ------------------------------------------------------------------ one connection per 3DS
    // ShinyForge Link serves one computer connection at a time and the newest one wins, so two parts of ShinyForge (the hunter
    // and the 3DS controller window) with their own connections would keep kicking each other off. They share one instead.
    private static readonly Dictionary<string, ShinyForgeLink> Shared = new(StringComparer.OrdinalIgnoreCase);
    private int _refs;          // > 0: shared, Dispose only closes it when the last user lets go

    /// <summary>Something in ShinyForge (a bot, the 3DS controller window, the inspector...) holds the Link on <paramref name="host"/> now.</summary>
    public static bool InUse(string host)
    {
        lock (Shared) return Shared.TryGetValue(host, out var l) && !l._disposed && l._open && l._refs > 0;
    }

    /// <summary>The app's one connection to the Link on <paramref name="host"/> (opened if needed), or null if the Link
    /// isn't running. Every caller Disposes it when done; the connection closes when the last one does.</summary>
    public static ShinyForgeLink? TryConnectShared(string host, int timeoutMs = 1500)
    {
        lock (Shared)
        {
            if (Shared.TryGetValue(host, out var l) && !l._disposed && l._open) { l._refs++; return l; }
            if (l != null) { Shared.Remove(host); l._refs = 0; l.Dispose(); }
            var fresh = TryConnect(host, timeoutMs);
            if (fresh == null) return null;
            fresh._refs = 1;
            Shared[host] = fresh;
            return fresh;
        }
    }

    // ------------------------------------------------------------------ framing
    /// <summary>Requests that are safe to send again after a reconnect. Reboot / power off / clock changes aren't repeated
    /// (they may have happened already); a press macro is - at worst a button is pressed twice, which a hunt shrugs off.</summary>
    private static bool Repeatable(Cmd cmd) => cmd is not (Cmd.Reboot or Cmd.PowerOff or Cmd.RebootToTitle or Cmd.SetTime);

    private byte[] Call(Cmd cmd, ReadOnlySpan<byte> payload, int timeoutMs = 5000, bool reconnect = true)
    {
        lock (_lock)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ShinyForgeLink));
            try { return Send(cmd, payload, timeoutMs); }
            catch (Exception ex) when (reconnect && ex is (IOException or SocketException or ObjectDisposedException) and not LinkException)
            {
                Reconnect(ex);
                if (!Repeatable(cmd)) throw Lost(ex);
                return Send(cmd, payload, timeoutMs);
            }
        }
    }

    private byte[] Send(Cmd cmd, ReadOnlySpan<byte> payload, int timeoutMs)
    {
        if (!_open) throw new IOException("not connected");
        Interlocked.Exchange(ref _lastCall, Environment.TickCount64);
        var seq = ++_seq;
        var h = new byte[16 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(h, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(4), (ushort)cmd);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8), seq);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(12), (uint)payload.Length);
        payload.CopyTo(h.AsSpan(16));
        _tcp.ReceiveTimeout = timeoutMs;
        _s.Write(h);

        var r = ReadExact(20);
        if (BinaryPrimitives.ReadUInt32LittleEndian(r) != Magic || BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(8)) != seq)
            throw new IOException("ShinyForge Link answered out of order.");
        var result = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(12));
        var len = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(16));
        var data = len > 0 ? ReadExact(len) : Array.Empty<byte>();
        Interlocked.Exchange(ref _lastCall, Environment.TickCount64);
        if (result != 0) throw new LinkException(cmd.ToString(), result);
        return data;
    }

    private byte[] ReadExact(int n)
    {
        var b = new byte[n];
        int got = 0;
        while (got < n)
        {
            var k = _s.Read(b, got, n - got);
            if (k <= 0) throw new IOException("The 3DS closed the ShinyForge Link connection.");
            got += k;
        }
        return b;
    }

    // ------------------------------------------------------------------ status
    public LinkStatus Status() => Status(reconnect: true);

    private LinkStatus Status(bool reconnect)
    {
        var d = Call(Cmd.Status, default, reconnect: reconnect);
        return new LinkStatus(
            (int)U32(d, 0), U32(d, 4), U32(d, 8), d[12] != 0, d[13] != 0, d[14], d[15] != 0, U64(d, 16), (int)U32(d, 24),
            d[28], d[29] != 0, d[30], Y2K.AddMilliseconds((long)U64(d, 32)));
    }

    // ------------------------------------------------------------------ input
    /// <summary>The whole controller (20-byte InputRedirection state), kept up by the 3DS until the next change.</summary>
    public void SetState(byte[] state)
    {
        lock (_lock) { _lastState = state.ToArray(); Call(Cmd.SetState, state); }
    }

    /// <summary>Everything back to neutral.</summary>
    public void Release()
    {
        lock (_lock) { _lastState = Neutral; Call(Cmd.Release, default); }
    }

    /// <summary>Plays the steps on the 3DS with console-side timing; returns when they are done. Releases everything
    /// afterwards unless <paramref name="keepLast"/>.</summary>
    public void Macro(IReadOnlyList<LinkStep> steps, bool keepLast = false)
    {
        if (steps.Count == 0) return;
        var p = new byte[8 + steps.Count * 24];
        BinaryPrimitives.WriteUInt32LittleEndian(p, (uint)steps.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), keepLast ? 1u : 0u);
        long total = 0;
        for (int i = 0; i < steps.Count; i++)
        {
            if (steps[i].State.Length != 20) throw new ArgumentException("A 3DS input state is 20 bytes.");
            steps[i].State.CopyTo(p, 8 + i * 24);
            var ms = Math.Max(0, steps[i].Milliseconds);
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8 + i * 24 + 20), (uint)ms);
            total += ms;
        }
        if (total > 120_000) throw new ArgumentException("A 3DS macro can last at most 2 minutes.");
        lock (_lock)
        {
            _lastState = keepLast ? steps[^1].State.ToArray() : Neutral;
            Call(Cmd.Macro, p, (int)total + 5000);
        }
    }

    // ------------------------------------------------------------------ processes and memory
    public List<LinkProcess> Processes()
    {
        var d = Call(Cmd.Processes, default);
        var n = (int)U32(d, 0);
        var list = new List<LinkProcess>(n);
        for (int i = 0; i < n; i++)
        {
            var e = 4 + i * 20;
            list.Add(new LinkProcess((int)U32(d, e), Encoding.ASCII.GetString(d, e + 4, 8).TrimEnd('\0', ' '), U64(d, e + 12)));
        }
        return list;
    }

    /// <summary>Reads memory of <paramref name="pid"/> (0 = the running game) without pausing it.</summary>
    public byte[] Read(int pid, uint address, int length)
    {
        var result = new byte[length];
        for (int off = 0; off < length; off += MaxIo)
        {
            var n = Math.Min(MaxIo, length - off);
            var p = new byte[12];
            BinaryPrimitives.WriteUInt32LittleEndian(p, (uint)pid);
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), address + (uint)off);
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), (uint)n);
            var d = Call(Cmd.Read, p);
            if (d.Length != n) throw new IOException($"Short read at 0x{address + (uint)off:X8}.");
            d.CopyTo(result, off);
        }
        return result;
    }

    /// <summary>Writes memory of <paramref name="pid"/> (0 = the running game).</summary>
    public void Write(int pid, uint address, ReadOnlySpan<byte> data)
    {
        for (int off = 0; off < data.Length; off += MaxIo)
        {
            var n = Math.Min(MaxIo, data.Length - off);
            var p = new byte[8 + n];
            BinaryPrimitives.WriteUInt32LittleEndian(p, (uint)pid);
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), address + (uint)off);
            data.Slice(off, n).CopyTo(p.AsSpan(8));
            Call(Cmd.Write, p);
        }
    }

    public List<GdbRegion> Regions(int pid)
    {
        var p = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(p, (uint)pid);
        var d = Call(Cmd.Regions, p);
        var n = (int)U32(d, 0);
        var list = new List<GdbRegion>(n);
        for (int i = 0; i < n; i++)
        {
            var e = 4 + i * 16;
            uint start = U32(d, e), size = U32(d, e + 4), perm = U32(d, e + 8), state = U32(d, e + 12);
            list.Add(new GdbRegion(start, start + size, PermText(perm), StateText(state)));
        }
        return list;
    }

    internal static string PermText(uint perm) =>
        $"{((perm & 1) != 0 ? 'R' : '-')}{((perm & 2) != 0 ? 'W' : '-')}{((perm & 4) != 0 ? 'X' : '-')}";

    internal static string StateText(uint state) => state switch
    {
        1 => "Reserved", 2 => "IO", 3 => "Static", 4 => "Code", 5 => "Private", 6 => "Shared", 7 => "Continuous",
        8 => "Aliased", 9 => "Alias", 10 => "Alias Code", 11 => "Locked", _ => "Free",
    };

    /// <summary>Keeps <paramref name="value"/> (1-16 bytes) written at <paramref name="address"/> (about every 50 ms) until
    /// <see cref="Unfreeze"/>. pid 0 = whatever game is running.</summary>
    public void Freeze(int pid, uint address, ReadOnlySpan<byte> value)
    {
        if (value.Length is < 1 or > 16) throw new ArgumentException("A frozen value is 1 to 16 bytes.");
        var p = new byte[8 + value.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(p, (uint)pid);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), address);
        value.CopyTo(p.AsSpan(8));
        Call(Cmd.Freeze, p);
    }

    /// <summary>Stops freezing <paramref name="address"/>, or every value when null.</summary>
    public void Unfreeze(uint? address = null)
    {
        var p = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(p, address ?? 0);
        Call(Cmd.Unfreeze, p);
    }

    // ------------------------------------------------------------------ recording the player's own input
    /// <summary>True when the Link on the 3DS can record the player's movement (protocol 3).</summary>
    public bool CanRecord => Hello.Protocol >= 3;

    /// <summary>The game's HID shared memory (the controller state the game reads): a read-only 4 KB shared page whose
    /// first entry has a running tick and an index 0-7. Null if none is found.</summary>
    public uint? FindHidPage(int pid = 0)
    {
        foreach (var r in Regions(pid).Where(r => r.State == "Shared" && r.Perm == "R--" && r.End - r.Start == 0x1000))
        {
            try
            {
                var a = Read(pid, r.Start, 0x28);
                Thread.Sleep(20);
                var b = Read(pid, r.Start, 0x28);
                long ta = BitConverter.ToInt64(a, 0), tb = BitConverter.ToInt64(b, 0);
                if (ta > 0 && tb > ta && BitConverter.ToUInt32(a, 0x10) < 8 && BitConverter.ToUInt32(b, 0x10) < 8) return r.Start;
            }
            catch (LinkException) { }
        }
        return null;
    }

    /// <summary>Starts recording the player's own buttons and circle pad on the 3DS (sampled every 16 ms on the console).
    /// Recording ends by itself after <paramref name="maxMs"/>.</summary>
    public void StartRecording(uint hidPage, int maxMs = 120_000, int pid = 0)
    {
        if (!CanRecord) throw new InvalidOperationException("This ShinyForge Link can't record yet - put the new ShinyForge Link on the SD card (3DS controller window).");
        var p = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(p, (uint)pid);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), hidPage);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(8), (uint)maxMs);
        lock (_lock) { _lastState = Neutral; Call(Cmd.RecStart, p); }
    }

    /// <summary>Stops recording and returns every change of the player's input.</summary>
    public InputRecording StopRecording()
    {
        var d = Call(Cmd.RecStop, default);
        var n = (int)U32(d, 0);
        var flags = U32(d, 4);
        var list = new List<InputSample>(n);
        for (int i = 0; i < n; i++)
        {
            var o = 12 + i * 12;
            list.Add(new InputSample((int)U32(d, o), (N3DSButton)(U32(d, o + 4) & 0xFFF),
                BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(o + 8)), BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(o + 10))));
        }
        return new InputRecording(list, (int)U32(d, 8), (flags & 1) != 0);
    }

    // ------------------------------------------------------------------ system
    /// <summary>The 3DS's clock (its local time, no time zone).</summary>
    public DateTime GetTime() => Y2K.AddMilliseconds((long)U64(Call(Cmd.GetTime, default), 0));

    /// <summary>Sets the 3DS's clock (like System Settings' date and time).</summary>
    public void SetTime(DateTime local)
    {
        var p = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(p, (long)(local - Y2K).TotalMilliseconds);
        Call(Cmd.SetTime, p);
    }

    public void Reboot() => Call(Cmd.Reboot, default);

    /// <summary>Turns the 3DS off the way holding POWER does (the HOME Menu closes the game first).</summary>
    public void PowerOff() => Call(Cmd.PowerOff, default);

    /// <summary>Reboots straight into a title (media: 0 NAND, 1 SD card, 2 game card) - a clean "soft reset" for any game.</summary>
    public void RebootToTitle(ulong titleId, byte mediaType)
    {
        var p = new byte[9];
        BinaryPrimitives.WriteUInt64LittleEndian(p, titleId);
        p[8] = mediaType;
        Call(Cmd.RebootToTitle, p);
    }

    /// <summary>Whether the 3DS refuses to sleep (lid closed) while ShinyForge is connected (on by default).</summary>
    public void KeepAwake(bool on)
    {
        lock (_lock) { _keepAwake = on; Call(Cmd.SleepPolicy, new[] { on ? (byte)1 : (byte)0 }); }
    }

    private static uint U32(byte[] d, int o) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
    private static ulong U64(byte[] d, int o) => BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(o));

    public void Dispose()
    {
        if (_disposed) return;
        lock (Shared)
        {
            if (_refs > 1) { _refs--; return; }
            if (_refs == 1 && Shared.TryGetValue(Host, out var me) && me == this) Shared.Remove(Host);
            _refs = 0;
        }
        _pinger.Dispose();
        _radio.Dispose();
        // release the buttons, but don't start reconnecting just to say goodbye
        try { lock (_lock) { _lastState = Neutral; if (_tcp.Connected) Send(Cmd.Release, default, 2000); } } catch { }
        _disposed = true;
        lock (_lock) _tcp.Dispose();
    }
}

/// <summary>An error code from ShinyForge Link (its own E000000x codes or a 3DS result code).</summary>
public sealed class LinkException : IOException
{
    public LinkException(string what, int code) : base($"{what} failed on the 3DS: {Describe(code)}") => Code = code;

    public int Code { get; }

    public static string Describe(int code) => (uint)code switch
    {
        0xE0000001 => "bad request",
        0xE0000002 => "no game is running",
        0xE0000003 => "that address isn't mapped in the game",
        0xE0000004 => "too much at once",
        0xE0000005 => "this ShinyForge Link doesn't know that command (put the new ShinyForge Link on the SD card)",
        var c => $"result 0x{c:X8}",
    };
}

/// <summary>ShinyForge Link as the hunter's memory source: no debugger, no pauses.</summary>
public sealed class LinkMemory : I3DSMemory
{
    private readonly ShinyForgeLink _link;
    private readonly bool _ownsLink;

    public LinkMemory(ShinyForgeLink link, bool ownsLink = false)
    {
        _link = link;
        _ownsLink = ownsLink;
    }

    public int Pid { get; private set; } = -1;

    public List<GdbProcess> ListProcesses() =>
        _link.Processes().Select(p => new GdbProcess(p.Pid, p.Name, $"{p.Name} {p.TitleId:X16}")).ToList();

    public void Attach(int pid) => Pid = pid;

    public void Detach() => Pid = -1;

    public byte[] Read(uint address, int length)
    {
        if (Pid < 0) throw new InvalidOperationException("Not attached to the game.");
        try { return _link.Read(Pid, address, length); }
        catch (LinkException ex) when ((uint)ex.Code == 0xE0000003) { throw new IOException($"Memory read failed at 0x{address:X8}.", ex); }
    }

    public List<GdbRegion> MemoryRegions()
    {
        if (Pid < 0) throw new InvalidOperationException("Not attached to the game.");
        return _link.Regions(Pid);
    }

    public void Dispose()
    {
        if (_ownsLink) _link.Dispose();
    }
}

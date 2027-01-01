using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// One sys-botbase connection for driving the Switch: button taps, the running title, screenshots and heap reads.
/// Works with olliz0r's sys-botbase 2.x and Pokémon Automation's sys-botbase-cpp 3.x (backwards-compatible mode), over WiFi
/// or USB (<see cref="AppSettings.SwitchConnection"/>).
///
/// Refused presses are noticed: the virtual controller sometimes goes stale (e.g. after a homebrew app ran) and then every
/// press answers "hiddbgSetHdlsState: ..." - the session resets the controller and repeats the press once.
/// Failed reads: 2.x answers an error line plus a blank line, 3.x answers "0". Nothing ever waits for the blank line
/// (that hung 15 s with 3.x); leftovers are drained before the next request.
/// </summary>
internal sealed class SysBotSession : IDisposable
{
    private static readonly string[] AllButtons = { "A", "B", "X", "Y", "L", "R", "ZL", "ZR", "PLUS", "MINUS", "HOME", "DUP", "DDOWN", "DLEFT", "DRIGHT" };
    private readonly SysBotLink _link;
    private bool _controller;

    /// <summary>
    /// Connects the way the settings say: USB (cable) or WiFi (<paramref name="host"/>:<paramref name="port"/>).
    /// <paramref name="controller"/> false = read-only use (title, memory, screenshots): the virtual controller is left alone,
    /// so a hunt that's pressing buttons through its own connection keeps working (sys-botbase has ONE virtual controller).
    /// </summary>
    public SysBotSession(string host, int port, bool controller = true) : this(OpenLink(host, port), controller) { }

    /// <summary>
    /// The connection that's set - or the other one, when only that answers: sys-botbase listens on ONE of them (its config.cfg)
    /// and a change only takes effect after the Switch restarts, so whatever answers is what the Switch runs; the setting follows.
    /// </summary>
    private static SysBotLink OpenLink(string host, int port)
    {
        var s = AppSettings.Current;
        try { return s.SwitchUsb ? new UsbLink() : new WifiLink(host, port); }
        catch (IOException)
        {
            var other = OtherLink(host, port, s.SwitchUsb);
            if (other == null) throw; // neither answers: the error for the set connection
            s.SwitchConnection = other.IsUsb ? "USB" : "WiFi";
            s.Save();
            AppPaths.Log($"sys-botbase answers over {s.SwitchConnection}, not the set connection - setting changed to match");
            return other;
        }
    }

    /// <summary>The connection that ISN'T set, if it answers (USB only when a Switch is plugged in).</summary>
    private static SysBotLink? OtherLink(string host, int port, bool usbIsSet)
    {
        try
        {
            if (usbIsSet) return new WifiLink(host, port);
            return WinUsbDevice.IsConnected(0x057E, 0x3000) ? new UsbLink() : null;
        }
        catch (IOException) { return null; }
    }

    internal SysBotSession(SysBotLink link, bool controller = true)
    {
        _link = link;
        _controller = controller;
        // USB never echoes. enableBackwardsCompat 1: sys-botbase-cpp's hex answers (what this reads), in case another program
        // switched them off - the setting outlives connections. sys-botbase 2.x ignores that option.
        if (!_link.IsUsb) { Send("configure echoCommands 0"); Send("configure enableBackwardsCompat 1"); }
        if (controller) ResetController();
    }

    public bool IsUsb => _link.IsUsb;
    /// <summary>Every command leaves at once (see <see cref="WifiLink"/>).</summary>
    public bool NoDelay { set => _link.NoDelay = value; }

    public void Send(string cmd) => _link.Send(cmd);

    /// <summary>Release everything, detach and attach a fresh virtual controller (what the Python hunter does on connect).</summary>
    internal void ResetController()
    {
        foreach (var b in AllButtons) Send("release " + b);
        Send("detachController");
        Thread.Sleep(500);
        Send("setStick LEFT 0 0"); // attaches the new controller (the first input after attaching is lost)
        Thread.Sleep(1000);
        _link.TakePending();
    }

    /// <summary>Lets a read-only session press buttons until the result is disposed; then the virtual controller is let go again.</summary>
    public IDisposable TakeController()
    {
        if (_controller) throw new InvalidOperationException("This sys-botbase session already has the controller.");
        _controller = true;
        try { ResetController(); }
        catch { _controller = false; throw; }
        return new Control(this);
    }

    private sealed class Control(SysBotSession bot) : IDisposable
    {
        public void Dispose()
        {
            if (!bot._controller) return;
            bot._controller = false;
            bot.LetGo();
        }
    }

    /// <summary>
    /// A press held long enough not to be dropped over WiFi. A refused press (stale controller) resets the controller and is
    /// repeated once; if it's still refused, an <see cref="IOException"/> says so.
    /// </summary>
    public void Tap(string button, int waitMs = 350)
    {
        if (!_controller) throw new InvalidOperationException("This sys-botbase session is read-only.");
        for (var attempt = 0; ; attempt++)
        {
            Send("press " + button); Thread.Sleep(160); Send("release " + button); Thread.Sleep(waitMs);
            if (!_link.TakePending().Contains("hiddbg")) return;
            if (attempt == 1)
                throw new IOException("sys-botbase can't press buttons on the Switch right now (its virtual controller is stuck). " +
                                      "Restart the Switch or close the app that's open, then try again.");
            ResetController();
        }
    }

    /// <summary>Hold a button (until <see cref="Release"/>).</summary>
    public void Hold(string button) => Send("press " + button);
    public void Release(string button) => Send("release " + button);

    /// <summary>Did sys-botbase refuse a press since the last look (stale virtual controller)? Doesn't wait for an answer.</summary>
    public bool PressRefused() => _link.TakePending().Contains("hiddbg");

    /// <summary>The running game's title ID, or null when nothing runs.</summary>
    public string? TitleId()
    {
        var id = AskTitleId();
        OpenSwitchGame.Saw(id);
        return id;
    }

    private string? AskTitleId()
    {
        var reply = _link.Request("getTitleID", SysBotReply.Value);
        if (reply == null) return null;
        var id = _link.IsUsb
            ? (reply.Length == 8 ? BinaryPrimitives.ReadUInt64LittleEndian(reply).ToString("X16") : null)
            : Encoding.ASCII.GetString(reply).Trim();
        if (id == null || !Regex.IsMatch(id, "^[0-9A-Fa-f]{16}$") || id.TrimStart('0').Length == 0) return null;
        // sys-botbase-cpp 3.33 keeps answering the LAST app's title ID after it was closed (it re-reads it only from a running
        // app), so it's asked whether that program really runs (pm's own answer)
        return IsCpp() && !IsRunning(id) ? null : id.ToUpperInvariant();
    }

    /// <summary>sys-botbase-cpp's isProgramRunning (pm:dmnt): one byte, 1 = running. No clear answer = assumed running.</summary>
    private bool IsRunning(string titleId)
    {
        var reply = _link.Request($"isProgramRunning 0x{titleId}", SysBotReply.Value);
        if (reply == null) return true;
        var text = _link.IsUsb ? Convert.ToHexString(reply) : Encoding.ASCII.GetString(reply).Trim();
        return text.TrimStart('0').Length > 0;
    }

    /// <summary>
    /// Does sys-botbase answer at all? getTitleID is known by every version and always answers (zeros on the HOME menu). A
    /// sys-botbase-cpp whose command thread crashed still accepts connections but never answers anything.
    /// </summary>
    public bool Answers(int timeoutMs = 3000)
    {
        _link.ReadTimeoutMs = timeoutMs;
        try { return _link.Request("getTitleID", SysBotReply.Value) != null; }
        catch (IOException) { return false; }
    }

    /// <summary>
    /// The Switch's screen as a JPEG (1280x720), or null. sys-botbase 2.x and USB: sys-botbase's screenshot. sys-botbase-cpp
    /// over WiFi: only the capture card (<see cref="CaptureCard"/>) - once a game or the Homebrew Menu has run, its fixed 3 MB
    /// of memory can't hold a screenshot (std::bad_alloc in pixelPeek_cmd, then it answers nothing until the Switch restarts).
    /// </summary>
    public byte[]? Screenshot() => ScreenIsCard ? CaptureCard.GrabSwitch1() : _link.Request("pixelPeek", SysBotReply.Image);

    /// <summary>Screenshots come from the capture card, so taking one sends the Switch nothing.</summary>
    internal bool ScreenIsCard => !_link.IsUsb && IsCpp();

    /// <summary>sys-botbase-cpp (3.x) at this address? Asked once, remembered for 2 minutes (it only changes with a restart).</summary>
    private bool IsCpp()
    {
        var key = _link.Address;
        lock (CppKnown)
            if (CppKnown.TryGetValue(key, out var known) && DateTime.UtcNow - known.At < TimeSpan.FromMinutes(2)) return known.Cpp;
        var version = Version();
        _link.ReadTimeoutMs = 15000;
        // no answer: can't tell - not remembered, and the safe guess (the capture card) is taken when there is one
        if (version == null) return CaptureCard.Switch1Device() != null;
        var cpp = SysBotBaseInstaller.IsCpp(version);
        lock (CppKnown) CppKnown[key] = (cpp, DateTime.UtcNow);
        return cpp;
    }

    private static readonly Dictionary<string, (bool Cpp, DateTime At)> CppKnown = new();

    /// <summary>Bytes from the game's heap, or null when sys-botbase can't read there.</summary>
    public byte[]? Peek(uint heapOffset, int size)
    {
        var reply = _link.Request($"peek 0x{heapOffset:X} {size}", SysBotReply.Bytes);
        return reply != null && reply.Length == size ? reply : null;
    }

    /// <summary>Writes bytes into the game's heap (sys-botbase "poke").</summary>
    public void Poke(uint heapOffset, ReadOnlySpan<byte> data) => Send($"poke 0x{heapOffset:X8} 0x{Convert.ToHexString(data)}");

    /// <summary>Bytes from an absolute address (from <see cref="PointerAll"/>), or null.</summary>
    public byte[]? PeekAbsolute(ulong address, int size)
    {
        var reply = _link.Request($"peekAbsolute 0x{address:X16} {size}", SysBotReply.Bytes);
        return reply != null && reply.Length == size ? reply : null;
    }

    /// <summary>
    /// Several absolute reads in ONE request (sys-botbase "peekAbsoluteMulti"), the answers back to back; null when it fails.
    /// Keep it to about 10 reads of 0x500 bytes: sys-botbase-cpp has a fixed 3 MB heap and stops answering after big requests.
    /// </summary>
    public byte[]? PeekAbsoluteMulti(IReadOnlyList<(ulong Address, int Size)> reads)
    {
        var total = reads.Sum(r => r.Size);
        var reply = _link.Request("peekAbsoluteMulti" + string.Concat(reads.Select(r => $" 0x{r.Address:X} {r.Size}")), SysBotReply.Bytes);
        return reply != null && reply.Length == total ? reply : null;
    }

    /// <summary>The game's main module and heap start (absolute), or 0 when sys-botbase doesn't say.</summary>
    public ulong MainBase() => HexValue("getMainNsoBase");
    public ulong HeapBase() => HexValue("getHeapBase");

    private ulong HexValue(string cmd)
    {
        var reply = _link.Request(cmd, SysBotReply.Value);
        if (reply == null) return 0;
        if (_link.IsUsb) return reply.Length >= 8 ? BinaryPrimitives.ReadUInt64LittleEndian(reply) : 0;
        return ulong.TryParse(Encoding.ASCII.GetString(reply).Trim(), System.Globalization.NumberStyles.HexNumber, null, out var a) ? a : 0;
    }

    /// <summary>Bytes from the game's main module (sys-botbase "peekMain"), or null.</summary>
    public byte[]? PeekMain(ulong offset, int size)
    {
        var reply = _link.Request($"peekMain 0x{offset:X16} {size}", SysBotReply.Bytes);
        return reply != null && reply.Length == size ? reply : null;
    }

    /// <summary>Sets the console's network clock (sys-botbase-cpp 3.x; the clock games see follows it while it's synchronized via the internet).</summary>
    public bool SetTime(long unixSeconds) => _link.Request($"setSwitchTime {unixSeconds}", SysBotReply.Bytes) is { Length: >= 1 } r && r[0] == 1;

    /// <summary>The clock that games see, in Unix seconds, or null.</summary>
    public long? GetTime() => _link.Request("getSwitchTime", SysBotReply.Bytes) is { Length: 8 } r && BinaryPrimitives.ReadInt64LittleEndian(r) is > 0 and var t ? t : null;

    /// <summary>Writes bytes at an absolute address (sys-botbase "pokeAbsolute").</summary>
    public void PokeAbsolute(ulong address, ReadOnlySpan<byte> data) => Send($"pokeAbsolute 0x{address:X16} 0x{Convert.ToHexString(data)}");

    /// <summary>
    /// Follows a pointer chain (first jump from the game's main module, the last one added, not followed) and returns the
    /// absolute address, or 0 when the chain can't be followed right now (e.g. the menu it points into isn't open).
    /// </summary>
    public ulong PointerAll(IReadOnlyList<long> jumps)
    {
        var reply = _link.Request("pointerAll" + string.Concat(jumps.Select(j => " " + j)), SysBotReply.Value);
        if (reply == null) return 0;
        if (_link.IsUsb) return reply.Length >= 8 ? BinaryPrimitives.ReadUInt64LittleEndian(reply) : 0;
        var text = Encoding.ASCII.GetString(reply).Trim();
        return ulong.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var a) ? a : 0;
    }

    /// <summary>The running game's own version ("1.3.2"), or null when sys-botbase doesn't say.</summary>
    public string? GameVersionText(int timeoutMs = 5000)
    {
        _link.ReadTimeoutMs = timeoutMs;
        try { return _link.Request("game version", SysBotReply.Text) is { } v ? Encoding.ASCII.GetString(v).Replace(((char)0).ToString(), "").Trim() : null; }
        catch (IOException) { return null; }
        finally { _link.ReadTimeoutMs = 15000; }
    }

    /// <summary>Holds a button for <paramref name="holdMs"/>, then waits <paramref name="waitMs"/>.</summary>
    public void PressAndHold(string button, int holdMs, int waitMs)
    {
        if (!_controller) throw new InvalidOperationException("This sys-botbase session is read-only.");
        Send("press " + button); Thread.Sleep(holdMs); Send("release " + button); Thread.Sleep(waitMs);
    }

    /// <summary>
    /// sys-botbase's version ("2.5", "3.33", ...), or null if it doesn't say. Very old versions don't know the command and
    /// never answer, so this waits only <paramref name="timeoutMs"/> (the session isn't usable afterwards if it timed out).
    /// </summary>
    public string? Version(int timeoutMs = 3000)
    {
        _link.ReadTimeoutMs = timeoutMs;
        try
        {
            var version = _link.Request("getVersion", SysBotReply.Text) is { } v ? Encoding.ASCII.GetString(v).Trim() : null;
            if (version != null && !_link.IsUsb) SysBotBaseInstaller.Remember(_link.Address, version);
            return version;
        }
        catch (IOException) { return null; }
    }

    /// <summary>Leaves no button held (R especially) and detaches the virtual controller cleanly.</summary>
    public void Dispose()
    {
        if (_controller) LetGo();
        _link.Dispose();
    }

    private void LetGo()
    {
        try { foreach (var b in AllButtons) Send("release " + b); Send("detachController"); Thread.Sleep(200); } catch { }
    }
}

/// <summary>What a request answers: a hex value (title ID), hex bytes (peek), a hex picture, or plain text (version).</summary>
internal enum SysBotReply { Value, Bytes, Image, Text }

/// <summary>A transport to sys-botbase. Commands without an answer are just sent; requests return the answer's payload.</summary>
internal abstract class SysBotLink : IDisposable
{
    public abstract bool IsUsb { get; }
    /// <summary>Which Switch this is ("host:port", or "usb").</summary>
    public abstract string Address { get; }
    /// <summary>How long a request waits for its answer.</summary>
    public abstract int ReadTimeoutMs { set; }
    public virtual bool NoDelay { set { } }
    public abstract void Send(string cmd);
    /// <summary>The decoded answer (WiFi: the hex line turned into bytes; USB: the raw bytes), or null for an error answer.</summary>
    public abstract byte[]? Request(string cmd, SysBotReply kind);
    /// <summary>Everything sys-botbase sent that nobody asked for (error lines from presses), without waiting.</summary>
    public abstract string TakePending();
    public abstract void Dispose();
}

/// <summary>WiFi: one text line per command ("\r\n"), answers are text lines (hex for data).</summary>
internal sealed class WifiLink : SysBotLink
{
    private TcpClient _c = null!;
    private NetworkStream _s = null!;
    private readonly byte[] _buf = new byte[1 << 16];
    private int _start, _end;

    /// <summary>
    /// Connects. sys-botbase-cpp rebuilds its listening socket every time a client leaves; a connection that arrives in that
    /// moment is reset at once ("forcibly closed" on the first request). So the new connection is watched for 150 ms and made
    /// again (up to 3 times) when it was reset.
    /// <paramref name="noDelay"/>: every command leaves at once. Without it Windows may hold a release back until the press
    /// before it is confirmed, which is too slow for the turbo button.
    /// </summary>
    public WifiLink(string host, int port, bool noDelay = false)
    {
        Address = $"{host}:{port}";
        for (var attempt = 0; ; attempt++)
        {
            _c = new TcpClient();
            if (string.IsNullOrWhiteSpace(host) || !_c.ConnectWithin(host, port, 3000) || !_c.Connected)
            {
                _c.Dispose();
                throw new IOException($"sys-botbase doesn't answer at {host}:{port}.");
            }
            _c.ReceiveTimeout = 15000;
            _c.NoDelay = noDelay;
            _s = _c.GetStream();
            Thread.Sleep(150);
            if (!ResetAtOnce() || attempt == 2) return;
            _c.Dispose();
            Thread.Sleep(500);
        }
    }

    /// <summary>The connection was closed / reset right after it was made (readable with nothing to read).</summary>
    private bool ResetAtOnce()
    {
        try { return _c.Client.Poll(0, SelectMode.SelectRead) && _c.Client.Available == 0; }
        catch (SocketException) { return true; }
    }

    public override bool IsUsb => false;
    public override string Address { get; }
    public override int ReadTimeoutMs { set => _c.ReceiveTimeout = value; }
    public override bool NoDelay { set => _c.NoDelay = value; }

    public override void Send(string cmd)
    {
        var b = Encoding.ASCII.GetBytes(cmd + "\r\n");
        _s.Write(b, 0, b.Length);
    }

    public override byte[]? Request(string cmd, SysBotReply kind)
    {
        TakePending();
        Send(cmd);
        return ReadAnswer(kind);
    }

    private byte[]? ReadAnswer(SysBotReply kind)
    {
        // 2.x: a failed request answers error lines ("svc...", "pmdmnt...") and then a blank line; 3.x answers "0".
        for (var i = 0; i < 8; i++)
        {
            var line = ReadLine()?.Trim();
            if (line == null) return null;
            if (line.Length == 0) return null;                 // the blank line after 2.x error lines
            if (kind == SysBotReply.Text) return Encoding.ASCII.GetBytes(line);
            if (line.Length % 2 == 0 && line.All(Uri.IsHexDigit) && line.Length >= (kind == SysBotReply.Image ? 1000 : 2))
                return kind == SysBotReply.Value ? Encoding.ASCII.GetBytes(line) : Convert.FromHexString(line);
            if (line == "0") return null;                      // 3.x: the read failed
            // an error line: more may follow (2.x), keep reading
        }
        return null;
    }

    private string? ReadLine()
    {
        var sb = new StringBuilder();
        while (true)
        {
            var nl = Array.IndexOf(_buf, (byte)'\n', _start, _end - _start);
            if (nl >= 0)
            {
                sb.Append(Encoding.ASCII.GetString(_buf, _start, nl - _start));
                _start = nl + 1;
                return sb.ToString().TrimEnd('\r');
            }
            sb.Append(Encoding.ASCII.GetString(_buf, _start, _end - _start));
            _start = _end = 0;
            var n = _s.Read(_buf, 0, _buf.Length);
            if (n <= 0) return sb.Length > 0 ? sb.ToString() : null;
            _end = n;
        }
    }

    public override string TakePending()
    {
        var sb = new StringBuilder();
        while (_start < _end || _c.Available > 0)
        {
            if (_start == _end) { _end = _s.Read(_buf, 0, _buf.Length); _start = 0; if (_end <= 0) { _end = 0; break; } }
            sb.Append(Encoding.ASCII.GetString(_buf, _start, _end - _start));
            _start = _end = 0;
        }
        return sb.ToString();
    }

    public override void Dispose() => _c.Dispose();
}

/// <summary>
/// USB (usb-botbase protocol, as SysBot.NET speaks it): each command is a 4-byte little-endian length (command + 2) followed by
/// the command without "\r\n"; each answer is a 4-byte length followed by the raw bytes (no hex). The Switch shows up as
/// VID 057E / PID 3000 and needs the WinUSB driver (Zadig) - <see cref="WinUsbDevice"/>.
/// </summary>
internal sealed class UsbLink : SysBotLink
{
    private readonly WinUsbDevice _dev;

    public UsbLink()
    {
        if (!OsInfo.IsWindows) throw new IOException("The USB connection to the Switch works on Windows only - use WiFi (Settings).");
        _dev = WinUsbDevice.Open(0x057E, 0x3000) ?? throw new IOException(
            "No Switch running sys-botbase is connected by USB. Plug the Switch (out of the dock) into this PC with a USB-C cable, " +
            "set sys-botbase to USB (Switch card → sys-botbase), and install the WinUSB driver for it with Zadig once.");
    }

    public override bool IsUsb => true;
    public override string Address => "usb";
    public override int ReadTimeoutMs { set => _dev.TimeoutMs = (uint)value; }

    public override void Send(string cmd)
    {
        var body = Encoding.ASCII.GetBytes(cmd);
        var head = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(head, (uint)body.Length + 2);
        _dev.Write(head);
        _dev.Write(body);
    }

    /// <summary>
    /// The raw answer, or null when there's none: sys-botbase-cpp sends NOTHING over USB when a result is empty (e.g. a
    /// failed screenshot), so a request that times out is treated as "no answer" rather than an error. A failed memory read
    /// answers "0\n" - callers check the length they expect.
    /// </summary>
    public override byte[]? Request(string cmd, SysBotReply kind)
    {
        Send(cmd);
        try
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(_dev.ReadExactly(4));
            return size <= 0 || size > 0x200000 ? null : _dev.ReadExactly(size);
        }
        catch (TimeoutException) { return null; }
    }

    public override string TakePending() => ""; // USB answers only requests

    public override void Dispose() => _dev.Dispose();
}

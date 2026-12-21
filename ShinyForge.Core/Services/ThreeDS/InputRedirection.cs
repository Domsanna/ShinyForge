using System.Net.Sockets;

namespace ShinyForge.Services.ThreeDS;

[Flags]
public enum N3DSButton : uint
{
    None = 0,
    A = 1 << 0, B = 1 << 1, Select = 1 << 2, Start = 1 << 3,
    Right = 1 << 4, Left = 1 << 5, Up = 1 << 6, Down = 1 << 7,
    R = 1 << 8, L = 1 << 9, X = 1 << 10, Y = 1 << 11,
}

/// <summary>
/// Sends controller input to a 3DS running Luma3DS with Rosalina's InputRedirection started (Rosalina menu → InputRedirection).
/// One UDP packet (port 4950, 20 bytes, little endian) is the whole controller: HID buttons (active-low, neutral 0xFFF), touch
/// (x | y &lt;&lt; 12 | 1 &lt;&lt; 24 in 0..4095, 0x02000000 = none), circle pad (x | y &lt;&lt; 12 around 0x800, ±0x5D0), New 3DS extras
/// (C-stick, ZL / ZR; 0x80800081 neutral) and special buttons (HOME / POWER). Layout and scaling as in Luma3DS's
/// input_redirection.c and TPPFLUSH (hlixed / u93132, MIT), whose Python script ShinyForge used before.
/// <para>UDP has no acknowledgement and the 3DS keeps the last state it got, so every change is sent several times, and with
/// <see cref="StartHeartbeat"/> the current state is re-sent every 50 ms: a lost "release" is corrected within 50 ms instead of
/// leaving a button held.</para>
/// <para>With <see cref="ShinyForgeLink"/> running on the 3DS the state goes over its TCP connection instead: every change is
/// acknowledged, the 3DS itself keeps re-sending it to Rosalina, presses / tilts / taps run as macros timed on the console,
/// and a lost connection releases everything on the 3DS.</para>
/// </summary>
public sealed class InputRedirection : IDisposable
{
    public const int Port = 4950;
    private const uint NeutralHid = 0xFFF, NoTouch = 0x02000000, NeutralPad = 0x007FF7FF, NeutralN3DS = 0x80800081;
    private const int PadBound = 0x5D0, CStickBound = 0x7F;
    public const int TouchWidth = 320, TouchHeight = 240;

    private readonly UdpClient _udp = new();
    private readonly ShinyForgeLink? _link;
    private readonly object _gate = new();
    private Timer? _heartbeat;
    private N3DSButton _held;
    private uint _pad = NeutralPad, _touch = NoTouch;
    private double _cx, _cy;     // C-stick, -1..1
    private byte _zlzr;          // ZL = 2, ZR = 4
    private uint _special;       // HOME = 1, POWER = 2, POWER held long = 4
    // a PC controller's state, on top of the keyboard / mouse one (both count; a moved stick wins over the resting one)
    private N3DSButton _gpHeld;
    private byte _gpZlzr;
    private uint _gpSpecial;
    private double _gpPx, _gpPy, _gpCx, _gpCy;

    public InputRedirection(string host, ShinyForgeLink? link = null)
    {
        Host = host;
        _link = link;
        _udp.Connect(host, Port);
    }

    public string Host { get; }

    /// <summary>True when the input goes through ShinyForge Link (acknowledged, console-timed).</summary>
    public bool ViaLink => _link != null;

    private byte[] Packet()
    {
        lock (_gate)
        {
            var p = new byte[20];
            BitConverter.GetBytes(NeutralHid & ~(uint)(_held | _gpHeld)).CopyTo(p, 0);
            BitConverter.GetBytes(_touch).CopyTo(p, 4);
            BitConverter.GetBytes(_gpPx != 0 || _gpPy != 0 ? PadValue(_gpPx, _gpPy) : _pad).CopyTo(p, 8);
            var n3ds = NeutralN3DS;
            var (cx, cy) = _gpCx != 0 || _gpCy != 0 ? (_gpCx, _gpCy) : (_cx, _cy);
            var zlzr = (byte)(_zlzr | _gpZlzr);
            if (cx != 0 || cy != 0 || zlzr != 0)
            {
                // the C-stick is rotated 45° (TuxSH)
                var rx = (int)((cx + cy) * Math.Sqrt(0.5) * CStickBound + 0x80) & 0xFF;
                var ry = (int)((cy - cx) * Math.Sqrt(0.5) * CStickBound + 0x80) & 0xFF;
                n3ds = (uint)(ry << 24 | rx << 16 | zlzr << 8 | 0x81);
            }
            BitConverter.GetBytes(n3ds).CopyTo(p, 12);
            BitConverter.GetBytes(_special | _gpSpecial).CopyTo(p, 16);
            return p;
        }
    }

    /// <summary>The packet for the current state (tests).</summary>
    internal byte[] CurrentPacket() => Packet();

    private void SendOnce()
    {
        var p = Packet();
        if (_link != null) _link.SetState(p);
        else _udp.Send(p, p.Length);
    }

    /// <summary>ShinyForge Link: runs (change, ms) steps on the console; the state stays as the last step left it.</summary>
    private void RunSteps(params (Action Change, int Ms)[] steps)
    {
        var list = new List<LinkStep>(steps.Length);
        foreach (var (change, ms) in steps)
        {
            lock (_gate) change();
            list.Add(new LinkStep(Packet(), ms));
        }
        _link!.Macro(list, keepLast: true);
    }

    /// <summary>Send the current state <paramref name="times"/> times, 10 ms apart.</summary>
    public void Flush(int times = 3)
    {
        if (_link != null) { SendOnce(); return; }   // acknowledged: once is enough
        for (var i = 0; i < times; i++)
        {
            SendOnce();
            Thread.Sleep(10);
        }
    }

    /// <summary>Keep transmitting the current state for <paramref name="ms"/> milliseconds.</summary>
    public void HoldFor(int ms)
    {
        if (_link != null) { Thread.Sleep(Math.Max(0, ms)); return; }   // the 3DS keeps the state up itself
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end)
        {
            SendOnce();
            Thread.Sleep(10);
        }
    }

    /// <summary>Re-sends the current state every 50 ms until <see cref="Dispose"/>.</summary>
    public void StartHeartbeat()
    {
        if (_link != null) return;   // the 3DS keeps re-sending on its own
        lock (_gate) _heartbeat ??= new Timer(_ => { try { SendOnce(); } catch { /* the 3DS went away: the next send says so */ } }, null, 50, 50);
    }

    public void Press(N3DSButton buttons, int holdMs = 150, int afterMs = 150)
    {
        if (_link != null)
        {
            RunSteps((() => _held |= buttons, holdMs), (() => _held &= ~buttons, afterMs));
            return;
        }
        lock (_gate) _held |= buttons;
        HoldFor(holdMs);
        lock (_gate) _held &= ~buttons;
        Flush(5);
        HoldFor(afterMs);
    }

    /// <summary>Tilts the circle pad (dx / dy in -1..1) for <paramref name="ms"/> milliseconds, then centres it.</summary>
    public void Tilt(int dx, int dy, int ms)
    {
        if (_link != null)
        {
            RunSteps((() => _pad = PadValue(dx, dy), ms), (() => _pad = NeutralPad, 100));
            return;
        }
        SetCirclePad(dx, dy);
        HoldFor(ms);
        SetCirclePad(0, 0);
        Flush(5);
        HoldFor(100);
    }

    /// <summary>Holds a button by name (A, ZL, DPADUP, HOME...) until <see cref="Release"/>.</summary>
    public void Hold(string button) { Set(button, true); Flush(3); }

    public void Release(string button) { Set(button, false); Flush(3); }

    /// <summary>POWER held long: the HOME Menu closes the game and turns the 3DS off (a short press of "POWER" only opens the
    /// 3DS's power screen). Everything is let go first. Through ShinyForge Link it works with InputRedirection off too.</summary>
    public void PowerOff()
    {
        ReleaseAll();
        if (_link != null) { _link.PowerOff(); return; }
        lock (_gate) _special = 4;   // Rosalina passes it on once, when it appears
        HoldFor(150);
        lock (_gate) _special = 0;
        Flush(5);
    }

    private void Set(string button, bool down)
    {
        lock (_gate)
        {
            switch (button.ToUpperInvariant())
            {
                case "ZL": _zlzr = (byte)(down ? _zlzr | 2 : _zlzr & ~2); return;
                case "ZR": _zlzr = (byte)(down ? _zlzr | 4 : _zlzr & ~4); return;
                case "HOME": _special = down ? _special | 1 : _special & ~1u; return;
                case "POWER": _special = down ? _special | 2 : _special & ~2u; return;
            }
            var b = button.ToUpperInvariant() switch
            {
                "A" => N3DSButton.A, "B" => N3DSButton.B, "X" => N3DSButton.X, "Y" => N3DSButton.Y, "L" => N3DSButton.L, "R" => N3DSButton.R,
                "START" => N3DSButton.Start, "SELECT" => N3DSButton.Select, "DPADUP" => N3DSButton.Up, "DPADDOWN" => N3DSButton.Down,
                "DPADLEFT" => N3DSButton.Left, "DPADRIGHT" => N3DSButton.Right,
                _ => throw new ArgumentException("Unknown 3DS button: " + button),
            };
            _held = down ? _held | b : _held & ~b;
        }
    }

    /// <summary>
    /// A PC controller's whole state (buttons, ZL / ZR, HOME, circle pad and C-stick in -1..1), sent at once when it changed.
    /// It adds to what the keyboard and the window's buttons hold. Returns true when something was sent.
    /// </summary>
    public bool SetGamepad(N3DSButton held, bool zl, bool zr, bool home, double padX, double padY, double cX, double cY)
    {
        lock (_gate)
        {
            var zlzr = (byte)((zl ? 2 : 0) | (zr ? 4 : 0));
            var special = home ? 1u : 0u;
            static double R(double v) => Math.Round(Math.Clamp(v, -1, 1), 2);   // stick noise below 1% isn't a change
            (padX, padY, cX, cY) = (R(padX), R(padY), R(cX), R(cY));
            if (held == _gpHeld && zlzr == _gpZlzr && special == _gpSpecial && padX == _gpPx && padY == _gpPy && cX == _gpCx && cY == _gpCy) return false;
            (_gpHeld, _gpZlzr, _gpSpecial, _gpPx, _gpPy, _gpCx, _gpCy) = (held, zlzr, special, padX, padY, cX, cY);
        }
        SendOnce();
        return true;
    }

    /// <summary>The circle pad at x / y in -1..1 (0, 0 = centre), without sending.</summary>
    public void SetCirclePad(double x, double y)
    {
        lock (_gate) _pad = PadValue(x, y);
    }

    /// <summary>A whole controller state (20-byte packet): these buttons held and the circle pad at x / y in -1..1.</summary>
    public static byte[] StateFor(N3DSButton held, double padX, double padY)
    {
        var p = new byte[20];
        BitConverter.GetBytes(NeutralHid & ~(uint)held).CopyTo(p, 0);
        BitConverter.GetBytes(NoTouch).CopyTo(p, 4);
        BitConverter.GetBytes(PadValue(padX, padY)).CopyTo(p, 8);
        BitConverter.GetBytes(NeutralN3DS).CopyTo(p, 12);
        return p;
    }

    /// <summary>Plays recorded steps on the 3DS (ShinyForge Link only); the controller is neutral afterwards.</summary>
    public void Play(IReadOnlyList<LinkStep> steps)
    {
        if (_link == null) throw new InvalidOperationException("Replaying a taught movement needs ShinyForge Link on the 3DS.");
        if (steps.Count == 0) return;
        lock (_gate) { _held = N3DSButton.None; _pad = NeutralPad; }
        _link.Macro(steps);
    }

    private static uint PadValue(double x, double y)
    {
        x = Math.Clamp(x, -1, 1); y = Math.Clamp(y, -1, 1);
        return x == 0 && y == 0 ? NeutralPad : (uint)(((int)(x * PadBound) + 0x800) | ((int)(y * PadBound) + 0x800) << 12);
    }

    public void CirclePad(double x, double y) { SetCirclePad(x, y); Flush(3); }

    /// <summary>The New 3DS C-stick at x / y in -1..1.</summary>
    public void CStick(double x, double y)
    {
        lock (_gate) { _cx = Math.Clamp(x, -1, 1); _cy = Math.Clamp(y, -1, 1); }
        Flush(3);
    }

    /// <summary>Touches the bottom screen at (x, y) in 320 x 240 for <paramref name="seconds"/>, then lets go.</summary>
    public void Touch(int x, int y, double seconds = 0.15)
    {
        x = Math.Clamp(x, 0, TouchWidth - 1); y = Math.Clamp(y, 0, TouchHeight - 1);
        if (_link != null)
        {
            var at = TouchValue(x, y);
            RunSteps((() => _touch = at, (int)(seconds * 1000)), (() => _touch = NoTouch, 50));
            return;
        }
        lock (_gate) _touch = TouchValue(x, y);
        HoldFor((int)(seconds * 1000));
        lock (_gate) _touch = NoTouch;
        Flush(5);
    }

    private static uint TouchValue(int x, int y) => (uint)(x * 4096 / TouchWidth | y * 4096 / TouchHeight << 12 | 1 << 24);

    /// <summary>Drags a finger across the bottom screen from (x1, y1) to (x2, y2) in <paramref name="ms"/> milliseconds.</summary>
    public void Swipe(int x1, int y1, int x2, int y2, int ms = 300)
    {
        var n = Math.Clamp(ms / 16, 2, 120);
        var points = Enumerable.Range(0, n + 1).Select(i => TouchValue(
            Math.Clamp(x1 + (x2 - x1) * i / n, 0, TouchWidth - 1), Math.Clamp(y1 + (y2 - y1) * i / n, 0, TouchHeight - 1))).ToList();
        if (_link != null)
        {
            RunSteps(points.Select(p => ((Action)(() => _touch = p), ms / n)).Append((() => _touch = NoTouch, 50)).ToArray());
            return;
        }
        foreach (var p in points) { lock (_gate) _touch = p; HoldFor(ms / n); }
        lock (_gate) _touch = NoTouch;
        Flush(5);
    }

    /// <summary>Everything back to neutral: the 3DS's own buttons work normally again.</summary>
    public void ReleaseAll()
    {
        lock (_gate)
        {
            _held = N3DSButton.None;
            _pad = NeutralPad; _touch = NoTouch; _cx = _cy = 0; _zlzr = 0; _special = 0;
            _gpHeld = N3DSButton.None; _gpZlzr = 0; _gpSpecial = 0; _gpPx = _gpPy = _gpCx = _gpCy = 0;
        }
        Flush(5);
    }

    public void Dispose()
    {
        lock (_gate) { _heartbeat?.Dispose(); _heartbeat = null; }
        try { ReleaseAll(); } catch { }
        _udp.Dispose();
    }
}

using System.Runtime.InteropServices;

namespace ShinyForge.Services.Input;

/// <summary>One read of a PC controller: buttons (Xbox names), sticks in -1..1 (up = +y) and triggers in 0..1.</summary>
public readonly record struct PadState(uint Buttons, double LX, double LY, double RX, double RY, double LT, double RT)
{
    public const uint Up = 0x0001, Down = 0x0002, Left = 0x0004, Right = 0x0008, Start = 0x0010, Back = 0x0020,
                      LStick = 0x0040, RStick = 0x0080, LB = 0x0100, RB = 0x0200, Guide = 0x0400, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

    public bool Has(uint b) => (Buttons & b) != 0;
}

/// <summary>
/// PC controllers through XInput (Windows): Xbox controllers, and every pad that speaks XInput (most 8BitDo, PowerA,
/// Logitech pads; PlayStation and Switch Pro controllers through Steam Input or DS4Windows). XInput reads the controller
/// even while another window (3DS Capture) has the focus. The Guide button is read too (XInputGetStateEx).
/// </summary>
public static class XInputPad
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XState
    {
        public uint Packet;
        public ushort Buttons;
        public byte LT, RT;
        public short LX, LY, RX, RY;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "#100")] private static extern int GetStateEx(int user, out XState state);
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern int GetState(int user, out XState state);

    private static bool _noEx;

    /// <summary>Reads controller <paramref name="user"/> (0-3), or null when none is connected there (or not on Windows).</summary>
    public static PadState? Read(int user)
    {
        if (!OperatingSystem.IsWindows()) return null;
        XState s;
        int r;
        try
        {
            if (!_noEx)
                try { r = GetStateEx(user, out s); }
                catch (EntryPointNotFoundException) { _noEx = true; r = GetState(user, out s); }
            else r = GetState(user, out s);
        }
        catch (DllNotFoundException) { return null; }
        if (r != 0) return null;
        return new PadState(s.Buttons, Stick(s.LX), Stick(s.LY), Stick(s.RX), Stick(s.RY), s.LT / 255.0, s.RT / 255.0);
    }

    /// <summary>The first connected controller and its number, or null.</summary>
    public static (int User, PadState State)? First()
    {
        for (int i = 0; i < 4; i++)
            if (Read(i) is { } s) return (i, s);
        return null;
    }

    /// <summary>A stick axis in -1..1 with a dead zone (the Xbox one: about 24%), so a resting stick reads exactly 0.</summary>
    public static double Stick(short v)
    {
        const double dead = 7849.0 / 32767.0;
        var x = Math.Max(-1, v / 32767.0);
        if (Math.Abs(x) < dead) return 0;
        return Math.Sign(x) * (Math.Abs(x) - dead) / (1 - dead);
    }
}

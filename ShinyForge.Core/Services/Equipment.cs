using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// "Is the hardware for this feature plugged in?" - checked before ShinyForge opens an outside program, so the user is told
/// what's missing instead of getting a program that shows nothing. Detection is by USB vendor / product (Windows) and by the
/// video sources FFmpeg sees; it can't know every board, so callers let the user open the program anyway.
/// Elsewhere (macOS / Linux) USB isn't inspected: null = "can't tell".
/// </summary>
public static class Equipment
{
    /// <summary>A 3DS / DS capture board (3dscapture.com boards use FTDI chips: FT600 0403:601E - the user's own board -,
    /// FT601 0403:601F, FT232H 0403:6014).</summary>
    public static bool? ThreeDSCaptureBoard() =>
        OsInfo.IsWindows ? new ushort[] { 0x601E, 0x601F, 0x6014 }.Any(pid => WinUsbDevice.IsConnected(0x0403, pid)) : null;

    /// <summary>
    /// A microcontroller Pokémon Automation can use as a controller: ESP32-S3 (303A), Raspberry Pi Pico W / RP2040 (2E8A),
    /// or an ESP32 behind a USB-serial bridge from Silicon Labs (CP210x, 10C4) or WCH (CH340 / CH343 / CH9102, 1A86) - the
    /// whole vendor, like <see cref="PokeldnService.FindBoards"/>: ESP32-S3 DevKits' "COM" socket is a CH343 (1A86:55D3).
    /// </summary>
    public static bool? Microcontroller() =>
        OsInfo.IsWindows
            ? WinUsbDevice.IsVendorConnected(0x303A) || WinUsbDevice.IsVendorConnected(0x2E8A)
              || WinUsbDevice.IsVendorConnected(0x10C4) || WinUsbDevice.IsVendorConnected(0x1A86)
            : null;

    /// <summary>Video capture devices (capture cards, cameras) as FFmpeg lists them.</summary>
    public static List<string> VideoSources()
    {
        try { return RecordingService.ListDevices().Video.ToList(); }
        catch { return new(); }
    }
}

using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace ShinyForge.Services.ThreeDS;

/// <summary>A picture of one 3DS screen, scaled to its native size (top 400 x 240, bottom 320 x 240), RGB.</summary>
public sealed class Frame
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Rgb { get; }

    public Frame(int width, int height, byte[] rgb) { Width = width; Height = height; Rgb = rgb; }

    public (int R, int G, int B) At(int x, int y)
    {
        var i = (y * Width + x) * 3;
        return (Rgb[i], Rgb[i + 1], Rgb[i + 2]);
    }

    /// <summary>Share of pixels in the rectangle that match.</summary>
    public double Share(int x0, int y0, int x1, int y1, Func<int, int, int, bool> match)
    {
        int n = 0, hit = 0;
        for (int y = Math.Max(0, y0); y < Math.Min(Height, y1); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(Width, x1); x++)
            {
                var i = (y * Width + x) * 3;
                n++;
                if (match(Rgb[i], Rgb[i + 1], Rgb[i + 2])) hit++;
            }
        return n == 0 ? 0 : (double)hit / n;
    }

    public double Mean()
    {
        long s = 0;
        foreach (var b in Rgb) s += b;
        return Rgb.Length == 0 ? 0 : (double)s / Rgb.Length;
    }

    /// <summary>Scales <paramref name="src"/> (any size, RGB) to width x height, keeping the picture's 5:3 / 4:3 shape
    /// (black bars around it in the window are cut off).</summary>
    public static Frame Scale(int srcW, int srcH, byte[] src, int width, int height)
    {
        // fit the native aspect inside the source (3DS Capture letterboxes when the window has another shape)
        double aspect = (double)width / height;
        int fw = srcW, fh = srcH;
        if ((double)srcW / srcH > aspect) fw = (int)(srcH * aspect); else fh = (int)(srcW / aspect);
        int ox = (srcW - fw) / 2, oy = (srcH - fh) / 2;
        var dst = new byte[width * height * 3];
        for (int y = 0; y < height; y++)
        {
            int sy = oy + Math.Min(fh - 1, (int)((y + 0.5) * fh / height));
            for (int x = 0; x < width; x++)
            {
                int sx = ox + Math.Min(fw - 1, (int)((x + 0.5) * fw / width));
                Array.Copy(src, (sy * srcW + sx) * 3, dst, (y * width + x) * 3, 3);
            }
        }
        return new Frame(width, height, dst);
    }

    /// <summary>Loads a picture file (tests, saved frames).</summary>
    public static Frame Load(string path, int width, int height)
    {
        using var bmp = SKBitmap.Decode(path) ?? throw new IOException("Not a picture: " + path);
        var rgb = new byte[bmp.Width * bmp.Height * 3];
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                var i = (y * bmp.Width + x) * 3;
                rgb[i] = c.Red; rgb[i + 1] = c.Green; rgb[i + 2] = c.Blue;
            }
        return Scale(bmp.Width, bmp.Height, rgb, width, height);
    }

    public void SavePng(string path)
    {
        using var bmp = new SKBitmap(Width, Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var (r, g, b) = At(x, y);
                bmp.SetPixel(x, y, new SKColor((byte)r, (byte)g, (byte)b));
            }
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 90);
        File.WriteAllBytes(path, data.ToArray());
    }
}

/// <summary>
/// Pictures from 3DS Capture's windows ("3DS Capture - Top" / "3DS Capture - Bottom", the USB capture board's program),
/// grabbed straight from the windows (Windows only). Null when the window isn't open.
/// </summary>
public static class Capture3DS
{
    public const string TopTitle = "3DS Capture - Top";
    public const string BottomTitle = "3DS Capture - Bottom";

    public static bool Available => OperatingSystem.IsWindows() && FindWindow(TopTitle) != IntPtr.Zero;

    public static Frame? Top() => Grab(TopTitle, 400, 240);

    public static Frame? Bottom() => Grab(BottomTitle, 320, 240);

    private static Frame? Grab(string title, int width, int height)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var h = FindWindow(title);
        if (h == IntPtr.Zero) return null;
        // a minimized window gives no picture (a "show desktop" minimized 3DS Capture during a real Sun hunt): put it back
        // without taking the focus, then grab it
        if (IsIconic(h))
        {
            ShowWindow(h, 4);   // SW_SHOWNOACTIVATE
            Thread.Sleep(300);
            if (IsIconic(h)) return null;
        }
        if (!GetClientRect(h, out var rc) || rc.Right < 8 || rc.Bottom < 8) return null;
        int w = rc.Right, ht = rc.Bottom;
        var screenDc = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFO { biSize = 40, biWidth = w, biHeight = -ht, biPlanes = 1, biBitCount = 32 };
        var dib = CreateDIBSection(dc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(dc, dib);
        try
        {
            if (!PrintWindow(h, dc, 3)) return null;   // PW_CLIENTONLY | PW_RENDERFULLCONTENT
            var bgra = new byte[w * ht * 4];
            Marshal.Copy(bits, bgra, 0, bgra.Length);
            var rgb = new byte[w * ht * 3];
            for (int i = 0, j = 0; i < bgra.Length; i += 4, j += 3) { rgb[j] = bgra[i + 2]; rgb[j + 1] = bgra[i + 1]; rgb[j + 2] = bgra[i]; }
            return Frame.Scale(w, ht, rgb, width, height);
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(dib);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static IntPtr FindWindow(string start)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, 256);
            if (sb.ToString().StartsWith(start, StringComparison.Ordinal) && IsWindowVisible(h)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        public int colors;
    }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
}

/// <summary>What the 3DS is showing, as far as the hunter needs to know.</summary>
public enum ScreenState { Unknown, Overworld, Battle, BattleMenu, Map, Dark }

/// <summary>
/// Recognises Sun / Moon / Ultra Sun / Ultra Moon screens from 3DS Capture pictures. Measured on a real 3DS (Ultra Moon):
/// the overworld's bottom screen is the red Rotom Dex frame; the battle command menu has the pink FIGHT and the cyan RUN
/// button (RUN glows when selected); the town map has a blue title bar; a wild Pokémon's HP bar sits top-right during a
/// battle; screen changes fade to black.
/// </summary>
public static class Screen7
{
    /// <summary><paramref name="SunMoonMenu"/>: Sun / Moon's battle menu - no RUN glow to go by, so RUN is tapped on the touch screen.</summary>
    public sealed record Reading(ScreenState State, bool RunSelected, string Why, bool SunMoonMenu = false);

    private static bool Red(int r, int g, int b) => r > 150 && g < 90 && b < 90;
    private static bool Cyan(int r, int g, int b) => b > 180 && g > 150 && r < 120;
    private static bool Pink(int r, int g, int b) => r > 200 && b > 120 && g < 90;
    private static bool BlueBar(int r, int g, int b) => b > 120 && r < 90;
    private static bool BagYellow(int r, int g, int b) => r > 200 && g > 150 && b < 90;
    // Sun / Moon: FIGHT is red-orange flames (Ultra Sun / Ultra Moon: pink), BAG an olive yellow (measured on a real Sun:
    // FIGHT (206, 69, 24) (239, 134, 74), BAG (173, 158, 8) (155, 120, 0) (189, 141, 16))
    private static bool FightRed(int r, int g, int b) => r > 180 && g < 150 && b < 100;
    private static bool ArrowRed(int r, int g, int b) => r > 190 && g < 90 && b < 90;
    private static bool BagOlive(int r, int g, int b) => r is > 130 and <= 200 && g is > 90 and < 175 && b < 40;
    private static bool HpGreen(int r, int g, int b) => g > 150 && r < 150 && b < 120;

    public static Reading Read(Frame? top, Frame? bottom)
    {
        if (bottom != null)
        {
            if (bottom.Mean() < 20 && (top == null || top.Mean() < 20)) return new(ScreenState.Dark, false, "black");
            double side = (bottom.Share(0, 0, 18, 240, Red) + bottom.Share(302, 0, 320, 240, Red)) / 2;
            double frameTop = bottom.Share(0, 0, 320, 20, Red);
            if (side > 0.6 && frameTop > 0.2) return new(ScreenState.Overworld, false, $"Rotom frame {side:0.00}");
            double run = bottom.Share(110, 205, 210, 240, Cyan), pink = bottom.Share(240, 40, 320, 200, Pink), flames = bottom.Share(240, 40, 320, 200, FightRed);
            double fight = Math.Max(pink, flames);
            // the move list leaves the command menu dimmed behind it (pink move bars, cyan RUN still there): the bright yellow
            // BAG button tells the real command menu apart
            double yellow = bottom.Share(0, 140, 60, 200, BagYellow), olive = bottom.Share(0, 140, 60, 200, BagOlive);
            double bag = Math.Max(yellow, olive);
            if (fight > 0.1 && run > 0.2 && bag > 0.25)
            {
                // Sun / Moon: RUN doesn't glow - a red arrow points at the chosen button (0.10 of the patch left of FIGHT on a
                // real Sun when it points at FIGHT; Ultra Moon's menu: 0.045). The arrow blinks (a real Sun frame had none), so
                // its absence doesn't mean RUN is chosen: RunSelected stays false and the hunt bot taps RUN on the touch screen.
                // which menu it is: Sun / Moon's BAG is olive (0.45 of it on a real Sun, Ultra Moon's 0.01), Ultra Sun / Ultra
                // Moon's bright yellow (FIGHT's colour can't tell: Ultra Moon dims its pink to red-orange while RUN is chosen)
                if (olive > yellow)
                {
                    double arrow = bottom.Share(228, 105, 252, 128, ArrowRed);
                    return new(ScreenState.BattleMenu, false, $"FIGHT {fight:0.00} RUN {run:0.00} arrow {arrow:0.00}", SunMoonMenu: fight > 0.45 && run > 0.45);
                }
                return new(ScreenState.BattleMenu, run > 0.45, $"FIGHT {fight:0.00} RUN {run:0.00}");
            }
            if (bottom.Share(0, 0, 320, 18, BlueBar) > 0.5 && side < 0.1) return new(ScreenState.Map, false, "map title bar");
        }
        if (top != null)
        {
            if (top.Share(280, 14, 395, 24, HpGreen) > 0.12) return new(ScreenState.Battle, false, "wild HP bar");
            if (bottom == null && top.Mean() < 20) return new(ScreenState.Dark, false, "black");
        }
        return new(ScreenState.Unknown, false, "");
    }

    /// <summary>What 3DS Capture shows right now (Unknown when it isn't open).</summary>
    public static Reading Now() => Read(Capture3DS.Top(), Capture3DS.Bottom());
}

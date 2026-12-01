using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services.HomeSorter;

/// <summary>Text recognition and pixel helpers for reading HOME screens.</summary>
public static partial class HomeVision
{
    private static string? Read(RgbImage img, Box b, bool digits = false, string lang = "en")
    {
        if (!TextRecognition.Available) return null;
        var t = TextRecognition.Read(Crop(img, b), lang.Length == 0 ? "en" : lang);
        if (t == null) return null;
        t = t.Trim();
        if (digits) t = t.Replace('O', '0').Replace('o', '0').Replace('I', '1').Replace('l', '1');
        return t.Length == 0 ? null : t;
    }

    private static string Clean(string s) => Regex.Replace(s, @"\s+", " ").Trim(' ', '.', ',', '\'', '"', '|');

    public static RgbImage Crop(RgbImage img, Box b)
    {
        var (x0, y0, w, h) = Px(img, b);
        var px = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(img.Pixels, ((y0 + y) * img.Width + x0) * 3, px, y * w * 3, w * 3);
        return new RgbImage(w, h, px);
    }

    private static (int X, int Y, int W, int H) Px(RgbImage img, Box b)
    {
        var x0 = Math.Clamp((int)(b.X * img.Width), 0, img.Width - 1);
        var y0 = Math.Clamp((int)(b.Y * img.Height), 0, img.Height - 1);
        var w = Math.Clamp((int)(b.W * img.Width), 1, img.Width - x0);
        var h = Math.Clamp((int)(b.H * img.Height), 1, img.Height - y0);
        return (x0, y0, w, h);
    }

    private static IEnumerable<(int R, int G, int B)> Pixels(RgbImage img, Box b)
    {
        var (x0, y0, w, h) = Px(img, b);
        for (var y = y0; y < y0 + h; y++)
            for (var x = x0; x < x0 + w; x++)
            {
                var o = (y * img.Width + x) * 3;
                yield return (img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2]);
            }
    }

    private static int Area(RgbImage img, Box b) { var p = Px(img, b); return p.W * p.H; }
    private static int Count(RgbImage img, Box b, Func<int, int, int, bool> test) => Pixels(img, b).Count(p => test(p.R, p.G, p.B));

    /// <summary>Sum of the R, G and B standard deviations (Pokémon Automation's image_stddev().sum()).</summary>
    public static double StdDevSum(RgbImage img, Box b)
    {
        double sr = 0, sg = 0, sb = 0, qr = 0, qg = 0, qb = 0; var n = 0;
        foreach (var (r, g, bl) in Pixels(img, b)) { n++; sr += r; sg += g; sb += bl; qr += r * r; qg += g * g; qb += bl * bl; }
        double Sd(double s, double q) => Math.Sqrt(Math.Max(0, q / n - s / n * (s / n)));
        return n == 0 ? 0 : Sd(sr, qr) + Sd(sg, qg) + Sd(sb, qb);
    }

    /// <summary>A small grey fingerprint of a slot / screen part, to tell whether it changed.</summary>
    public static byte[] Fingerprint(RgbImage img, Box b, int cells = 12)
    {
        var (x0, y0, w, h) = Px(img, b);
        var f = new byte[cells * cells];
        for (var cy = 0; cy < cells; cy++)
            for (var cx = 0; cx < cells; cx++)
            {
                long sum = 0; var n = 0;
                for (var y = y0 + cy * h / cells; y < y0 + (cy + 1) * h / cells; y++)
                    for (var x = x0 + cx * w / cells; x < x0 + (cx + 1) * w / cells; x++)
                    {
                        var o = (y * img.Width + x) * 3;
                        sum += img.Pixels[o] + img.Pixels[o + 1] + img.Pixels[o + 2]; n++;
                    }
                f[cy * cells + cx] = (byte)(n == 0 ? 0 : sum / (3 * n));
            }
        return f;
    }

    public static double Difference(byte[] a, byte[] b) => a.Length != b.Length ? 255 : a.Zip(b, (x, y) => Math.Abs(x - y)).Average();

    /// <summary>
    /// The little icons of the previous and next Pokémon at the top of the summary (left of L, right of R). After R they
    /// always change (the old Pokémon becomes the previous one), even when two Pokémon in a row look exactly alike.
    /// </summary>
    public static byte[] SummaryNeighbours(RgbImage img) =>
        Fingerprint(img, new Box(0.05, 0.095, 0.04, 0.065), 16).Concat(Fingerprint(img, new Box(0.915, 0.095, 0.04, 0.065), 16)).ToArray();

    /// <summary>One slot's icon in the box view (taken while the cursor is on the box name, so nothing covers the grid).</summary>
    public static RgbImage SlotIcon(RgbImage img, int row, int col) =>
        Crop(img, new Box(0.0734 + 0.0724 * col - 0.031, 0.2315 + 0.1056 * row - 0.053, 0.062, 0.106)); // measured on the user's HOME

    /// <summary>
    /// A small colour print of one slot's icon (16x16 cells, red/green/blue each), taken with the cursor on the box name.
    /// Saved with each Pokémon, so a later run can see at a glance which slots changed since they were read.
    /// </summary>
    public static byte[] IconPrint(RgbImage boxPicture, int slotInBox)
    {
        const int cells = 16;
        var icon = SlotIcon(boxPicture, slotInBox / 6, slotInBox % 6);
        var f = new byte[cells * cells * 3];
        for (var cy = 0; cy < cells; cy++)
            for (var cx = 0; cx < cells; cx++)
            {
                long r = 0, g = 0, b = 0; var n = 0;
                for (var y = cy * icon.Height / cells; y < (cy + 1) * icon.Height / cells; y++)
                    for (var x = cx * icon.Width / cells; x < (cx + 1) * icon.Width / cells; x++)
                    {
                        var o = (y * icon.Width + x) * 3;
                        r += icon.Pixels[o]; g += icon.Pixels[o + 1]; b += icon.Pixels[o + 2]; n++;
                    }
                var i = (cy * cells + cx) * 3;
                if (n == 0) continue;
                f[i] = (byte)(r / n); f[i + 1] = (byte)(g / n); f[i + 2] = (byte)(b / n);
            }
        return f;
    }

    /// <summary>
    /// Is it the same icon? Capture noise moves a cell by a few steps; another Pokémon, or the same one shiny (often only a
    /// few colours change), moves at least one cell a lot. Strict on purpose: when in doubt the slot is read again. Tuned on
    /// Pokémon Automation's HOME sprites (SelfTest homeplan): every shiny told from its regular look, every other Pokémon
    /// told apart, the same icon with heavy capture noise and a brightness shift still the same.
    /// </summary>
    public static bool IconsMatch(byte[] a, byte[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return false;
        double sum = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var d = Math.Abs(a[i] - b[i]);
            if (d > 18) return false;
            sum += d;
        }
        return sum / a.Length < 5;
    }

    /// <summary>The summary's Pokémon picture area, to see when the next Pokémon (R) finished sliding in.</summary>
    public static readonly Box SummaryChangeBox = new(0.388, 0.238, 0.109, 0.062);
}

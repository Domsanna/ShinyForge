using System.Text.RegularExpressions;
using ShinyForge.Services;

namespace ShinyForge.EncounterBot;

/// <summary>
/// Reads Sword / Shield's menus and the Switch's date settings from the capture card's picture. Places are fractions of the picture,
/// measured on a Switch 1 at 1920 x 1080. The words are English.
/// </summary>
public sealed class SwShVision(Func<RgbImage> look) : ISwShEyes
{
    private readonly record struct Rect(double X, double Y, double W, double H);
    private const double W = 1920, H = 1080;
    private static Rect At(double x, double y, double w, double h) => new(x / W, y / H, w / W, h / H);

    // ---------------------------------------------------------------- pixels
    private static (int R, int G, int B) Px(RgbImage m, double x, double y)
    {
        var o = (Math.Clamp((int)(y / H * m.Height), 0, m.Height - 1) * m.Width + Math.Clamp((int)(x / W * m.Width), 0, m.Width - 1)) * 3;
        return (m.Pixels[o], m.Pixels[o + 1], m.Pixels[o + 2]);
    }
    private static bool Near((int R, int G, int B) p, int r, int g, int b, int by = 22) => Math.Abs(p.R - r) <= by && Math.Abs(p.G - g) <= by && Math.Abs(p.B - b) <= by;
    private static int Light((int R, int G, int B) p) => (p.R + p.G + p.B) / 3;

    private static RgbImage Crop(RgbImage m, Rect r)
    {
        int x0 = Math.Clamp((int)(r.X * m.Width), 0, m.Width - 1), y0 = Math.Clamp((int)(r.Y * m.Height), 0, m.Height - 1);
        int w = Math.Clamp((int)(r.W * m.Width), 1, m.Width - x0), h = Math.Clamp((int)(r.H * m.Height), 1, m.Height - y0);
        var px = new byte[w * h * 3];
        for (var y = 0; y < h; y++) Buffer.BlockCopy(m.Pixels, ((y0 + y) * m.Width + x0) * 3, px, y * w * 3, w * 3);
        return new RgbImage(w, h, px);
    }

    private static double Average(RgbImage m, Rect r) { var c = Crop(m, r); double s = 0; foreach (var b in c.Pixels) s += b; return s / c.Pixels.Length; }

    /// <summary>The colours' standard deviations added up (Pokémon Automation's measure).</summary>
    private static double Spread(RgbImage m, Rect r)
    {
        var c = Crop(m, r); var n = c.Pixels.Length / 3; double all = 0;
        for (var k = 0; k < 3; k++)
        {
            double s = 0, q = 0;
            for (var i = k; i < c.Pixels.Length; i += 3) { s += c.Pixels[i]; q += c.Pixels[i] * (double)c.Pixels[i]; }
            all += Math.Sqrt(Math.Max(0, q / n - s / n * (s / n)));
        }
        return all;
    }

    /// <summary>The text there, in black and white first: names stand on see-through and coloured grounds.</summary>
    private static string Text(RgbImage m, Rect r, bool? white = null)
    {
        var c = Crop(m, r);
        var dark = white ?? Average(m, r) < 128;
        var px = new byte[c.Pixels.Length];
        for (var i = 0; i < px.Length; i += 3)
        {
            var l = Light((c.Pixels[i], c.Pixels[i + 1], c.Pixels[i + 2]));
            px[i] = px[i + 1] = px[i + 2] = (byte)(dark ? 255 - l : l);
        }
        return Clean(TextRecognition.Read(new RgbImage(c.Width, c.Height, px), "en") ?? "");
    }
    private static string Clean(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    /// <summary>Whether a text that was read is this one, a wrong letter or two aside.</summary>
    public static bool Like(string read, string wanted)
    {
        static string Bare(string s) => new(s.Normalize(System.Text.NormalizationForm.FormD).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var (a, b) = (Bare(read), Bare(wanted));
        if (a == b) return true;
        if (a.Length == 0 || b.Length < 4) return false;
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length] <= Math.Max(1, b.Length / 6);
    }

    // ---------------------------------------------------------------- which screen
    public SwShPlace Where() => Where(look());

    public static SwShPlace Where(RgbImage m)
    {
        var (bottom, left) = (Px(m, 300, 1050), Px(m, 9, 540));
        // every menu of the game has the black line with the buttons
        if (Light(bottom) < 6 && Light(Px(m, 500, 1064)) < 6 && Light(Px(m, 40, 1050)) < 6 && Light(Px(m, 1914, 1072)) < 6)
        {
            // the green band there moves between a lighter and a darker one
            static bool Green((int R, int G, int B) p) => p.G > 205 && p.B < 120 && p.R is > 120 and < 215 && p.G - p.R > 30;
            if (Green(left) && Green(Px(m, 9, 200))) return SwShPlace.Boxes;
            if (Near(left, 207, 28, 61)) return SwShPlace.Party;
            if (Near(Px(m, 1865, 300), 232, 185, 34)) return SwShPlace.Bag;
            if (Near(Px(m, 672, 54), 207, 28, 61) && Near(Px(m, 1100, 540), 207, 28, 61)) return SwShPlace.XMenu;
            return SwShPlace.Unknown;
        }
        if (Near(Px(m, 1865, 300), 65, 209, 191, 26) && Near(Px(m, 1100, 100), 65, 209, 191, 26) && Near(Px(m, 1914, 1072), 65, 209, 191, 26)) return SwShPlace.Save;
        // Y-Comm's white corner with the blue mark is only there when the character can move
        if (Near(Px(m, 60, 1068), 251, 252, 251, 14) && Near(Px(m, 14, 1010), 251, 252, 251, 14) && Blue(m, At(10, 990, 75, 75)) is > 0.06 and < 0.6) return SwShPlace.Overworld;
        // the console's own screens: one grey (the dark theme or the light one)
        var g = Light(left);
        if (g is (> 28 and < 62) or (> 215 and < 248) && new[] { (9.0, 1050.0), (1911, 760), (1911, 1050), (9, 30), (300, 1064), (1300, 20) }.All(p => Near(Px(m, p.Item1, p.Item2), left.R, left.G, left.B, 12)) &&
            Math.Max(left.R, Math.Max(left.G, left.B)) - Math.Min(left.R, Math.Min(left.G, left.B)) < 12)
        {
            if (Like(Text(m, At(170, 40, 420, 76)), "System Settings")) return SwShPlace.Settings;
            if (Like(Text(m, At(80, 40, 420, 76)), "Date and Time")) return SwShPlace.DatePage;
            return SwShPlace.HomeMenu;
        }
        return IsDateDialog(m) ? SwShPlace.DateDialog : SwShPlace.Unknown;
    }

    private static double Blue(RgbImage m, Rect r)
    {
        var c = Crop(m, r); var n = 0;
        for (var i = 0; i < c.Pixels.Length; i += 3) if (c.Pixels[i + 2] > 170 && c.Pixels[i] < 120 && c.Pixels[i + 1] < 160) n++;
        return n * 3.0 / c.Pixels.Length;
    }

    // ---------------------------------------------------------------- the X menu
    public SwShPopup Menu()
    {
        var m = look();
        var names = new string[10]; var at = -1;
        for (var i = 0; i < 10; i++)
        {
            double x = 256 + i % 5 * 352, y = 244 + i / 5 * 360;
            names[i] = Text(m, At(x - 170, y + 128, 340, 48));
            // the selected circle is black instead of white
            if (new[] { (-86, 0), (86, 0), (0, -90), (0, 90) }.Count(d => Light(Px(m, x + d.Item1, y + d.Item2)) < 40) >= 3) at = i;
        }
        return new SwShPopup(names, at);
    }

    // ---------------------------------------------------------------- party
    public SwShParty Party()
    {
        var m = look();
        var names = new string[6]; var at = -1;
        for (var i = 0; i < 6; i++)
        {
            var y = 170 + i * 144;
            var ground = Px(m, 480, y + 18);
            var on = Light(ground) < 30;
            if (on) at = i;
            names[i] = on || Light(ground) > 235 ? Text(m, At(206, y + 6, 290, 52), on) : "";
        }
        return new SwShParty(names, at);
    }

    /// <summary>The small white menu beside a party Pokémon, or the one of an item in the Bag.</summary>
    public SwShPopup? Popup(SwShPlace on)
    {
        var m = look();
        // a column of the menu's own white that neither the words nor the mark of the selected line reach
        var (column, x0, _) = on == SwShPlace.Bag ? (1582.0, 1216.0, 0) : (709.0, 696.0, 0);
        int top = -1, bottom = -1;
        for (var y = 200; y < 1000; y += 2)
            if (Near(Px(m, column, y), 252, 253, 252, 6)) { if (top < 0) top = y; bottom = y; }
        var n = (int)Math.Round((bottom - top - 22) / 60.0);
        if (top < 0 || n is < 2 or > 6) return null;
        var first = (top + bottom) / 2.0 - (n - 1) * 30;
        var right = column;
        while (right < W - 4 && Near(Px(m, right + 2, top + 8), 252, 253, 252, 6)) right += 2;
        var w = right - x0 - 4;
        var lines = new string[n]; var at = -1; var darkest = 160.0;
        for (var i = 0; i < n; i++)
        {
            var r = At(x0, first + i * 60 - 25, w, 50);
            // above and below the words: the selected line's dark ground
            var ground = Math.Min(Light(Px(m, x0 + 30, first + i * 60 - 23)), Light(Px(m, x0 + 30, first + i * 60 + 23)));
            lines[i] = Text(m, r, ground < 128);
            if (ground < darkest) (at, darkest) = (i, ground);
        }
        return at < 0 ? null : new SwShPopup(lines, at);
    }

    public string Message()
    {
        var m = look();
        // the dark see-through box at the bottom right
        if (Average(m, At(950, 862, 30, 140)) > 85 || Average(m, At(1700, 868, 100, 20)) > 85) return "";
        return Text(m, At(972, 868, 780, 132), true);
    }

    // ---------------------------------------------------------------- boxes
    private const double SlotX = 545, SlotY = 262, Step = 136;

    public SwShBoxes Boxes(bool all)
    {
        var m = look();
        var cursor = Arrow(m, out var blue);
        // with a Pokémon in hand the line at the bottom has no X and Y any more
        var carrying = Average(m, At(1110, 1042, 250, 32)) < 6;
        if (!all) return new SwShBoxes("", cursor, blue, carrying, Array.Empty<SwShIcon?>());
        return new SwShBoxes(BoxName(m, cursor.Spot == SwShSpot.BoxName), cursor, blue, carrying, Enumerable.Range(0, 30).Select(i => Icon(m, i)).ToArray());
    }

    public IReadOnlyList<string> BoxParty()
    {
        var m = look();
        return Enumerable.Range(0, 6).Select(i => Text(m, At(168, 212 + i * Step, 240, 46), false)).ToArray();
    }

    private static string BoxName(RgbImage m, bool white) => Regex.Replace(Text(m, At(720, 108, 400, 56), white), @"(?<= )[Il|]+$", x => new string('1', x.Length));

    /// <summary>The arrow: red, or blue in the mode that moves things. Its place is the same with a Pokémon carried under it.</summary>
    private static SwShCursor Arrow(RgbImage m, out bool blue)
    {
        (double X, double Y, int N) Find(int r, int g, int b)
        {
            double sx = 0, sy = 0; var n = 0;
            for (var y = 66; y < 1030; y += 3)
                for (var x = 0; x < 1310; x += 3)
                    if (Near(Px(m, x, y), r, g, b, 14)) { sx += x; sy += y; n++; }
            return n == 0 ? (0, 0, 0) : (sx / n, sy / n, n);
        }
        var (red, bl) = (Find(233, 37, 72), Find(9, 137, 221));
        blue = bl.N > red.N;
        var a = blue ? bl : red;
        if (a.N < 60) return default;
        bool Close(double x, double y) => Math.Abs(a.X - x) < 34 && Math.Abs(a.Y - y) < 34;
        for (var i = 0; i < 30; i++) if (Close(SlotX + i % 6 * Step, 221 + i / 6 * Step)) return new(SwShSpot.Slot, i);
        for (var i = 0; i < 6; i++) if (Close(113, 213 + i * Step)) return new(SwShSpot.Party, i);
        if (Close(910, 86)) return new(SwShSpot.BoxName, 0);
        if (Close(240, 91)) return new(SwShSpot.PartyTitle, 0);
        return a.Y > 860 ? new(SwShSpot.Below, a.X < 880 ? 0 : 1) : default;
    }

    /// <summary>The Pokémon in a slot: what the slot's ground doesn't reach from outside past the icon's dark outline.</summary>
    internal static SwShIcon? Icon(RgbImage m, int slot)
    {
        const int n = 136, cell = n / SwShIcon.Size;
        double x0 = SlotX + slot % 6 * Step - n / 2, y0 = SlotY + slot / 6 * Step - n / 2;
        var px = new (int R, int G, int B)[n * n];
        for (var y = 0; y < n; y++) for (var x = 0; x < n; x++) px[y * n + x] = Px(m, x0 + x, y0 + y);
        var ground = new bool[n * n];
        var todo = new Stack<int>();
        void Go(int x, int y) { if (x < 0 || y < 0 || x >= n || y >= n || ground[y * n + x] || Math.Max(px[y * n + x].R, Math.Max(px[y * n + x].G, px[y * n + x].B)) < 190) return; ground[y * n + x] = true; todo.Push(y * n + x); }
        for (var i = 0; i < n; i++) { Go(i, 0); Go(i, n - 1); Go(0, i); Go(n - 1, i); }
        while (todo.Count > 0) { var p = todo.Pop(); Go(p % n - 1, p / n); Go(p % n + 1, p / n); Go(p % n, p / n - 1); Go(p % n, p / n + 1); }
        if (ground.Count(g => !g) < 250) return null;
        var cells = new short[SwShIcon.Size * SwShIcon.Size * 3];
        for (var c = 0; c < SwShIcon.Size * SwShIcon.Size; c++)
        {
            int r = 0, g = 0, b = 0, k = 0;
            for (var i = 0; i < cell * cell; i++)
            {
                var p = (c / SwShIcon.Size * cell + i / cell) * n + c % SwShIcon.Size * cell + i % cell;
                if (ground[p]) continue;
                r += px[p].R; g += px[p].G; b += px[p].B; k++;
            }
            (cells[c * 3], cells[c * 3 + 1], cells[c * 3 + 2]) = k < cell * cell / 2 ? ((short)-1, (short)-1, (short)-1) : ((short)(r / k), (short)(g / k), (short)(b / k));
        }
        return new SwShIcon { Cells = cells };
    }

    public string BoxedName(int slot)
    {
        var m = look();
        double x = SlotX + slot % 6 * Step, y = 160 + slot / 6 * Step;
        // the name is on a pale see-through strip over the arrow
        var t = Text(m, At(x - 190, y - 21, 380, 42), false);
        return Regex.Replace(t, @"\s*L[vuy][.,:]?\s*\S*$", "").Trim();
    }

    public bool? PanelShiny()
    {
        var m = look();
        // the panel's grey title line, and the star at the right of the types
        if (!Near(Px(m, 1700, 62), 209, 210, 206, 26) || !Near(Px(m, 1500, 62), 209, 210, 206, 26) && Light(Px(m, 1330, 62)) > 235) return null;
        var c = Crop(m, At(1856, 150, 52, 60)); var dark = 0;
        for (var i = 0; i < c.Pixels.Length; i += 3) if (Light((c.Pixels[i], c.Pixels[i + 1], c.Pixels[i + 2])) < 140) dark++;
        return dark > 40;
    }

    // ---------------------------------------------------------------- the Bag
    public SwShBag Bag()
    {
        var m = look();
        var lines = new string[7]; var at = -1;
        for (var i = 0; i < 7; i++)
        {
            var y = 257 + i * 86;
            var on = Light(Px(m, 1500, y + 26)) < 40;
            if (on) at = i;
            lines[i] = Text(m, At(1024, y - 27, 520, 54), on);
        }
        return new SwShBag(Text(m, At(1230, 160, 330, 46), true), Text(m, At(870, 828, 420, 44), true), lines, at);
    }

    public TimeSpan? SaveTime()
    {
        var t = Regex.Match(Text(look(), At(1660, 360, 180, 52), false).Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1'), @"^(\d\d?)\s*[:.;]\s*(\d\d)$");
        return t.Success && int.Parse(t.Groups[1].Value) is < 24 and var h && int.Parse(t.Groups[2].Value) is < 60 and var min ? new TimeSpan(h, min, 0) : null;
    }

    // ---------------------------------------------------------------- the console's own screens
    public string HomeIcon() => Text(look(), At(240, 888, 1440, 56));

    /// <summary>The text in the bright blue frame between two columns, "" = no frame there.</summary>
    private static string Framed(RgbImage m, double x0, double x1)
    {
        int top = -1, bottom = -1;
        for (var y = 140; y < 966; y += 2)
        {
            var hit = 0;
            for (var i = 0; i < 40; i++)
            {
                var p = Px(m, x0 + (x1 - x0) * (i + 0.5) / 40, y);
                if (p.G > 125 && p.B > 150 && p.B - p.R > 60 && p.G - p.R > 40) hit++;
            }
            if (hit < 34) continue;
            if (top < 0) top = y; bottom = y;
        }
        // a line that's only half on the screen has one side
        return top < 0 || bottom - top is < 70 or > 170 ? "" : Text(m, At(x0 + 10, top + 14, (x1 - x0) * 0.72, bottom - top - 24));
    }

    public (string Left, string Right) Settings() { var m = look(); return (Framed(m, 136, 560), Framed(m, 716, 1770)); }

    public SwitchDatePage DatePage()
    {
        var m = look();
        var state = Text(m, At(1440, 222, 140, 56));
        return new SwitchDatePage(Like(Text(m, At(340, 222, 660, 56)), "Synchronize Clock via Internet") ? Regex.IsMatch(state, "^[O0]n$", RegexOptions.IgnoreCase) ? true : state.StartsWith("O", StringComparison.OrdinalIgnoreCase) || state.StartsWith('0') ? false : null : null,
            Framed(m, 340, 1580));
    }

    // the date dialog's places are Pokémon Automation's (NintendoSwitch_DateManip, MIT)
    private static bool IsDateDialog(RgbImage m)
    {
        Rect outside = new(0.50, 0.02, 0.45, 0.08), window = new(0.50, 0.36, 0.45, 0.07);
        return Spread(m, outside) <= 10 && Spread(m, window) <= 10 && Spread(m, new(0.05, 0.36, 0.10, 0.07)) >= 100 &&
               Math.Abs(Average(m, outside) - Average(m, window)) * 3 >= 50 && Spread(m, new(0.136, 0.61, 0.11, 0.09)) >= 80;
    }

    public DateTime? DateDialog(out SwitchDateOrder order)
    {
        var m = look();
        order = SwitchDateOrder.MonthDayYear;
        if (!IsDateDialog(m)) return null;
        int Number(double x, double w)
        {
            var t = Text(m, new(x, 0.61, w, 0.09)).Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1').Replace('S', '5').Replace('B', '8').Replace(" ", "");
            return int.TryParse(t, out var v) ? v : -1;
        }
        int year, month, day, hour, minute;
        if (Spread(m, new(0.473, 0.61, 0.06, 0.09)) > 30)
        {
            (month, day, year, hour, minute) = (Number(0.090, 0.06), Number(0.193, 0.06), Number(0.300, 0.11), Number(0.473, 0.06), Number(0.574, 0.06));
            var half = Text(m, new(0.663, 0.61, 0.07, 0.09)).ToLowerInvariant();
            if (hour is < 1 or > 12 || half.Contains('a') == half.Contains('p')) return null;
            hour = hour % 12 + (half.Contains('p') ? 12 : 0);
        }
        else if (Spread(m, new(0.30, 0.50, 0.05, 0.06)) > 30)
        {
            order = SwitchDateOrder.YearMonthDay;
            (year, month, day, hour, minute) = (Number(Jp[0], 0.11), Number(Jp[1], 0.06), Number(Jp[2], 0.06), Number(Jp[3], 0.06), Number(Jp[4], 0.06));
        }
        else
        {
            order = SwitchDateOrder.DayMonthYear;
            (day, month, year, hour, minute) = (Number(Eu[0], 0.06), Number(Eu[1], 0.06), Number(Eu[2], 0.11), Number(Eu[3], 0.06), Number(Eu[4], 0.06));
        }
        try { return new DateTime(year, month, day, hour, minute, 0); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
    private static readonly double[] Eu = { 0.145, 0.247, 0.355, 0.528, 0.629 }, Jp = { 0.136, 0.295, 0.395, 0.528, 0.629 };
}

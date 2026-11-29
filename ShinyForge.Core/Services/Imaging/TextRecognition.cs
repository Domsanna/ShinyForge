using ShinyForge.Core;
#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
#endif

namespace ShinyForge.Services;

/// <summary>
/// Reading text in pictures (the HOME sorter's summary screen) with Windows' built-in text recognition (Windows.Media.Ocr,
/// Windows 10+). Other systems have no built-in reader: <see cref="Available"/> is false there and every read returns nothing.
/// </summary>
public static class TextRecognition
{
#if WINDOWS
    private static readonly Dictionary<string, OcrEngine?> Engines = new();
    private static readonly object Gate = new();

    public static bool Available => true;

    /// <summary>Languages Windows can read (installed OCR language packs), as BCP-47 tags.</summary>
    public static IReadOnlyList<string> Languages() => OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList();

    private static OcrEngine? Engine(string lang)
    {
        lock (Gate)
        {
            if (Engines.TryGetValue(lang, out var e)) return e;
            e = null;
            try
            {
                var match = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l =>
                    l.LanguageTag.Equals(lang, StringComparison.OrdinalIgnoreCase) || l.LanguageTag.StartsWith(lang + "-", StringComparison.OrdinalIgnoreCase));
                e = match != null ? OcrEngine.TryCreateFromLanguage(match) : null;
                e ??= OcrEngine.TryCreateFromUserProfileLanguages();
            }
            catch (Exception ex) { AppPaths.Log("Windows OCR: " + ex.Message); }
            Engines[lang] = e;
            return e;
        }
    }

    /// <summary>Every reading of the picture at a few sizes and margins, lazily (for text that has to match a pattern).</summary>
    public static IEnumerable<string> ReadAll(RgbImage img, string lang)
    {
        var engine = Engine(lang);
        if (engine == null) yield break;
        var src = Images.ToRgba(img);
        foreach (var (k, pad) in Attempts)
        {
            var text = Recognize(engine, src, k, pad);
            if (text == null) yield break;
            yield return text;
        }
    }

    private static string? Recognize(OcrEngine engine, RgbaImage src, int k, int pad)
    {
        try
        {
            var big = Prepare(src, k, pad);
            // Windows wants BGRA
            var bgra = new byte[big.Pixels.Length];
            for (var i = 0; i < bgra.Length; i += 4)
            {
                bgra[i] = big.Pixels[i + 2]; bgra[i + 1] = big.Pixels[i + 1]; bgra[i + 2] = big.Pixels[i]; bgra[i + 3] = 255;
            }
            using var bmp = SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(), BitmapPixelFormat.Bgra8, big.Width, big.Height, BitmapAlphaMode.Premultiplied);
            var result = engine.RecognizeAsync(bmp).AsTask().GetAwaiter().GetResult();
            return string.Join("\n", result.Lines.Select(l => l.Text));
        }
        catch (Exception ex) { AppPaths.Log("Windows OCR: " + ex.Message); return null; }
    }
#else
    public static bool Available => false;
    public static IReadOnlyList<string> Languages() => Array.Empty<string>();
    public static IEnumerable<string> ReadAll(RgbImage img, string lang) { yield break; }
#endif

    /// <summary>
    /// Enlargement (smooth) and margin per try: small screen text reads much better enlarged, and Windows' reader sometimes
    /// returns nothing for a single short word ("Jolly", "Damp") until it's given another size or a margin.
    /// </summary>
    private static readonly (int Scale, int Pad)[] Attempts = { (2, 0), (3, 20), (2, 20), (3, 0), (4, 10) };

    /// <summary>The first reading that has any text (or the last one), null when nothing could be read.</summary>
    public static string? Read(RgbImage img, string lang)
    {
        string? last = null;
        foreach (var text in ReadAll(img, lang))
        {
            last = text;
            if (text.Trim().Length > 0) return text;
        }
        return last;
    }

    /// <summary>The picture enlarged <paramref name="k"/> times with a margin of its background colour (top-right pixel).</summary>
    private static RgbaImage Prepare(RgbaImage src, int k, int pad)
    {
        var scaled = Images.Scale(src, src.Width * k, src.Height * k);
        if (pad == 0) return scaled;
        int w = scaled.Width + 2 * pad, h = scaled.Height + 2 * pad;
        var px = new byte[w * h * 4];
        var bg = (src.Width - 1) * 4;
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = src.Pixels[bg]; px[i + 1] = src.Pixels[bg + 1]; px[i + 2] = src.Pixels[bg + 2]; px[i + 3] = 255;
        }
        for (var y = 0; y < scaled.Height; y++)
            Buffer.BlockCopy(scaled.Pixels, y * scaled.Width * 4, px, ((y + pad) * w + pad) * 4, scaled.Width * 4);
        return new RgbaImage(w, h, px);
    }
}

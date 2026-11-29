using SkiaSharp;

namespace ShinyForge.Services;

/// <summary>A decoded picture: 3 bytes (R, G, B) per pixel, row by row.</summary>
public sealed record RgbImage(int Width, int Height, byte[] Pixels);

/// <summary>A decoded picture that keeps its transparency: 4 bytes (R, G, B, A, not premultiplied) per pixel.</summary>
public sealed record RgbaImage(int Width, int Height, byte[] Pixels);

/// <summary>
/// Pictures for every part of ShinyForge, on every OS, with SkiaSharp (the graphics library the app's interface already uses):
/// decoding JPEG / PNG screenshots and sprite sheets, scaling and encoding. Screenshot code works on 1280x720 pictures (the size
/// sys-botbase sends); <see cref="DecodeScreen"/> brings a capture card's 1080p picture to that size.
/// </summary>
public static class Images
{
    /// <summary>The size every Switch screenshot is read at (sys-botbase's pixelPeek size).</summary>
    public const int ScreenWidth = 1280, ScreenHeight = 720;

    /// <summary>JPEG / PNG / ... to RGB, or null when the bytes aren't a picture.</summary>
    public static RgbImage? Decode(byte[] data) => DecodeRgba(data) is { } rgba ? ToRgb(rgba) : null;

    /// <summary>JPEG / PNG / ... to RGBA with its transparency, or null when the bytes aren't a picture.</summary>
    public static RgbaImage? DecodeRgba(byte[] data)
    {
        try
        {
            using var codec = SKCodec.Create(new MemoryStream(data));
            if (codec == null) return null;
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var bmp = new SKBitmap(info);
            var result = codec.GetPixels(info, bmp.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;
            return new RgbaImage(info.Width, info.Height, bmp.GetPixelSpan().ToArray());
        }
        catch { return null; }
    }

    /// <summary>A Switch screenshot at 1280x720 (scaled when it came from a 1080p capture card), or null.</summary>
    public static RgbImage? DecodeScreen(byte[] jpg) =>
        Decode(jpg) is { } img ? img.Width == ScreenWidth && img.Height == ScreenHeight ? img : Scale(img, ScreenWidth, ScreenHeight) : null;

    /// <summary>The picture at another size (high-quality resampling: smooth when enlarging, averaged when shrinking).</summary>
    public static RgbImage Scale(RgbImage img, int width, int height) => ToRgb(Scale(ToRgba(img), width, height));

    public static RgbaImage Scale(RgbaImage img, int width, int height)
    {
        using var src = ToBitmap(img);
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var sampling = width > img.Width ? new SKSamplingOptions(SKCubicResampler.Mitchell) : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        using var dst = src.Resize(info, sampling) ?? throw new InvalidOperationException("The picture couldn't be scaled.");
        return new RgbaImage(width, height, dst.GetPixelSpan().ToArray());
    }

    /// <summary>JPEG bytes of the picture.</summary>
    public static byte[] EncodeJpeg(RgbImage img, int quality = 90) => Encode(ToRgba(img), SKEncodedImageFormat.Jpeg, quality);

    /// <summary>PNG bytes of the picture.</summary>
    public static byte[] EncodePng(RgbaImage img) => Encode(img, SKEncodedImageFormat.Png, 100);

    private static byte[] Encode(RgbaImage img, SKEncodedImageFormat format, int quality)
    {
        using var bmp = ToBitmap(img);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(format, quality);
        return data.ToArray();
    }

    public static RgbImage ToRgb(RgbaImage img)
    {
        var rgb = new byte[img.Width * img.Height * 3];
        for (int i = 0, o = 0; o < rgb.Length; i += 4, o += 3)
        {
            rgb[o] = img.Pixels[i]; rgb[o + 1] = img.Pixels[i + 1]; rgb[o + 2] = img.Pixels[i + 2];
        }
        return new RgbImage(img.Width, img.Height, rgb);
    }

    public static RgbaImage ToRgba(RgbImage img)
    {
        var rgba = new byte[img.Width * img.Height * 4];
        for (int i = 0, o = 0; i < img.Pixels.Length; i += 3, o += 4)
        {
            rgba[o] = img.Pixels[i]; rgba[o + 1] = img.Pixels[i + 1]; rgba[o + 2] = img.Pixels[i + 2]; rgba[o + 3] = 255;
        }
        return new RgbaImage(img.Width, img.Height, rgba);
    }

    private static SKBitmap ToBitmap(RgbaImage img)
    {
        var bmp = new SKBitmap(new SKImageInfo(img.Width, img.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        img.Pixels.AsSpan().CopyTo(bmp.GetPixelSpan());
        return bmp;
    }
}

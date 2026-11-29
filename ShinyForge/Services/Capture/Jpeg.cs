namespace ShinyForge.Services;

/// <summary>Reads one JPEG from a byte stream by its own structure (no length is sent, and it may hold any byte value).</summary>
internal static class Jpeg
{
    private const int MaxSize = 0x400000;

    /// <summary>
    /// The next JPEG (which must start right here with FF D8), marker segments up to end-of-image, with the compressed data after
    /// each start-of-scan copied until the next real marker (FF 00 is a stuffed FF, FF D0-D7 are restart markers). Null when
    /// the bytes aren't a JPEG.
    /// </summary>
    public static byte[]? Read(Func<byte> next)
    {
        var jpg = new MemoryStream(0x40000);
        if (next() != 0xFF || next() != 0xD8) return null;
        jpg.WriteByte(0xFF); jpg.WriteByte(0xD8);
        var marker = Marker(next, jpg);
        while (marker != 0xD9)
        {
            if (jpg.Length > MaxSize) throw new InvalidDataException("Not a screenshot (too big).");
            if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7) { marker = Marker(next, jpg); continue; } // no length
            int hi = next(), lo = next(), len = hi << 8 | lo;
            if (len < 2) throw new InvalidDataException("Broken JPEG segment.");
            jpg.WriteByte((byte)hi); jpg.WriteByte((byte)lo);
            for (var i = 2; i < len; i++) jpg.WriteByte(next());
            marker = marker == 0xDA ? Scan(next, jpg) : Marker(next, jpg);
        }
        return jpg.ToArray();
    }

    private static int Marker(Func<byte> next, MemoryStream jpg)
    {
        if (next() != 0xFF) throw new InvalidDataException("Broken JPEG (no marker).");
        int m;
        do m = next(); while (m == 0xFF); // fill bytes
        jpg.WriteByte(0xFF); jpg.WriteByte((byte)m);
        return m;
    }

    private static int Scan(Func<byte> next, MemoryStream jpg)
    {
        while (true)
        {
            var b = next();
            jpg.WriteByte(b);
            if (b != 0xFF) continue;
            int m;
            do m = next(); while (m == 0xFF);
            jpg.WriteByte((byte)m);
            if (m != 0x00 && m is not (>= 0xD0 and <= 0xD7)) return m;
            if (jpg.Length > MaxSize) throw new InvalidDataException("Not a screenshot (too big).");
        }
    }
}

namespace ADB_Explorer.Platform.Linux;

/// <summary>An image of an icon file: its size and its pixels as ARGB, row by row from the top.</summary>
public sealed record IconFrame(int Width, int Height, uint[] Pixels);

/// <summary>
/// The images of a Windows icon file, each size drawn for itself, for window managers that pick the size they need
/// (<c>_NET_WM_ICON</c>). Reads its bitmaps (1 to 32 bits, with the transparency mask); PNG images are left to the caller.
/// </summary>
public static class IcoFrames
{
    private static readonly byte[] PngSignature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The bitmap images, and the bytes of PNG ones by their position in the file.</summary>
    public static (List<IconFrame> Frames, List<byte[]> Pngs) Read(byte[] ico)
    {
        List<IconFrame> frames = [];
        List<byte[]> pngs = [];
        if (ico.Length < 6 || BitConverter.ToUInt16(ico, 2) != 1)
            return (frames, pngs);

        int count = BitConverter.ToUInt16(ico, 4);
        for (var i = 0; i < count && 6 + 16 * (i + 1) <= ico.Length; i++)
        {
            var entry = 6 + 16 * i;
            var size = (int)BitConverter.ToUInt32(ico, entry + 8);
            var offset = (int)BitConverter.ToUInt32(ico, entry + 12);
            if (offset < 0 || size <= 0 || offset + size > ico.Length)
                continue;

            var data = ico.AsSpan(offset, size);
            if (data.StartsWith(PngSignature))
                pngs.Add(data.ToArray());
            else if (Bitmap(data) is { } frame)
                frames.Add(frame);
        }

        return (frames, pngs);
    }

    private static IconFrame? Bitmap(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 40)
            return null;

        var headerSize = BitConverter.ToInt32(dib[..4]);
        var width = BitConverter.ToInt32(dib[4..8]);
        var height = BitConverter.ToInt32(dib[8..12]) / 2;
        int bpp = BitConverter.ToUInt16(dib[14..16]);
        var compression = BitConverter.ToInt32(dib[16..20]);
        var colorsUsed = BitConverter.ToInt32(dib[32..36]);
        if (width <= 0 || height <= 0 || compression != 0 || bpp is not (1 or 4 or 8 or 24 or 32))
            return null;

        var paletteSize = 0;
        if (bpp <= 8)
            paletteSize = colorsUsed > 0 ? colorsUsed : 1 << bpp;

        var palette = headerSize;
        var pixels = palette + paletteSize * 4;
        var stride = (width * bpp + 31) / 32 * 4;
        var mask = pixels + stride * height;
        var maskStride = (width + 31) / 32 * 4;
        var hasMask = mask + maskStride * height <= dib.Length;
        if (pixels + stride * height > dib.Length)
            return null;

        var result = new uint[width * height];
        for (var y = 0; y < height; y++)
        {
            // Rows are stored bottom up
            var row = pixels + (height - 1 - y) * stride;
            var maskRow = mask + (height - 1 - y) * maskStride;

            for (var x = 0; x < width; x++)
            {
                uint b, g, r, a = 255;
                if (bpp >= 24)
                {
                    var p = row + x * (bpp / 8);
                    b = dib[p];
                    g = dib[p + 1];
                    r = dib[p + 2];
                    if (bpp == 32)
                        a = dib[p + 3];
                }
                else
                {
                    var bit = x * bpp;
                    var index = (dib[row + bit / 8] >> (8 - bpp - bit % 8)) & ((1 << bpp) - 1);
                    var color = palette + index * 4;
                    if (color + 3 >= pixels)
                        return null;

                    b = dib[color];
                    g = dib[color + 1];
                    r = dib[color + 2];
                }

                // Below 32 bits the AND mask is the transparency: a set bit lets the background through
                if (bpp < 32 && hasMask && ((dib[maskRow + x / 8] >> (7 - x % 8)) & 1) == 1)
                    a = 0;

                result[y * width + x] = a << 24 | r << 16 | g << 8 | b;
            }
        }

        return new(width, height, result);
    }

    /// <summary>The frames as a <c>_NET_WM_ICON</c> value: width, height, then the pixels, for each frame.</summary>
    public static nint[] NetWmIcon(IEnumerable<IconFrame> frames)
    {
        List<nint> values = [];
        foreach (var frame in frames)
        {
            values.Add(frame.Width);
            values.Add(frame.Height);
            values.AddRange(frame.Pixels.Select(p => (nint)p));
        }

        return [.. values];
    }
}

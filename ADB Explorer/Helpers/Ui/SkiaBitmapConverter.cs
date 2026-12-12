using SkiaSharp;

namespace ADB_Explorer.Helpers;

/// <summary>Shows Core's Skia bitmaps in WPF; each bitmap is converted once.</summary>
public static class SkiaBitmapConverter
{
    private static readonly ConditionalWeakTable<SKBitmap, BitmapSource> Converted = new();

    public static BitmapSource ToBitmapSource(this SKBitmap bitmap)
        => Converted.GetValue(bitmap, Convert);

    private static BitmapSource Convert(SKBitmap bitmap)
    {
        using var bgra = bitmap.ColorType == SKColorType.Bgra8888 ? null : bitmap.Copy(SKColorType.Bgra8888);
        var source = bgra ?? bitmap;
        var stride = source.RowBytes;
        var buffer = new byte[stride * source.Height];
        Marshal.Copy(source.GetPixels(), buffer, 0, buffer.Length);

        var writeable = new WriteableBitmap(source.Width, source.Height, 96, 96, PixelFormats.Bgra32, null);
        writeable.WritePixels(new Int32Rect(0, 0, source.Width, source.Height), buffer, stride, 0);
        writeable.Freeze();
        return writeable;
    }
}

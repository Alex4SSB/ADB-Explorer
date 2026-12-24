using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Shows Core's Skia bitmaps in Avalonia, as the Windows app's class of the same name.</summary>
public static class SkiaBitmapConverter
{
    /// <summary>A copy of the pixels; encoding to PNG and back takes many times longer.</summary>
    public static Bitmap ToAvaloniaBitmap(this SKBitmap bitmap)
    {
        using var bgra = bitmap.ColorType is SKColorType.Bgra8888 ? null : bitmap.Copy(SKColorType.Bgra8888);
        var source = bgra ?? bitmap;
        var alpha = source.AlphaType switch
        {
            SKAlphaType.Opaque => AlphaFormat.Opaque,
            SKAlphaType.Unpremul => AlphaFormat.Unpremul,
            _ => AlphaFormat.Premul,
        };

        return new Bitmap(PixelFormat.Bgra8888, alpha, source.GetPixels(),
            new PixelSize(source.Width, source.Height), new Vector(96, 96), source.RowBytes);
    }
}

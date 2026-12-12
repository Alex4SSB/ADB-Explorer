using Avalonia.Media.Imaging;
using SkiaSharp;
using Svg.Skia;

namespace ADB_Explorer.AvaloniaUI.Models;

/// <summary>Draws SVG icon files (such as Adwaita's file type icons) to bitmaps.</summary>
public static class SvgRaster
{
    /// <summary>The SVG at <paramref name="pixels"/> high, keeping its proportions; null if it can't be read.</summary>
    public static Bitmap? Render(string path, int pixels)
    {
        try
        {
            using var svg = new SKSvg();
            if (svg.Load(path) is not { } picture)
                return null;

            var bounds = picture.CullRect;
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return null;

            var scale = pixels / bounds.Height;
            var width = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));

            using var surface = SKSurface.Create(new SKImageInfo(width, pixels, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            canvas.DrawPicture(picture);

            using var image = surface.Snapshot();
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = data.AsStream();

            return new Bitmap(stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidOperationException)
        {
            return null;
        }
    }
}

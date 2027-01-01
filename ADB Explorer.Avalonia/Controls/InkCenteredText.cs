using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// A short text with its visible shape centered, for tiny badges. A plain TextBlock centers its line box, which has a
/// different space around the glyphs in each font.
/// </summary>
public class InkCenteredText : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        if (InkOf(Text, new Typeface(FontFamily, FontStyle, FontWeight), FontSize) is not var (glyphs, ink))
            return;

        var offset = new Rect(Bounds.Size).Center - ink.Center;
        using (context.PushTransform(Matrix.CreateTranslation(offset)))
        {
            context.DrawGeometry(Foreground, null, glyphs);
        }
    }

    /// <summary>The outline of <paramref name="text"/> and the box it fills, or null when it draws nothing.</summary>
    internal static (Geometry Glyphs, Rect Ink)? InkOf(string? text, Typeface typeface, double size)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var formatted = new FormattedText(text, Strings.Resources.Culture ?? System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, typeface, size, Brushes.Black); // Without a brush there are no outlines
        if (formatted.BuildGeometry(new Point(0, 0)) is not { } glyphs || glyphs.Bounds is not { Width: > 0, Height: > 0 } ink)
            return null;

        return (glyphs, ink);
    }
}

using System.Windows.Documents;

namespace ADB_Explorer.Controls;

/// <summary>
/// A short text with its visible shape centered, for tiny badges. A TextBlock centers its line box, which leaves
/// uneven space around the digits.
/// </summary>
public class InkCenteredText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(InkCenteredText), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(InkCenteredText));
    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(typeof(InkCenteredText));
    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(typeof(InkCenteredText));
    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(typeof(InkCenteredText));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var glyph = InkGlyph(Text, new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal), FontSize);
        var ink = glyph.Bounds;
        if (ink.IsEmpty)
            return;

        drawingContext.PushTransform(new TranslateTransform((ActualWidth - ink.Width) / 2, (ActualHeight - ink.Height) / 2));
        drawingContext.DrawGeometry(Foreground, null, glyph);
        drawingContext.Pop();
    }

    /// <summary>
    /// Outline of <paramref name="text"/> shifted so the ink box starts at (0,0), to fit and center
    /// the visible glyphs instead of the font em-box.
    /// </summary>
    internal static Geometry InkGlyph(string text, Typeface typeface, double size)
    {
        if (string.IsNullOrEmpty(text))
            return Geometry.Empty;

        var culture = Strings.Resources.Culture ?? CultureInfo.InvariantCulture;
        var formatted = new FormattedText(text, culture, FlowDirection.LeftToRight, typeface, size, Brushes.Transparent, 1);

        var geometry = formatted.BuildGeometry(new Point(0, 0));
        var bounds = geometry.Bounds;
        if (bounds.IsEmpty)
            return geometry;

        if (geometry.IsFrozen)
            geometry = geometry.Clone();

        geometry.Transform = new TranslateTransform(-bounds.X, -bounds.Y);
        geometry.Freeze();
        return geometry;
    }
}

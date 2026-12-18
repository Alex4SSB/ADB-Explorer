using ADB_Explorer.Models.Icons;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// Draws a <see cref="ComposedIcon"/> as the Windows app's ScaledPathIcon does: its viewport fitted to
/// <see cref="Size"/>, mono layers in the text color, badges in the accent, critical or caution color.
/// </summary>
public class ComposedIconView : Control
{
    public static readonly StyledProperty<ComposedIcon?> IconProperty =
        AvaloniaProperty.Register<ComposedIconView, ComposedIcon?>(nameof(Icon));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<ComposedIconView, double>(nameof(Size), 16);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<ComposedIconView>();

    /// <summary>Draws every layer in the text color, as disabled menu icons do.</summary>
    public static readonly StyledProperty<bool> IsMonochromeProperty =
        AvaloniaProperty.Register<ComposedIconView, bool>(nameof(IsMonochrome));

    private static readonly Dictionary<string, Geometry> Geometries = [];

    static ComposedIconView()
    {
        AffectsRender<ComposedIconView>(IconProperty, ForegroundProperty, IsMonochromeProperty, IsEffectivelyEnabledProperty);
        AffectsMeasure<ComposedIconView>(SizeProperty);
        VerticalAlignmentProperty.OverrideDefaultValue<ComposedIconView>(Avalonia.Layout.VerticalAlignment.Center);
    }

    public ComposedIcon? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public bool IsMonochrome
    {
        get => GetValue(IsMonochromeProperty);
        set => SetValue(IsMonochromeProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Icon is not { } icon)
            return;

        var viewport = icon.Viewport;
        var scale = Size / Math.Max(viewport.Width, viewport.Height);
        var monochrome = IsMonochrome || !IsEffectivelyEnabled;

        using (context.PushTransform(Matrix.CreateTranslation(-viewport.X, -viewport.Y) * Matrix.CreateScale(scale, scale)))
        {
            foreach (var layer in icon.Layers)
            {
                DrawLayer(context, layer, monochrome ? Foreground : BrushOf(layer));
            }

            if (icon.LetterBox is { } box)
                DrawLetter(context, box, monochrome ? Foreground : AccentColor() ?? Foreground);
        }
    }

    /// <summary>The translated letter's outline, its ink fitted and centered in the box, as the Windows rename icon draws it.</summary>
    private void DrawLetter(DrawingContext context, IconRect box, IBrush? brush)
    {
        var letter = Strings.Resources.S_RENAME_ICON_LETTER;
        if (string.IsNullOrEmpty(letter))
            return;

        var text = new FormattedText(letter, Strings.Resources.Culture ?? System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, Typeface.Default, 8, brush);
        if (text.BuildGeometry(new Point(0, 0)) is not { } glyph || glyph.Bounds is not { Width: > 0, Height: > 0 } ink)
            return;

        var scale = Math.Min(box.Width / ink.Width, box.Height / ink.Height);
        var x = box.X + (box.Width - ink.Width * scale) / 2 - ink.X * scale;
        var y = box.Y + (box.Height - ink.Height * scale) / 2 - ink.Y * scale;

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(x, y)))
        {
            context.DrawGeometry(brush, null, glyph);
        }
    }

    private static void DrawLayer(DrawingContext context, ComposedIconLayer layer, IBrush? brush)
    {
        // Clips are in artboard units, like the shape before its own transform
        using var clip = PushClip(context, layer);

        context.DrawGeometry(brush, null, ShapeOf(layer));
    }

    private static readonly Dictionary<ComposedIconLayer, Geometry> Shapes = [];

    /// <summary>The layer's shape with its own transform baked in.</summary>
    /// <remarks>A pushed mirror transform under a clip got the shape culled, so the side pane icon lost its accent half.</remarks>
    private static Geometry ShapeOf(ComposedIconLayer layer)
    {
        if (layer.Transform is not [var m11, var m12, var m21, var m22, var dx, var dy])
            return GeometryOf(layer.Data);

        lock (Shapes)
        {
            if (!Shapes.TryGetValue(layer, out var shape))
            {
                shape = Geometry.Parse(layer.Data);
                shape.Transform = new MatrixTransform(new Matrix(m11, m12, m21, m22, dx, dy));
                Shapes[layer] = shape;
            }

            return shape;
        }
    }

    private static DrawingContext.PushedState? PushClip(DrawingContext context, ComposedIconLayer layer)
    {
        if (layer.Clip is null && layer.Exclude is null)
            return null;

        Geometry area = layer.Clip is { } clip ? GeometryOf(clip) : new RectangleGeometry(new Rect(-1000, -1000, 2000, 2000));
        if (layer.Exclude is { } exclude)
            area = new CombinedGeometry(GeometryCombineMode.Exclude, area, GeometryOf(exclude));

        return context.PushGeometryClip(area);
    }

    private IBrush? BrushOf(ComposedIconLayer layer)
    {
        if (layer.Color is { } argb)
            return new ImmutableSolidColorBrush(Color.FromUInt32(argb));

        return layer.Role switch
        {
            ComposedLayerRole.Accent => AccentColor() ?? Foreground,
            ComposedLayerRole.Critical => BrushResource("SystemFillColorCriticalBrush") ?? Brushes.IndianRed,
            ComposedLayerRole.Caution => BrushResource("SystemFillColorCautionBrush") ?? Brushes.Goldenrod,
            _ => Foreground,
        };
    }

    /// <summary>High contrast's text-colored accent first, as the Windows app's IconAccentBrush.</summary>
    private IBrush? AccentColor() => ColorResource("AppIconAccentColor") ?? ColorResource("SystemAccentColor");

    private IBrush? ColorResource(string key)
        => this.TryFindResource(key, ActualThemeVariant, out var value) && value is Color color ? new ImmutableSolidColorBrush(color) : null;

    private IBrush? BrushResource(string key)
        => this.TryFindResource(key, ActualThemeVariant, out var value) ? value as IBrush : null;

    private static Geometry GeometryOf(string data)
    {
        lock (Geometries)
        {
            if (!Geometries.TryGetValue(data, out var geometry))
            {
                geometry = Geometry.Parse(data);
                Geometries[data] = geometry;
            }

            return geometry;
        }
    }
}

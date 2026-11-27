using ADB_Explorer.Models.Icons;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>Draws a <see cref="VectorIcon"/> fitted into a square of <see cref="Size"/>, in the text color, as the Windows app scales them.</summary>
public class VectorIconView : Control
{
    public static readonly StyledProperty<VectorIcon?> IconProperty =
        AvaloniaProperty.Register<VectorIconView, VectorIcon?>(nameof(Icon));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<VectorIconView, double>(nameof(Size), 16);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<VectorIconView>();

    private static readonly Dictionary<string, Geometry> Geometries = [];

    static VectorIconView()
    {
        AffectsRender<VectorIconView>(IconProperty, ForegroundProperty);
        AffectsMeasure<VectorIconView>(SizeProperty);
        VerticalAlignmentProperty.OverrideDefaultValue<VectorIconView>(Avalonia.Layout.VerticalAlignment.Center);
    }

    public VectorIcon? Icon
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

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Icon is not { } icon)
            return;

        var geometry = GeometryOf(icon.Data);
        var bounds = geometry.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        // Uniform fit, centered, like a stretched WPF path
        var scale = Math.Min(Size / bounds.Width, Size / bounds.Height);
        var offsetX = (Size - bounds.Width * scale) / 2 - bounds.X * scale;
        var offsetY = (Size - bounds.Height * scale) / 2 - bounds.Y * scale;

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY)))
        {
            context.DrawGeometry(Foreground, null, geometry);
        }
    }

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

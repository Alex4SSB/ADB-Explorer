using ADB_Explorer.Models.Icons;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>Draws an <see cref="AppIcon"/>: mono layers in the foreground, badges in the accent color.</summary>
public class AppIconView : Control
{
    public static readonly StyledProperty<AppIcon?> IconProperty =
        AvaloniaProperty.Register<AppIconView, AppIcon?>(nameof(Icon));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<AppIconView, double>(nameof(Size), 16);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<AppIconView>();

    /// <summary>Thickens the outline, as a bold weight does to a font glyph.</summary>
    public static readonly StyledProperty<bool> IsBoldProperty =
        AvaloniaProperty.Register<AppIconView, bool>(nameof(IsBold));

    private static readonly Dictionary<string, Geometry> Geometries = [];

    static AppIconView()
    {
        AffectsRender<AppIconView>(IconProperty, IsBoldProperty, ForegroundProperty, IsEffectivelyEnabledProperty);
        AffectsMeasure<AppIconView>(SizeProperty);
        VerticalAlignmentProperty.OverrideDefaultValue<AppIconView>(Avalonia.Layout.VerticalAlignment.Center);
    }

    public AppIcon? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsBold
    {
        get => GetValue(IsBoldProperty);
        set => SetValue(IsBoldProperty, value);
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

        var scale = Size / AppIconPaths.Artboard;
        var accent = IsEffectivelyEnabled ? AccentBrush() : Foreground;

        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
        {
            foreach (var layer in AppIconPaths.Get(icon))
            {
                var brush = layer.Role is IconLayerRole.Accent ? accent : Foreground;
                IPen? pen = IsBold ? new Pen(brush, 1.2, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round) : null;
                context.DrawGeometry(brush, pen, GeometryOf(layer.Data));
            }
        }
    }

    private IBrush AccentBrush()
    {
        // High contrast sets AppIconAccentColor to the text color, as the Windows app's IconAccentBrush
        foreach (var key in new[] { "AppIconAccentColor", "SystemAccentColor" })
        {
            if (this.TryFindResource(key, ActualThemeVariant, out var value) && value is Color color)
                return new ImmutableSolidColorBrush(color);
        }

        return Foreground ?? Brushes.DodgerBlue;
    }

    private static Geometry GeometryOf(string data)
    {
        if (!Geometries.TryGetValue(data, out var geometry))
        {
            geometry = Geometry.Parse(data);
            Geometries[data] = geometry;
        }

        return geometry;
    }
}

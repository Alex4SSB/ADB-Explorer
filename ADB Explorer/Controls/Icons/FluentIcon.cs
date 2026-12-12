using Wpf.Ui.Controls;

namespace ADB_Explorer.Controls;

/// <summary>
/// Draws an <see cref="AppIcon"/> from its Fluent System Icons paths, sized by <see cref="FontIcon.FontSize"/>.
/// Derives from <see cref="FontIcon"/> so the glyph styles (menu highlight, disabled, accent) still apply.
/// </summary>
public class FluentIcon : FontIcon
{
    private static readonly Dictionary<AppIcon, (IconLayerRole Role, Geometry Geometry)[]> Geometries = [];

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon),
        typeof(AppIcon?),
        typeof(FluentIcon),
        new FrameworkPropertyMetadata(null, OnIconChanged));

    public AppIcon? Icon
    {
        get => (AppIcon?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    private Canvas? _canvas;

    /// <summary>Parsed and frozen once per icon, so icons can be shared across threads and instances.</summary>
    public static (IconLayerRole Role, Geometry Geometry)[] GetLayers(AppIcon icon)
    {
        lock (Geometries)
        {
            if (Geometries.TryGetValue(icon, out var layers))
                return layers;

            layers = [.. AppIconPaths.Get(icon).Select(layer =>
            {
                var geometry = Geometry.Parse(layer.Data);
                geometry.Freeze();
                return (layer.Role, geometry);
            })];

            Geometries[icon] = layers;
            return layers;
        }
    }

    protected override UIElement InitializeChildren()
    {
        _canvas = new Canvas { Width = AppIconPaths.Artboard, Height = AppIconPaths.Artboard };
        BuildPaths();

        // Glyph text never mirrors in RTL; keep paths the same, flipping only where BaseIcon asks for it
        var box = new Viewbox { Child = _canvas, Stretch = Stretch.Uniform, FlowDirection = FlowDirection.LeftToRight };
        box.SetBinding(WidthProperty, new Binding(nameof(FontSize)) { Source = this });
        box.SetBinding(HeightProperty, new Binding(nameof(FontSize)) { Source = this });

        return box;
    }

    private void BuildPaths()
    {
        if (_canvas is null)
            return;

        _canvas.Children.Clear();
        if (Icon is not { } icon)
            return;

        foreach (var (role, geometry) in GetLayers(icon))
        {
            var path = new System.Windows.Shapes.Path { Data = geometry };
            if (role is IconLayerRole.Accent && TryFindResource("IconAccentPathStyle") is Style accentStyle)
                path.Style = accentStyle;
            else
                path.SetBinding(System.Windows.Shapes.Shape.FillProperty, new Binding(nameof(Foreground)) { Source = this });

            _canvas.Children.Add(path);
        }
    }

    private static void OnIconChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((FluentIcon)d).BuildPaths();
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// The active tab's body, as the Windows app's TabFuseBackground: rounded top corners, and concave
/// flares that reach past its sides at the bottom, where it runs into the content below.
/// </summary>
public class TabFuseBackground : Control
{
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<TabFuseBackground, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<TabFuseBackground, double>(nameof(CornerRadius), 6);

    public static readonly StyledProperty<double> FlareRadiusProperty =
        AvaloniaProperty.Register<TabFuseBackground, double>(nameof(FlareRadius), 6);

    static TabFuseBackground()
    {
        AffectsRender<TabFuseBackground>(FillProperty, CornerRadiusProperty, FlareRadiusProperty);
        ClipToBoundsProperty.OverrideDefaultValue<TabFuseBackground>(false);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public double FlareRadius
    {
        get => GetValue(FlareRadiusProperty);
        set => SetValue(FlareRadiusProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        var corner = Math.Min(CornerRadius, Math.Min(width, height) / 2);
        var flare = Math.Min(FlareRadius, height - corner);

        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(-flare, height), true);
            path.ArcTo(new Point(0, height - flare), new Size(flare, flare), 0, false, SweepDirection.CounterClockwise);
            path.LineTo(new Point(0, corner));
            path.ArcTo(new Point(corner, 0), new Size(corner, corner), 0, false, SweepDirection.Clockwise);
            path.LineTo(new Point(width - corner, 0));
            path.ArcTo(new Point(width, corner), new Size(corner, corner), 0, false, SweepDirection.Clockwise);
            path.LineTo(new Point(width, height - flare));
            path.ArcTo(new Point(width + flare, height), new Size(flare, flare), 0, false, SweepDirection.CounterClockwise);
            path.EndFigure(true);
        }

        context.DrawGeometry(Fill, null, geometry);
    }
}

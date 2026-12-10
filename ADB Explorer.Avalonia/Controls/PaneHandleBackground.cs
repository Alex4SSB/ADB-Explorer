using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// As the Windows app's PaneHandleBackground: a handle growing out of a pane's edge, with rounded corners on its
/// free side and concave flares reaching <see cref="FlareRadius"/> past it where it meets the edge, left unstroked.
/// </summary>
public class PaneHandleBackground : Control
{
    public static readonly StyledProperty<Dock> AttachedEdgeProperty =
        AvaloniaProperty.Register<PaneHandleBackground, Dock>(nameof(AttachedEdge), Dock.Left);

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<PaneHandleBackground, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<PaneHandleBackground, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<PaneHandleBackground, double>(nameof(CornerRadius), 6);

    public static readonly StyledProperty<double> FlareRadiusProperty =
        AvaloniaProperty.Register<PaneHandleBackground, double>(nameof(FlareRadius), 6);

    static PaneHandleBackground()
    {
        AffectsRender<PaneHandleBackground>(AttachedEdgeProperty, FillProperty, StrokeProperty, CornerRadiusProperty, FlareRadiusProperty);
        ClipToBoundsProperty.OverrideDefaultValue<PaneHandleBackground>(false);
        IsHitTestVisibleProperty.OverrideDefaultValue<PaneHandleBackground>(false);
    }

    /// <summary>The side that joins the pane; the handle grows away from it.</summary>
    public Dock AttachedEdge
    {
        get => GetValue(AttachedEdgeProperty);
        set => SetValue(AttachedEdgeProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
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

        // Drawn as if attached to a left edge, depth across and length along, then turned into place
        var horizontalEdge = AttachedEdge is Dock.Top or Dock.Bottom;
        var depth = width;
        var length = height;
        if (horizontalEdge)
        {
            depth = height;
            length = width;
        }

        var corner = Math.Min(CornerRadius, Math.Min(depth, length) / 2);
        var flare = FlareRadius;

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(0, -flare), true);
            g.ArcTo(new Point(flare, 0), new Size(flare, flare), 0, false, SweepDirection.CounterClockwise);
            g.LineTo(new Point(depth - corner, 0));
            g.ArcTo(new Point(depth, corner), new Size(corner, corner), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(depth, length - corner));
            g.ArcTo(new Point(depth - corner, length), new Size(corner, corner), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(flare, length));
            g.ArcTo(new Point(0, length + flare), new Size(flare, flare), 0, false, SweepDirection.CounterClockwise);
            g.EndFigure(false);
        }

        var placement = AttachedEdge switch
        {
            Dock.Right => new Matrix(-1, 0, 0, 1, width, 0),
            Dock.Top => new Matrix(0, 1, 1, 0, 0, 0),
            Dock.Bottom => new Matrix(0, -1, 1, 0, 0, height),
            _ => Matrix.Identity,
        };

        Pen? pen = null;
        if (Stroke is { } stroke)
            pen = new Pen(stroke, 1);

        using (context.PushTransform(placement))
        {
            context.DrawGeometry(Fill, pen, geometry);
        }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>An indeterminate spinning arc, as the Windows app's ProgressRing; spins only while visible.</summary>
public sealed class ProgressRing : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Foreground));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<ProgressRing, double>(nameof(StrokeThickness), 2.5);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };

    private double _angle;

    static ProgressRing()
    {
        AffectsRender<ProgressRing>(ForegroundProperty, StrokeThicknessProperty);
    }

    public ProgressRing()
    {
        _timer.Tick += (_, _) =>
        {
            // A hidden page keeps the ring attached; don't redraw it there
            if (!IsEffectivelyVisible)
                return;

            _angle = (_angle + 6) % 360;
            InvalidateVisual();
        };
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsVisibleProperty)
            UpdateTimer();
    }

    private void UpdateTimer()
    {
        if (IsVisible && VisualRoot is not null)
            _timer.Start();
        else
            _timer.Stop();
    }

    public override void Render(DrawingContext context)
    {
        var brush = Foreground ?? Brushes.Gray;
        var thickness = StrokeThickness;
        var radius = (Math.Min(Bounds.Width, Bounds.Height) - thickness) / 2;
        if (radius <= 0)
            return;

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var start = _angle * Math.PI / 180;
        var end = start + Math.PI * 1.5;
        var geometry = new StreamGeometry();

        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(PointOn(center, radius, start), false);
            ctx.ArcTo(PointOn(center, radius, end), new Size(radius, radius), 0, true, SweepDirection.Clockwise);
        }

        context.DrawGeometry(null, new Pen(brush, thickness, lineCap: PenLineCap.Round), geometry);
    }

    private static Point PointOn(Point center, double radius, double angle) =>
        new(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
}

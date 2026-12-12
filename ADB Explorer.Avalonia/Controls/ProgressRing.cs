using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// A spinning arc, as the Windows app's ProgressRing, spinning only while visible; with
/// <see cref="IsIndeterminate"/> off it draws <see cref="Value"/> of <see cref="Maximum"/> instead.
/// </summary>
public sealed class ProgressRing : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Foreground));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<ProgressRing, double>(nameof(StrokeThickness), 2.5);

    public static readonly StyledProperty<bool> IsIndeterminateProperty =
        AvaloniaProperty.Register<ProgressRing, bool>(nameof(IsIndeterminate), true);

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ProgressRing, double>(nameof(Value));

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<ProgressRing, double>(nameof(Maximum), 100);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };

    private double _angle;

    static ProgressRing()
    {
        AffectsRender<ProgressRing>(ForegroundProperty, StrokeThicknessProperty, IsIndeterminateProperty, ValueProperty, MaximumProperty);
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

    public bool IsIndeterminate
    {
        get => GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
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

        if (change.Property == IsVisibleProperty || change.Property == IsIndeterminateProperty)
            UpdateTimer();
    }

    private void UpdateTimer()
    {
        if (IsVisible && IsIndeterminate && VisualRoot is not null)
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
        var sweep = Math.PI * 1.5;

        // A determinate ring starts at the top and grows clockwise
        if (!IsIndeterminate)
        {
            var fraction = Maximum > 0 ? Math.Clamp(Value / Maximum, 0, 1) : 0;
            if (fraction <= 0)
                return;

            if (fraction >= 1)
            {
                context.DrawEllipse(null, new Pen(brush, thickness), center, radius, radius);
                return;
            }

            start = -Math.PI / 2;
            sweep = fraction * Math.PI * 2;
        }

        var end = start + sweep;
        var geometry = new StreamGeometry();

        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(PointOn(center, radius, start), false);
            ctx.ArcTo(PointOn(center, radius, end), new Size(radius, radius), 0, sweep > Math.PI, SweepDirection.Clockwise);
        }

        context.DrawGeometry(null, new Pen(brush, thickness, lineCap: PenLineCap.Round), geometry);
    }

    private static Point PointOn(Point center, double radius, double angle) =>
        new(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
}

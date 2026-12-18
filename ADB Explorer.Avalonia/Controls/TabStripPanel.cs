using Avalonia;
using Avalonia.Controls;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// The Windows app's TabStripPanel: every tab the same width, <see cref="MaxTabWidth"/> when they all
/// fit, else the available width split evenly (never below <see cref="MinTabWidth"/>).
/// Its separators aren't drawn: Avalonia's Panel.Render is sealed.
/// </summary>
public class TabStripPanel : Panel
{
    public static readonly StyledProperty<double> MaxTabWidthProperty =
        AvaloniaProperty.Register<TabStripPanel, double>(nameof(MaxTabWidth), 240);

    public static readonly StyledProperty<double> MinTabWidthProperty =
        AvaloniaProperty.Register<TabStripPanel, double>(nameof(MinTabWidth), 48);

    /// <summary>Widest a tab's visible body may get, excluding its container's own margin.</summary>
    public double MaxTabWidth
    {
        get => GetValue(MaxTabWidthProperty);
        set => SetValue(MaxTabWidthProperty, value);
    }

    public double MinTabWidth
    {
        get => GetValue(MinTabWidthProperty);
        set => SetValue(MinTabWidthProperty, value);
    }

    private double _slotWidth;

    static TabStripPanel()
    {
        AffectsMeasure<TabStripPanel>(MaxTabWidthProperty, MinTabWidthProperty);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = Children.Count;
        if (count == 0)
        {
            _slotWidth = 0;
            return default;
        }

        var margin = Children[0].Margin.Left + Children[0].Margin.Right;
        var max = MaxTabWidth + margin;
        var min = Math.Min(MinTabWidth + margin, max);

        if (double.IsInfinity(availableSize.Width))
            _slotWidth = max;
        else
            _slotWidth = Math.Clamp(Math.Floor(availableSize.Width / count), min, max);

        var height = 0d;
        foreach (var child in Children)
        {
            child.Measure(new Size(_slotWidth, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(_slotWidth * count, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0d;
        foreach (var child in Children)
        {
            child.Arrange(new Rect(x, 0, _slotWidth, finalSize.Height));
            x += _slotWidth;
        }

        return finalSize;
    }
}

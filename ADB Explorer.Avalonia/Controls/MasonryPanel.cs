using Avalonia;
using Avalonia.Controls;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>As the Windows app's MasonryPanel: each child goes under the shortest of <see cref="Columns"/> columns.</summary>
public sealed class MasonryPanel : Panel
{
    public static readonly StyledProperty<int> ColumnsProperty =
        AvaloniaProperty.Register<MasonryPanel, int>(nameof(Columns), 1);

    static MasonryPanel()
    {
        AffectsMeasure<MasonryPanel>(ColumnsProperty);
    }

    public int Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0 || Columns <= 0)
            return default;

        var heights = new double[Columns];
        var columnWidth = 0.0;

        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            heights[Shortest(heights)] += child.DesiredSize.Height;
            columnWidth = Math.Max(columnWidth, child.DesiredSize.Width);
        }

        return new Size(columnWidth * Columns, heights.Max());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0 || Columns <= 0)
            return finalSize;

        var heights = new double[Columns];
        var columnWidth = finalSize.Width / Columns;

        foreach (var child in Children)
        {
            var column = Shortest(heights);
            var height = child.DesiredSize.Height;
            child.Arrange(new Rect(column * columnWidth, heights[column], columnWidth, height));
            heights[column] += height;
        }

        return finalSize;
    }

    private static int Shortest(double[] heights)
    {
        var index = 0;
        for (var i = 1; i < heights.Length; i++)
        {
            if (heights[i] < heights[index])
                index = i;
        }

        return index;
    }
}

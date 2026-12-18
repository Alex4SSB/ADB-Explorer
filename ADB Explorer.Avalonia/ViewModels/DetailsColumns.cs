using ADB_Explorer.AvaloniaUI.Models;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Media.Transformation;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>Widths of the details view's resizable columns; the header and every row share them.</summary>
public partial class DetailsColumns : ObservableObject
{
    /// <summary>The icon column, fixed as in the Windows app.</summary>
    public const double IconWidth = 30;

    public const double MinWidth = 40;

    [ObservableProperty]
    public partial double NameWidth { get; set; } = 300;

    [ObservableProperty]
    public partial double ModifiedWidth { get; set; } = 180;

    [ObservableProperty]
    public partial double TypeWidth { get; set; } = 150;

    /// <summary>The rows' text size, as the Windows app's details grid.</summary>
    public const double RowFontSize = 13;

    [ObservableProperty]
    public partial double SizeWidth { get; set; } = FitViewSizeLink();

    /// <summary>The Windows app sizes this column to its content: wide enough for a folder's "View size" link.</summary>
    private static double FitViewSizeLink()
    {
        using var layout = new TextLayout(Strings.Resources.S_BUTTON_VIEW_SIZE, Typeface.Default, RowFontSize, null);

        // The link's padding (4 a side) and margin (4 a side), plus the column's resize gap
        return Math.Max(MinWidth, Math.Ceiling(layout.Width) + 24);
    }

    public void Resize(SortColumn column, double delta)
    {
        switch (column)
        {
            case SortColumn.Name:
                NameWidth = Math.Max(MinWidth, NameWidth + delta);
                break;
            case SortColumn.Modified:
                ModifiedWidth = Math.Max(MinWidth, ModifiedWidth + delta);
                break;
            case SortColumn.Type:
                TypeWidth = Math.Max(MinWidth, TypeWidth + delta);
                break;
            case SortColumn.Size:
                SizeWidth = Math.Max(MinWidth, SizeWidth + delta);
                break;
        }
    }

    public static readonly FuncValueConverter<double, GridLength> ToGridLength = new(width => new GridLength(width));

    /// <summary>(SortColumn, column name) to whether that column's header shows the sort chevron.</summary>
    public static readonly IValueConverter IsSortedBy = new FuncValueConverter<SortColumn, string, bool>((sorted, name) => sorted.ToString() == name);

    /// <summary>The header's up arrow, turned over when descending; a transform so a transition can animate it.</summary>
    public static readonly FuncValueConverter<bool, ITransform> SortArrowTurn = new(descending => TransformOperations.Parse(descending ? "rotate(180deg)" : "rotate(0deg)"));
}

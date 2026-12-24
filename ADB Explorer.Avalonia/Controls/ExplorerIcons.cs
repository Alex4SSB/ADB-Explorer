using ADB_Explorer.Models.Icons;
using ADB_Explorer.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>The explorer's toolbar and menu icons that the Windows app builds in code, drawn the same way.</summary>
public static class ExplorerIcons
{
    /// <summary>As the Windows app's ThumbsSizeSelector.CreateIcon: a new element per call, since one can't have two parents.</summary>
    public static Control ThumbSize(ThumbnailSize size, double px = 16) => size switch
    {
        ThumbnailSize.Content => new AppIconView { Icon = AppIcon.AppsList, Size = px },
        ThumbnailSize.Tiles => new VectorIconView { Icon = VectorIcons.AppsListDetail, Size = px },
        ThumbnailSize.Disabled => new ComposedIconView { Icon = ComposedIcons.TextJustify, Size = px },
        ThumbnailSize.Large => LargeThumbs(px),
        ThumbnailSize.ExtraLarge => new AppIconView { Icon = AppIcon.ImageLine, Size = px },
        _ => new AppIconView { Icon = AppIcon.Grid, Size = px },
    };

    /// <summary>
    /// The Windows app's LargeThumbsIcon: two squares side by side, a little wider than the other icons;
    /// a fixed width would clip the second one.
    /// </summary>
    private static Control LargeThumbs(double px)
    {
        var square = px / 2;

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 1, -1, 0),
            Spacing = 0.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new AppIconView { Icon = AppIcon.Stop, Size = square },
                new AppIconView { Icon = AppIcon.Stop, Size = square },
            },
        };
    }

    /// <summary>The Windows app's SortDirectionIcon: an up and a down arrow, the active one larger, filled and accented.</summary>
    public static Control SortDirection(bool descending)
    {
        var up = Arrow(descending ? AppIcon.ArrowSortUp : AppIcon.ArrowSortUpFilled, active: !descending);
        var down = Arrow(descending ? AppIcon.ArrowSortDownFilled : AppIcon.ArrowSortDown, active: descending);
        down.Margin = new Thickness(-5, 0, 0, 0);
        Grid.SetColumn(down, 1);

        // Two equal columns with centered arrows, as the WPF Grid lays them out
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { up, down },
        };
    }

    // The active arrow is the filled icon, which stands in for the bold glyph it once was
    private static AppIconView Arrow(AppIcon icon, bool active)
    {
        var arrow = new AppIconView { Icon = icon, Size = active ? 14 : 10, HorizontalAlignment = HorizontalAlignment.Center };
        if (active)
            arrow.Classes.Add("accentGlyph");

        return arrow;
    }
}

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

    /// <summary>The Windows app's LargeThumbsIcon: two squares side by side.</summary>
    private static Control LargeThumbs(double px)
    {
        var square = px / 2;

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Width = px,
            Height = px,
            Spacing = 0.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new AppIconView { Icon = AppIcon.Stop, Size = square },
                new AppIconView { Icon = AppIcon.Stop, Size = square },
            },
        };
    }

    /// <summary>The Windows app's SortDirectionIcon: an up and a down arrow, the active one larger, bold and accented.</summary>
    public static Control SortDirection(bool descending)
    {
        var up = Arrow(active: !descending);
        var down = Arrow(active: descending);
        down.Margin = new Thickness(-4, 0, 0, 0);
        down.RenderTransform = new RotateTransform(180);
        Grid.SetColumn(down, 1);

        // Two equal columns with centered arrows, as the WPF Grid lays them out
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { up, down },
        };
    }

    private static AppIconView Arrow(bool active)
    {
        // No IsBold: WPF's FluentIcon draws paths and ignores FontWeight
        var arrow = new AppIconView { Icon = AppIcon.ArrowUp, Size = active ? 14 : 10, HorizontalAlignment = HorizontalAlignment.Center };
        if (active)
            arrow.Classes.Add("accentGlyph");

        return arrow;
    }
}

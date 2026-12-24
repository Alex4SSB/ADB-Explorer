using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// A file's picture in the Content and icon views: its device thumbnail once loaded, else its theme icon,
/// in a box of the Windows app's size for the view. At <see cref="ThumbnailSize.Drag"/> it's the details
/// pane's picture, sized by its container.
/// </summary>
public class FileThumbnailView : Decorator
{
    public static readonly StyledProperty<FileItem?> ItemProperty =
        AvaloniaProperty.Register<FileThumbnailView, FileItem?>(nameof(Item));

    public static readonly StyledProperty<ThumbnailSize> ViewSizeProperty =
        AvaloniaProperty.Register<FileThumbnailView, ThumbnailSize>(nameof(ViewSize), ThumbnailSize.Content);

    private ThumbnailSlot? _slot;

    public FileItem? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public ThumbnailSize ViewSize
    {
        get => GetValue(ViewSizeProperty);
        set => SetValue(ViewSizeProperty, value);
    }

    /// <summary>The picture's box, as the Windows app's ThumbnailSizeConverter sizes it.</summary>
    public static Size BoxSize(ThumbnailSize size) => size switch
    {
        ThumbnailSize.Medium => new(60, 55),
        ThumbnailSize.Large => new(96, 96),
        ThumbnailSize.ExtraLarge => new(192, 170),
        _ => new(32, 32),
    };

    /// <summary>An icon cell's width per view, as the Windows app's icon view containers.</summary>
    public static readonly IValueConverter CellWidth = new FuncValueConverter<ThumbnailSize, double>(size => size switch
    {
        ThumbnailSize.Large => 116,
        ThumbnailSize.ExtraLarge => 210,
        _ => 80,
    });

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ItemProperty || change.Property == ViewSizeProperty)
            Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(null);
    }

    private void Refresh()
    {
        if (VisualRoot is null || Item is not { } item)
        {
            Watch(null);
            Child = null;
            return;
        }

        var box = BoxSize(ViewSize);
        Width = IsPaneSize ? double.NaN : box.Width;
        Height = IsPaneSize ? double.NaN : box.Height;

        Watch(item.Thumb);
        ThumbnailLoader.Request(item, ViewSize);
        ShowPicture();
    }

    private void Watch(ThumbnailSlot? slot)
    {
        if (ReferenceEquals(_slot, slot))
            return;

        // A recycled or removed cell stops its old row's load, as the Windows app's CancelLoading does
        if (_slot is not null)
        {
            _slot.PropertyChanged -= OnSlotChanged;
            _slot.Viewers--;
            ThumbnailLoader.Cancel(_slot);
        }

        _slot = slot;

        if (_slot is not null)
        {
            _slot.PropertyChanged += OnSlotChanged;
            _slot.Viewers++;
        }
    }

    private void OnSlotChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ThumbnailSlot.Image))
            ShowPicture();
    }

    private void ShowPicture()
    {
        if (Item is not { } item)
            return;

        var box = BoxSize(ViewSize);
        if (item.Thumb.Image is { } image)
        {
            var picture = new Image
            {
                Source = image,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = IsPaneSize ? VerticalAlignment.Center : VerticalAlignment.Bottom,
            };

            Child = item.Thumb.IsVideo && ThumbnailStore.IsIconLayout(ViewSize)
                ? WithVideoMark(picture, item)
                : picture;

            return;
        }

        var icon = FileIcons.For(item, IsPaneSize ? PaneIconSize : Math.Min(box.Width, box.Height));
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        Child = icon;
    }

    /// <summary>The Windows app's video mark: the default player's icon over the thumbnail's bottom right.</summary>
    private Control WithVideoMark(Image picture, FileItem item)
    {
        var mark = FileIcons.DefaultAppIcon(item, VideoMarkSize);
        mark.Width = VideoMarkSize;
        mark.Height = VideoMarkSize;
        mark.HorizontalAlignment = HorizontalAlignment.Right;
        mark.VerticalAlignment = VerticalAlignment.Bottom;
        mark.Margin = new Thickness(0, 0, -13, -2);

        var overlay = new Panel
        {
            MaxWidth = OverlayMaxWidth(ViewSize),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Bottom,
            Children = { mark },
        };

        return new Panel { Children = { picture, overlay } };
    }

    private const double VideoMarkSize = 32;

    /// <summary>The details pane's icon size while there's no thumbnail, as the Windows app's header.</summary>
    private const double PaneIconSize = 128;

    private bool IsPaneSize => ViewSize is ThumbnailSize.Drag;

    private static double OverlayMaxWidth(ThumbnailSize size) => size switch
    {
        ThumbnailSize.Medium => 50,
        ThumbnailSize.Large => 80,
        _ => 160,
    };
}

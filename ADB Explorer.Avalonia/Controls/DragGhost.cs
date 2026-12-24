using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// The drag image the desktop doesn't draw for a drag inside the app: the first item's thumbnail and a count,
/// with the Windows shell's "Move to folder" label, following the pointer. As the Windows app's drag window, a window of
/// its own, so it isn't cut at the app's edge. Avalonia's X11 drag sets the theme's dnd cursors.
/// </summary>
public sealed class DragGhost
{
    private readonly TopLevel _topLevel;
    private readonly AdornerLayer _layer;
    private readonly Control _ghost;
    private readonly TextBlock _label;
    private readonly AppIconView _effectIcon;
    private readonly Border _labelBox;
    private readonly Popup _window;
    private readonly bool _allowedDrop;

    /// <summary>Where the image was grabbed, which stays under the pointer; null for a file drag's image above it.</summary>
    private readonly Point? _grab;

    private readonly Size _imageSize;

    /// <summary>The Windows app's gap between the drag image and the cursor below it.</summary>
    private const double ImageGap = 5;

    private DragGhost(TopLevel topLevel, AdornerLayer layer, Control picture, Size imageSize, Point? grab, string? pillText)
    {
        _topLevel = topLevel;
        _layer = layer;
        _grab = grab;
        _imageSize = imageSize;

        // As the Windows app's drag tooltip: the effect's icon, the words in blue and the folder's name in the text color
        _label = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DodgerBlue };
        _effectIcon = new AppIconView { Size = 12, Width = 16, Margin = new Thickness(0, 0, 2, 0), HorizontalAlignment = HorizontalAlignment.Left };
        _effectIcon[!AppIconView.ForegroundProperty] = _effectIcon.GetResourceObservable("TextFillColorPrimaryBrush").ToBinding();
        _labelBox = new Border
        {
            Padding = new Thickness(4),
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Gray,
            Margin = new Thickness(6, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _effectIcon, _label } },
            IsVisible = false,
        };
        _labelBox[!Border.BackgroundProperty] = _labelBox.GetResourceObservable("SolidBackgroundFillColorQuarternaryBrush").ToBinding();

        // Rounded as the system's tooltips are
        _labelBox[!Border.CornerRadiusProperty] = _labelBox.GetResourceObservable("OverlayCornerRadius").ToBinding();

        // As the Windows app's drag window: the image's halves, the source pill from its middle, the tooltip level with its bottom
        var half = imageSize.Height / 2;
        Grid.SetRowSpan(picture, 2);
        Grid.SetColumn(_labelBox, 1);
        Grid.SetRowSpan(_labelBox, 2);
        _ghost = new Grid
        {
            ColumnDefinitions = new("Auto,Auto"),
            RowDefinitions = new($"{half},{half},Auto"),
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Children = { picture, _labelBox },
        };

        if (pillText is not null)
            ((Grid)_ghost).Children.Add(Pill(pillText));

        // Its offsets are then its top left corner in the layer, which may be anywhere on the screen
        _window = new Popup
        {
            Child = _ghost,
            PlacementTarget = layer,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight,
            PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.None,
            PlacementRect = new Rect(0, 0, 1, 1),
            IsHitTestVisible = false,
            Topmost = true,
        };

        // The drop goes to what's under the image
        _window.Opened += (_, _) => X11FrameExtents.LetInputThrough(TopLevel.GetTopLevel(_ghost)?.TryGetPlatformHandle()?.Handle ?? 0);
        layer.Children.Add(_window);

        // The window takes drags everywhere, so the ghost follows the pointer outside the drop targets too
        _allowedDrop = DragDrop.GetAllowDrop(topLevel);
        DragDrop.SetAllowDrop(topLevel, true);
        topLevel.AddHandler(DragDrop.DragOverEvent, OnBubbleDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        topLevel.AddHandler(DragDrop.DragEnterEvent, OnBubbleDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        topLevel.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Shows the ghost for a drag of these items out of the given element's window.</summary>
    public static DragGhost? Begin(Visual origin, IReadOnlyList<FileItem> items)
    {
        if (items.Count == 0 || TopLevel.GetTopLevel(origin) is not { } topLevel || AdornerLayer.GetAdornerLayer(origin) is not { } layer)
            return null;

        var picture = new Panel { HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.9, Children = { new FileThumbnailView { Item = items[0], ViewSize = ThumbnailSize.Large } } };

        return new DragGhost(topLevel, layer, picture, FileThumbnailView.BoxSize(ThumbnailSize.Large), null, SourcePill(items));
    }

    /// <summary>Shows a drive's own icon and name, as the Windows app drags a drive card or node.</summary>
    public static DragGhost? BeginDrive(Visual origin, ADB_Explorer.ViewModels.DriveViewModel drive)
    {
        if (TopLevel.GetTopLevel(origin) is not { } topLevel || AdornerLayer.GetAdornerLayer(origin) is not { } layer)
            return null;

        var size = FileThumbnailView.BoxSize(ThumbnailSize.Large);
        var icon = DriveVisuals.CreateIcon(drive.Type, drive.IsTrashEmpty, Math.Min(size.Width, size.Height) * 0.8);
        var picture = new Panel { Width = size.Width, Height = size.Height, Opacity = 0.9 };
        if (icon is not null)
        {
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            picture.Children.Add(icon);
        }

        var name = drive.DisplayName;

        return new DragGhost(topLevel, layer, picture, size, null, name.Length > PillNameLength ? name[..PillNameLength] + "\u2026" : name);
    }

    /// <summary>Shows a snapshot of <paramref name="source"/> as the drag image, held at <paramref name="grab"/> as the Windows app's tab drag.</summary>
    /// <summary>A drag of something drawn for it, as a tab's header: <paramref name="picture"/> held where it was grabbed.</summary>
    public static DragGhost? BeginPicture(Visual origin, Control picture, Size size, Point grab)
    {
        if (TopLevel.GetTopLevel(origin) is not { } topLevel || AdornerLayer.GetAdornerLayer(origin) is not { } layer)
            return null;

        picture.Width = size.Width;
        picture.Height = size.Height;
        picture.Opacity = 0.8;

        return new DragGhost(topLevel, layer, picture, size, grab, null);
    }

    /// <summary>A control's look as a picture, for a part of a drawn drag image (a tab's icon).</summary>
    public static Image? Snapshot(Control source)
    {
        if (TopLevel.GetTopLevel(source) is not { } topLevel || source.Bounds.Width <= 0 || source.Bounds.Height <= 0)
            return null;

        var scale = topLevel.RenderScaling;
        var size = source.Bounds.Size;
        var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale)), new Vector(96 * scale, 96 * scale));
        bitmap.Render(source);

        return new Image { Source = bitmap, Width = size.Width, Height = size.Height };
    }

    /// <summary>The tooltip's text while it shows, for the debug pipe.</summary>
    public string? LabelText => _labelBox.IsVisible ? string.Concat(_label.Inlines?.OfType<Run>().Select(r => r.Text) ?? []) : null;

    /// <summary>Where the image is on the screen, for the debug pipe; null while it's hidden.</summary>
    public PixelPoint? ScreenPosition => _window.IsOpen ? _ghost.PointToScreen(default) : null;

    /// <summary>A tab drop's tooltip beside the image, as "Split horizontally" or "Open in new tab"; null hides it.</summary>
    public void SetLabel(string? text)
    {
        // The Windows app's pane icon (Segoe U+E8A0) for a new tab or a split
        _labelBox.IsVisible = text is not null;
        _effectIcon.Icon = AppIcon.OpenPane;
        _effectIcon.IsVisible = true;
        _label.Inlines = text is null ? [] : [new Run(text) { Foreground = Brushes.DodgerBlue }];
    }

    /// <summary>What a drop on <paramref name="target"/> would do.</summary>
    public void SetTarget(DragDropEffects effect, DropTarget? target)
    {
        if (target is { IsInstall: true } && effect is not DragDropEffects.None)
        {
            SetLabel(Strings.Resources.S_DRAG_INSTALL);
            _effectIcon.Icon = AppIcon.Download;
            return;
        }

        SetEffect(effect, target?.Name);
    }

    /// <summary>The effect a drop target settles on, and the folder it names, as "Move to folder".</summary>
    public void SetEffect(DragDropEffects effect, string? folderName)
    {
        string? format = null;
        if (folderName is not null && effect.HasFlag(DragDropEffects.Move))
        {
            format = Strings.Resources.S_DRAGDROP_MOVE_TO;
            _effectIcon.Icon = AppIcon.ArrowRight;
        }
        else if (folderName is not null && effect.HasFlag(DragDropEffects.Copy))
        {
            format = Strings.Resources.S_DRAGDROP_COPY_TO;
            _effectIcon.Icon = AppIcon.Add;
        }
        else if (folderName is not null && effect.HasFlag(DragDropEffects.Link))
        {
            format = Strings.Resources.S_DRAGDROP_LINK;
            _effectIcon.Icon = AppIcon.ArrowUpRight;
        }

        _labelBox.IsVisible = format is not null;
        if (format is null)
            return;

        _effectIcon.IsVisible = true;

        // The name between the words, as the Windows app's insert range
        var index = format.IndexOf("{0}", StringComparison.Ordinal);
        var name = new Run(folderName);
        name[!TextElement.ForegroundProperty] = name.GetResourceObservable("TextFillColorPrimaryBrush").ToBinding();

        _label.Inlines = index < 0
            ? [new Run(format)]
            : [new Run(format[..index]), name, new Run(format[(index + 3)..])];
    }

    public void End()
    {
        _window.IsOpen = false;
        _layer.Children.Remove(_window);
        _topLevel.RemoveHandler(DragDrop.DragOverEvent, OnBubbleDragOver);
        _topLevel.RemoveHandler(DragDrop.DragEnterEvent, OnBubbleDragOver);
        _topLevel.RemoveHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        DragDrop.SetAllowDrop(_topLevel, _allowedDrop);
    }

    // Drag events only bubble, so this runs after the drop targets; one that didn't handle it allows no drop
    private void OnBubbleDragOver(object? sender, DragEventArgs e)
    {
        if (!e.Handled)
        {
            e.DragEffects = DragDropEffects.None;
            SetEffect(DragDropEffects.None, null);
        }

        // The image hovers just above the cursor, centered on it, as in the Windows app; a grabbed one stays where it was held
        var point = e.GetPosition(_layer);
        if (_grab is { } grab)
        {
            _window.HorizontalOffset = point.X - grab.X;
            _window.VerticalOffset = point.Y - grab.Y;
        }
        else
        {
            _window.HorizontalOffset = point.X - _imageSize.Width / 2;
            _window.VerticalOffset = point.Y - _imageSize.Height - ImageGap;
        }

        _window.IsOpen = true;
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (ReferenceEquals(e.Source, _topLevel))
            _window.IsOpen = false;
    }

    /// <summary>
    /// As the Windows app's GetSourcePill: how many items, or the one item's name; none for a single item
    /// whose image is its thumbnail, which already shows what it is.
    /// </summary>
    private static string? SourcePill(IReadOnlyList<FileItem> items)
    {
        if (items.Count > 1)
            return Strings.Plurals.ItemCount(items.Count);

        if (items[0].Thumb.Image is not null)
            return null;

        var name = items[0].Name;

        return name.Length > PillNameLength ? name[..PillNameLength] + "\u2026" : name;
    }

    private const int PillNameLength = 30;

    private static Border Pill(string text)
    {
        var pill = new Border
        {
            MaxWidth = FileThumbnailView.BoxSize(ThumbnailSize.Large).Width,
            Padding = new Thickness(8, 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Child = new TextBlock { Text = text, FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
        };
        pill[!Border.BackgroundProperty] = pill.GetResourceObservable("SolidBackgroundFillColorBaseBrush").ToBinding();
        Grid.SetRow(pill, 1);
        Grid.SetRowSpan(pill, 2);

        return pill;
    }
}

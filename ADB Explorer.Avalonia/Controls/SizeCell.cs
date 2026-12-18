using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// The list's Size cell, as the Windows app's: a file's size, or for a folder (not a link) a "View size"
/// link, then "Calculating…", then its counted size, shared with the details pane through <see cref="FolderSizes"/>.
/// </summary>
public sealed class SizeCell : UserControl
{
    public static readonly StyledProperty<FileItem?> ItemProperty =
        AvaloniaProperty.Register<SizeCell, FileItem?>(nameof(Item));

    public static readonly StyledProperty<string?> DeviceIdProperty =
        AvaloniaProperty.Register<SizeCell, string?>(nameof(DeviceId));

    private readonly TextBlock _text = new()
    {
        Margin = new(10, 0),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Right,
        TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
    };

    // As the Windows app's link: 4,0 inside the cell, underlined on hover only (App.axaml)
    private readonly HyperlinkButton _link = new()
    {
        Padding = new(4, 2),
        Margin = new(4, 0),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Right,
        // Margin 0 over the details row's TextBlock style, which spaces its cells 10 a side
        Content = new TextBlock { Text = Strings.Resources.S_BUTTON_VIEW_SIZE, Margin = default },
    };

    public SizeCell()
    {
        ToolTip.SetTip(_link, Strings.Resources.S_VIEW_SIZE_TOOLTIP);
        _link.Click += (_, e) =>
        {
            e.Handled = true;
            if (Item is { } item && DeviceId is { } deviceId)
                _ = FolderSizes.CountAsync(deviceId, item.FullPath);
        };

        Content = new Panel { Children = { _text, _link } };
    }

    public FileItem? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public string? DeviceId
    {
        get => GetValue(DeviceIdProperty);
        set => SetValue(DeviceIdProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FolderSizes.Changed += OnFolderSizeChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        FolderSizes.Changed -= OnFolderSizeChanged;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ItemProperty || change.Property == DeviceIdProperty)
            Refresh();
    }

    private void OnFolderSizeChanged(string key)
    {
        if (Item is { } item && DeviceId is { } deviceId && FolderSizes.IsKeyOf(key, deviceId, item.FullPath))
            Refresh();
    }

    private void Refresh()
    {
        var item = Item;
        var deviceId = DeviceId;
        var isFolder = item is { Kind: FileKind.Folder, Package: null } && item.File?.IsLink is not true && deviceId is not null;

        _link.IsVisible = false;
        if (!isFolder)
        {
            _text.Text = item?.SizeText ?? "";
            return;
        }

        if (FolderSizes.Get(deviceId!, item!.FullPath) is { } counted)
            _text.Text = counted.SizeText;
        else if (FolderSizes.IsCounting(deviceId!, item.FullPath))
            _text.Text = Strings.Resources.S_STATUS_CALCULATING_SIZE;
        else
        {
            _text.Text = "";
            _link.IsVisible = true;
        }
    }
}

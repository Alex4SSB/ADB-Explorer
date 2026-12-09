using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Services;
using Avalonia.Controls;
using R = ADB_Explorer.Strings.Resources;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The explorer's file actions, as the Windows app's main toolbar (MainToolBar).</summary>
public partial class FileActionsBar : UserControl
{
    public FileActionsBar() => InitializeComponent();

    private static readonly (string Name, ThumbnailSize Size)[] ViewSizes =
    [
        (R.S_THUMBSIZE_XL, ThumbnailSize.ExtraLarge),
        (R.S_THUMBSIZE_LARGE, ThumbnailSize.Large),
        (R.S_THUMBSIZE_MEDIUM, ThumbnailSize.Medium),
        (R.S_THUMBSIZE_DETAILS, ThumbnailSize.Disabled),
        (R.S_THUMBSIZE_CONTENT, ThumbnailSize.Content),
    ];

    /// <summary>Lists the view sizes with the current one checked, like the View size entries of the context menu.</summary>
    private void OnViewSizeOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout flyout || DataContext is not MainViewModel vm)
            return;

        flyout.Items.Clear();
        foreach (var (name, size) in ViewSizes)
        {
            flyout.Items.Add(new MenuItem
            {
                Header = name,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = vm.ThumbsSize == size,
                Command = vm.SetViewSizeCommand,
                CommandParameter = size,
            });
        }
    }
}

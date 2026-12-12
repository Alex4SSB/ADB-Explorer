using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Helpers;
using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class ExplorerPaneView
{
    private void InitializeMiddleClick()
    {
        AddHandler(PointerPressedEvent, OnMiddlePressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnMiddleReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>As the Windows app: a middle press selects the item or drive under it, as a left one does.</summary>
    private void OnMiddlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed)
            return;

        switch (ItemUnder(e.Source))
        {
            case DriveViewModel drive:
                DriveList.SelectedItem = drive;
                break;
            case FileItem file when !FileList.Selection.SelectedItems.Contains(file):
                FileList.SelectedItem = file;
                break;
        }
    }

    /// <summary>A middle click on a folder or drive opens it in a new tab; in search results, any item's folder.</summary>
    private void OnMiddleReleased(object? sender, PointerReleasedEventArgs e)
    {
        // A right click on a drive card selects it and opens its menu
        if (e.InitialPressMouseButton is MouseButton.Right && ItemUnder(e.Source) is DriveViewModel card && TopLevel.GetTopLevel(this) is MainWindow window)
        {
            e.Handled = true;
            DriveList.SelectedItem = card;
            window.ShowDriveMenu(card, DriveList);
            return;
        }

        if (e.InitialPressMouseButton is not MouseButton.Middle || ViewModel is not { } main || Pane is not { } pane)
            return;

        string? path = ItemUnder(e.Source) switch
        {
            DriveViewModel drive => drive.Path,
            FileItem { IsFolderLike: true } folder => folder.FullPath,
            FileItem file when pane.IsSearchMode => PathHelper.GetParentPath(file.FullPath),
            _ => null,
        };

        if (string.IsNullOrEmpty(path))
            return;

        e.Handled = true;
        main.OpenInNewTab(path);
    }

    private object? ItemUnder(object? source)
        => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext;
}

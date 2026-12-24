using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// The navigation tree's context menu, as in the Windows app: a folder or drive node gets the file menu for
/// that folder, a device node the device menu. The node is marked while its menu is open; selection stays.
/// </summary>
public partial class MainWindow
{
    private readonly MenuFlyout _treeMenu = new() { Placement = PlacementMode.Pointer };

    private NavigationTreeNode? _treeMenuTarget;

    /// <summary>The open tree or drive card menu's items, for the debug pipe.</summary>
    internal IEnumerable<string> TreeMenuHeaders => _treeMenu.IsOpen ? _treeMenu.Items.OfType<MenuItem>().Select(m => m.Header?.ToString() ?? "") : [];

    private void InitializeTreeMenu()
    {
        // Tree items select on a right press; the menu must leave the selection (and the open folder) alone
        NavigationTree.AddHandler(PointerPressedEvent, OnTreePointerPressed, RoutingStrategies.Tunnel);
        NavigationTree.AddHandler(PointerReleasedEvent, OnTreePointerReleased, RoutingStrategies.Tunnel);
        _treeMenu.Closed += OnTreeMenuClosed;
        InitializeTreeRename();
    }

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(NavigationTree).Properties.IsRightButtonPressed && NodeUnder(e.Source) is not null)
            e.Handled = true;
    }

    private void OnTreePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        // As the Windows app: a middle click opens the device, drive or folder in a new tab
        if (e.InitialPressMouseButton is MouseButton.Middle && ViewModel is { } owner && NodeUnder(e.Source) is { } clicked)
        {
            e.Handled = true;
            owner.Tree.OpenNodeInNewTab(clicked);
            return;
        }

        if (e.InitialPressMouseButton is not MouseButton.Right || ViewModel is not { } viewModel || NodeUnder(e.Source) is not { } node)
            return;

        e.Handled = true;
        EndTreeMenu();

        bool hasItems;
        if (node.Device is { } device)
        {
            hasItems = FileContextMenu.FillDevice(_treeMenu, device, viewModel);
        }
        else
        {
            hasItems = viewModel.Pane.BeginActionScope(node);
            if (hasItems)
                FileContextMenu.Fill(_treeMenu, viewModel, isTreeMenu: true);

            hasItems = hasItems && _treeMenu.Items.Count > 0;
        }

        if (!hasItems)
        {
            viewModel.Pane.EndActionScope();
            return;
        }

        _treeMenuTarget = node;
        node.IsContextTarget = true;
        _treeMenu.ShowAt(NavigationTree, showAtPointer: true);
    }

    /// <summary>
    /// A drive card's menu, as the Windows app's: its tree node's file menu, without New or saved locations,
    /// which the drive view has no place to show.
    /// </summary>
    public void ShowDriveMenu(DriveViewModel drive, Control anchor)
    {
        EndTreeMenu();
        if (ViewModel is not { } viewModel || viewModel.Tree.FindDriveNode(drive) is not { } node || !viewModel.Pane.BeginActionScope(node, forbidNew: true))
            return;

        FileContextMenu.Fill(_treeMenu, viewModel, isTreeMenu: true);
        if (_treeMenu.Items.Count == 0)
        {
            viewModel.Pane.EndActionScope();
            return;
        }

        _treeMenuTarget = node;
        _treeMenu.ShowAt(anchor, showAtPointer: true);
    }

    private static NavigationTreeNode? NodeUnder(object? source)
        => (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext as NavigationTreeNode;

    // After the clicked item's command has read the scope
    private void OnTreeMenuClosed(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        EndTreeMenu();
        ViewModel?.Tree.StartQueuedEdit();
    }, DispatcherPriority.Background);

    private void EndTreeMenu()
    {
        if (_treeMenuTarget is not null)
            _treeMenuTarget.IsContextTarget = false;

        _treeMenuTarget = null;
        ViewModel?.Pane.EndActionScope();
    }
}

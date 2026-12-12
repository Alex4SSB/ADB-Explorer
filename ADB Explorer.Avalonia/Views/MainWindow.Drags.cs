using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// The window's drags, as in the Windows app: tabs reorder along the strip and split a pane they're dropped on;
/// tree items, drives and pages open in a new tab dropped on the strip, and the tree's folders move like files.
/// </summary>
public partial class MainWindow
{
    private readonly MenuFlyout _tabMenu = new();

    /// <summary>The Windows app's dragged tab: its header as an inactive tab, a card with the icon and the name.</summary>
    private Control TabDragPicture(Control header, ExplorerPaneViewModel tab)
    {
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        if (header.GetVisualDescendants().OfType<ContentControl>().FirstOrDefault(c => c.Content is Control) is { } iconHost
            && DragGhost.Snapshot(iconHost) is { } icon)
        {
            // 16 by 16, as the Windows app's tab icon in its drag window
            icon.Width = icon.Height = 16;
            icon.Stretch = Avalonia.Media.Stretch.Uniform;
            row.Children.Add(icon);
        }

        row.Children.Add(new TextBlock { Text = tab.TabDisplayName, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });

        var inner = new Border { Padding = new Thickness(6, 0), CornerRadius = new CornerRadius(6), Child = row };
        inner.Bind(Border.BackgroundProperty, this.GetResourceObservable("AppContentBackground"));
        var outer = new Border { CornerRadius = new CornerRadius(6), Child = inner };
        TextElement.SetFontWeight(outer, Avalonia.Media.FontWeight.Normal);
        outer.Bind(Border.BackgroundProperty, this.GetResourceObservable("SolidBackgroundFillColorBaseBrush"));
        outer.Bind(TextElement.ForegroundProperty, this.GetResourceObservable("TextFillColorPrimaryBrush"));

        return outer;
    }

    /// <summary>The tab's body, without the strip below it that the active tab fuses through.</summary>
    private static Size TabBodySize(Control header) => new(header.Bounds.Width, Math.Max(0, header.Bounds.Height - TabFuseStrip));

    /// <summary>The body's bottom margin in the tab template (Border Bd), hidden on the active tab, so measured from the header.</summary>
    private const double TabFuseStrip = 6;

    // The Windows app's tab menu icons: Fluent tab_desktop_multiple_add, tab_desktop_copy, layout_column_two_focus_right/left
    private const string TabAddIcon = "M3 3.5C3 2.11929 4.11929 1 5.5 1H10.5C11.8807 1 13 2.11929 13 3.5V8.5C13 9.71599 12.1319 10.7292 10.9816 10.9537C10.9938 10.8041 11 10.6528 11 10.5C11 10.3057 10.9899 10.1139 10.9703 9.9248C11.5683 9.72751 12 9.16416 12 8.5V4H7.5C6.67157 4 6 3.32843 6 2.5V2H5.5C4.67157 2 4 2.67157 4 3.5V5.20703C3.65136 5.30564 3.31679 5.43777 3 5.59971V3.5ZM10.7927 12.0008C10.6941 12.3494 10.5619 12.684 10.3999 13.0008H10.9987C13.2078 13.0008 14.9987 11.2099 14.9987 9.00077V5.50077C14.9987 4.68368 14.6067 3.95814 14.0005 3.50195V8.50019C14.0005 8.53821 13.9999 8.57609 13.9987 8.61383V9.00077C13.9987 10.6576 12.6555 12.0008 10.9987 12.0008H10.7927ZM7 2V2.5C7 2.77614 7.22386 3 7.5 3H11.9146C11.7087 2.4174 11.1531 2 10.5 2H7ZM10 10.5C10 12.9853 7.98528 15 5.5 15C3.01472 15 1 12.9853 1 10.5C1 8.01472 3.01472 6 5.5 6C7.98528 6 10 8.01472 10 10.5ZM6 8.5C6 8.22386 5.77614 8 5.5 8C5.22386 8 5 8.22386 5 8.5V10H3.5C3.22386 10 3 10.2239 3 10.5C3 10.7761 3.22386 11 3.5 11H5L5 12.5C5 12.7761 5.22386 13 5.5 13C5.77614 13 6 12.7761 6 12.5V11H7.5C7.77614 11 8 10.7761 8 10.5C8 10.2239 7.77614 10 7.5 10H6V8.5Z";

    private const string TabCopyIcon = "M7.50004 2C6.11933 2 5.00004 3.11929 5.00004 4.5V12.5C5.00004 13.8807 6.11933 15 7.50004 15H15.5C16.8807 15 18 13.8807 18 12.5V4.5C18 3.11929 16.8807 2 15.5 2H7.50004ZM17 4.5V5H10.5C10.2239 5 10 4.77614 10 4.5V3H15.5C16.3285 3 17 3.67157 17 4.5ZM9.00004 4.5C9.00004 5.32843 9.67161 6 10.5 6H17V12.5C17 13.3284 16.3285 14 15.5 14H7.50004C6.67161 14 6.00004 13.3284 6.00004 12.5V4.5C6.00004 3.67157 6.67161 3 7.50004 3H9.00004V4.5ZM12.5002 18C13.7097 18 14.7186 17.1411 14.9502 16H13.9149C13.709 16.5826 13.1534 17 12.5002 17H6.00024C4.34339 17 3.00024 15.6568 3.00024 14V7.49998C3.00024 6.84687 3.41765 6.29125 4.00025 6.08533V5.04999C2.85913 5.28162 2.00024 6.2905 2.00024 7.49998V14C2.00024 16.2091 3.79111 18 6.00024 18H12.5002Z";

    private const string FocusRightIcon = "M4.5 2C3.11929 2 2 3.11929 2 4.5V11.5C2 12.8807 3.11929 14 4.5 14H11.5C12.8807 14 14 12.8807 14 11.5V4.5C14 3.11929 12.8807 2 11.5 2H4.5ZM3 4.5C3 3.67157 3.67157 3 4.5 3H8V13H4.5C3.67157 13 3 12.3284 3 11.5V4.5Z";

    private const string FocusLeftIcon = "M4.5 2C3.11929 2 2 3.11929 2 4.5V11.5C2 12.8807 3.11929 14 4.5 14H11.5C12.8807 14 14 12.8807 14 11.5V4.5C14 3.11929 12.8807 2 11.5 2H4.5ZM8 13V3H11.5C12.3284 3 13 3.67157 13 4.5V11.5C13 12.3284 12.3284 13 11.5 13H8Z";

    /// <summary>The Windows app's tab menu (MenuDefinitions): new and duplicate, the split's actions, then closing.</summary>
    private void FillTabMenu(MainViewModel viewModel, ExplorerPaneViewModel tab)
    {
        var tabs = viewModel.Tabs;
        List<List<MenuItem>> groups = [[], [], []];

        static MenuItem Item(string header, Action run, Control? icon = null, string? gesture = null)
        {
            // Normal weight: the menu would take the active tab's bold from the header it opens at
            var item = new MenuItem { Header = header, Icon = icon, FontWeight = Avalonia.Media.FontWeight.Normal };
            if (gesture is not null)
                item.InputGesture = KeyGesture.Parse(gesture);

            item.Click += (_, _) => run();

            return item;
        }

        static Control PathIcon(string data) => new PathIcon { Data = Avalonia.Media.StreamGeometry.Parse(data), Width = 16, Height = 16 };

        groups[0].Add(Item(Strings.Resources.S_NEW_TAB, () => viewModel.NewTabCommand.Execute(null), PathIcon(TabAddIcon), "Ctrl+T"));
        groups[0].Add(Item(Strings.Resources.S_DUPLICATE_TAB, () => tabs.DuplicateTab(tab), PathIcon(TabCopyIcon)));

        if (tab.SplitInstance is null)
        {
            groups[1].Add(Item(Strings.Resources.S_SPLIT_HORIZONTALLY, () => tabs.ToggleSplit(tab), PathIcon(LayoutColumnTwo)));
            groups[1].Add(Item(Strings.Resources.S_SPLIT_VERTICALLY, () => tabs.ToggleSplit(tab, stacked: true), PathIcon(LayoutRowTwo)));
        }

        if (tabs.CanMergeWithNeighbor(tab, 1))
            groups[1].Add(Item(Strings.Resources.S_MERGE_WITH_RIGHT_TAB, () => tabs.MergeWithNeighbor(tab, 1), PathIcon(FocusRightIcon)));

        if (tabs.CanMergeWithNeighbor(tab, -1))
            groups[1].Add(Item(Strings.Resources.S_MERGE_WITH_LEFT_TAB, () => tabs.MergeWithNeighbor(tab, -1), PathIcon(FocusLeftIcon)));

        if (tab.SplitInstance is not null)
        {
            var stacked = tab.IsSplitStacked;
            groups[1].Add(Item(stacked ? Strings.Resources.S_CLOSE_TOP_PANE : Strings.Resources.S_CLOSE_LEFT_PANE, () => tabs.ClosePane(tab, closeFirst: true)));
            groups[1].Add(Item(stacked ? Strings.Resources.S_CLOSE_BOTTOM_PANE : Strings.Resources.S_CLOSE_RIGHT_PANE, () => tabs.ClosePane(tab, closeFirst: false)));
        }

        if (tabs.Tabs.Count > 1)
        {
            var before = tabs.TabsBefore(tab);
            var after = tabs.TabsAfter(tab);
            groups[2].Add(Item(Strings.Resources.S_CLOSE_TAB, () => tabs.CloseTab(tab), new AppIconView { Icon = AppIcon.Dismiss, Size = 16 }, "Ctrl+W"));
            groups[2].Add(Item(Strings.Resources.S_CLOSE_OTHER_TABS, () => tabs.CloseTabs(tabs.Tabs.ToList(), tab)));

            // From an edge tab, closing one side is closing all the others
            if (before.Count > 0 && after.Count > 0)
            {
                groups[2].Add(Item(Strings.Resources.S_CLOSE_TABS_TO_RIGHT, () => tabs.CloseTabs(after, tab)));
                groups[2].Add(Item(Strings.Resources.S_CLOSE_TABS_TO_LEFT, () => tabs.CloseTabs(before, tab)));
            }
        }

        _tabMenu.Items.Clear();
        foreach (var group in groups.Where(g => g.Count > 0))
        {
            if (_tabMenu.Items.Count > 0)
                _tabMenu.Items.Add(new Separator());

            foreach (var item in group)
            {
                _tabMenu.Items.Add(item);
            }
        }
    }

    private void InitializeDrags()
    {
        AppDrag.Attach(TabList, source => IsOnButton(source) ? null : TabUnder(source), StartTabDrag);
        AppDrag.Attach(NavigationTree, source => TreeNodeUnder(source) is { IsTemp: false, IsInEditMode: false } node ? node : null, StartTreeDrag);
        AppDrag.Attach(Footer, PageUnder, StartPageDrag);

        SelectOnRelease(TabList, source => IsOnButton(source) ? null : (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true));
        SelectOnRelease(NavigationTree, source => IsOnButton(source) || TreeNodeUnder(source) is not { IsInEditMode: false }
            ? null
            : (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true));

        // A right click opens the tab's menu without switching to it, as in the Windows app
        TabList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(TabList).Properties.IsRightButtonPressed && TabUnder(e.Source) is not null)
                e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // The release opens the menu by hand, at the pointer, as the list's and tree's menus do
        TabList.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton is not MouseButton.Right || TabUnder(e.Source) is not { } tab || ViewModel is not { } viewModel
                || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } header)
                return;

            e.Handled = true;
            FillTabMenu(viewModel, tab);
            _tabMenu.ShowAt(header, showAtPointer: true);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        // The whole title bar takes the drop, as the Windows app's: the strip, or the header bar it moves into
        foreach (var host in new Control[] { TabStrip, HeaderBar })
        {
            DragDrop.SetAllowDrop(host, true);
            host.AddHandler(DragDrop.DragEnterEvent, OnTabStripDragOver);
            host.AddHandler(DragDrop.DragOverEvent, OnTabStripDragOver);
            host.AddHandler(DragDrop.DragLeaveEvent, OnTabStripDragLeave);
            host.AddHandler(DragDrop.DropEvent, OnTabStripDrop);
        }
    }

    private static SidebarItem? PageUnder(object? source)
        => (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true)?.DataContext is SidebarItem { Kind: SidebarItemKind.Page } item ? item : null;

    private static bool IsOnButton(object? source) => (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;

    private static ExplorerPaneViewModel? TabUnder(object? source)
        => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as ExplorerPaneViewModel;

    private static NavigationTreeNode? TreeNodeUnder(object? source)
        => (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext as NavigationTreeNode;

    /// <summary>The item pressed, selected when the press ends on it without a drag.</summary>
    private Control? _pressedItem;

    /// <summary>
    /// As the Windows app's tab strip and tree: an item is selected when the mouse is released on it, so it can be pressed
    /// and dragged away without being selected. A double click selects at once, and expands a tree item.
    /// </summary>
    private void SelectOnRelease(Control owner, Func<object?, Control?> itemUnder)
    {
        owner.AddHandler(PointerPressedEvent, (_, e) =>
        {
            _pressedItem = null;
            if (!e.GetCurrentPoint(owner).Properties.IsLeftButtonPressed || itemUnder(e.Source) is not { } item)
                return;

            e.Handled = true;
            if (e.ClickCount > 1)
            {
                Select(item);
                if (item is TreeViewItem { ItemCount: > 0 } branch)
                    branch.IsExpanded = !branch.IsExpanded;

                return;
            }

            // Captured as the Windows app's: the moves that start a drag reach the strip after the pointer leaves it
            _pressedItem = item;
            e.Pointer.Capture(item);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        owner.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton is not MouseButton.Left || _pressedItem is not { } item)
                return;

            _pressedItem = null;
            e.Pointer.Capture(null);
            if (new Rect(item.Bounds.Size).Contains(e.GetPosition(item)))
                Select(item);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>
    /// Selects through the owning list, as its own click would: a container's IsSelected alone adds to the
    /// selection, leaving the last selected tree row selected too.
    /// </summary>
    private static void Select(Control item)
    {
        if (item is TreeViewItem treeItem)
        {
            if (treeItem.FindAncestorOfType<TreeView>() is { } tree && treeItem.DataContext is { } node)
                tree.SelectedItem = node;
            else
                treeItem.IsSelected = true;
        }
        else if (item is ListBoxItem listItem)
        {
            if (listItem.FindAncestorOfType<ListBox>() is { } list && listItem.DataContext is { } data)
                list.SelectedItem = data;
            else
                listItem.IsSelected = true;
        }
    }

    private async void StartTabDrag(PointerPressedEventArgs press, ExplorerPaneViewModel tab)
    {
        _pressedItem = null;
        AppDrag.Tab = tab;
        DataTransfer data = new();
        data.Add(DataTransferItem.Create(AppDrag.TabFormat, "tab"));

        // Held where the header was grabbed, as the Windows app's tab drag image
        if (TabList.ContainerFromItem(tab) is Control header)
            AppDrag.Ghost = DragGhost.BeginPicture(header, TabDragPicture(header, tab), TabBodySize(header), press.GetPosition(header));

        try
        {
            await InAppDrag.RunAsync(TabList, press, data, DragDropEffects.Move);
        }
        finally
        {
            AppDrag.Tab = null;
            AppDrag.Ghost?.End();
            AppDrag.Ghost = null;
            TabDropHints.HideAll();
        }
    }

    private async void StartTreeDrag(PointerPressedEventArgs press, NavigationTreeNode node)
    {
        _pressedItem = null;
        if (ViewModel is not { } viewModel || viewModel.Tree.GetNodeDevice(node) is not { Status: not DeviceStatus.Locked } device)
            return;

        // A device opens on its drives; a drive or folder opens itself
        AdbLocation location = node.Device is null && !string.IsNullOrEmpty(node.Path)
            ? new(node.Path)
            : new(Navigation.SpecialLocation.DriveView);

        // A folder, not a drive or device, also moves or copies into another folder as the list's items do
        var pane = viewModel.Pane;
        var isFolder = node is { Device: null, Drive: null } && !string.IsNullOrEmpty(node.Path);
        if (isFolder && pane.SelectedDevice?.ID == device.ID)
        {
            pane.BeginDrag([new FileItem(node.DisplayName, node.Path, FileKind.Folder, ADB_Explorer.Models.AbstractFile.FileType.Folder, null, null)]);
            AppDrag.Ghost = DragGhost.Begin(this, pane.DraggedItems);
        }

        node.IsDragSource = true;
        try
        {
            await AppDrag.DragLocationAsync(NavigationTree, press, new(device, location), LocationImage(node));
        }
        finally
        {
            node.IsDragSource = false;
            AppDrag.Ghost?.End();
            AppDrag.Ghost = null;
            if (isFolder)
                pane.EndDrag();
        }
    }

    /// <summary>A drive node's drag image is the drive's icon and name; a device's is a picture of its own row.</summary>
    private DragGhost? LocationImage(NavigationTreeNode node)
    {
        if (node.Drive is { } drive)
            return DragGhost.BeginDrive(NavigationTree, drive);

        if (NavigationTree.TreeContainerFromItem(node) is not TreeViewItem item
            || item.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "PART_LayoutRoot") is not { } row
            || DragGhost.Snapshot(row) is not { } picture)
            return null;

        return DragGhost.BeginPicture(row, picture, row.Bounds.Size, new Point(row.Bounds.Width / 2, row.Bounds.Height / 2));
    }

    private async void StartPageDrag(PointerPressedEventArgs press, SidebarItem item)
    {
        await AppDrag.DragLocationAsync(Footer, press, new(null, new(item.Page)));
    }

    /// <summary>Where a drop on the strip puts a tab: before the first tab whose middle is right of the pointer.</summary>
    private int TabInsertIndex(DragEventArgs e)
    {
        var count = TabList.ItemCount;
        for (var i = 0; i < count; i++)
        {
            if (TabList.ContainerFromIndex(i) is { } container && e.GetPosition(container).X < container.Bounds.Width / 2)
                return i;
        }

        return count;
    }

    /// <summary>
    /// Marks where a drop at <paramref name="e"/> puts a tab, as the Windows app's ShowReorderTarget: the gap between tabs
    /// nearest the pointer; a dragged tab's own two sides both leave it in place, marked on its left.
    /// </summary>
    private void ShowStripPill(DragEventArgs e)
    {
        var count = TabList.ItemCount;
        if (count == 0 || TabList.ContainerFromIndex(0) is null)
        {
            TabDropHints.HidePill();
            return;
        }

        var gap = TabInsertIndex(e);
        var from = AppDrag.Tab is { } tab && ViewModel is { } viewModel ? viewModel.Tabs.Tabs.IndexOf(tab) : -1;
        if (from >= 0 && gap == from + 1)
            gap = from;

        if (TabList.ContainerFromIndex(Math.Min(gap, count - 1)) is not Control neighbor
            || neighbor.TranslatePoint(default, TabList) is not { } origin)
        {
            TabDropHints.HidePill();
            return;
        }

        var x = origin.X - neighbor.Margin.Left;
        if (gap == count)
            x = origin.X + neighbor.Bounds.Width + neighbor.Margin.Right;

        TabDropHints.ShowPill(TabList, x, origin.Y, neighbor.Bounds.Height);
    }

    private void OnTabStripDragLeave(object? sender, DragEventArgs e)
    {
        // Leaving a tab bubbles here too, while still over the title bar
        if (sender is Control host && new Rect(host.Bounds.Size).Contains(e.GetPosition(host)))
            return;

        TabDropHints.HidePill();
    }

    /// <summary>The folders a drag of the list's items would open, none if any item isn't one.</summary>
    private List<FileItem> DraggedFolders()
    {
        if (ViewModel?.DragSource is not { DraggedItems: { Count: > 0 } items } || items.Any(i => !i.IsFolderLike))
            return [];

        return [.. items];
    }

    private void OnTabStripDragOver(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.DataTransfer.Contains(AppDrag.TabFormat))
            e.DragEffects = DragDropEffects.Move;
        else if (AppDrag.Location is not null || DraggedFolders().Count > 0)
            e.DragEffects = DragDropEffects.Copy;
        else
            e.DragEffects = DragDropEffects.None;

        // The plain arrow over the strip, as the Windows app's; the tooltip says what a drop does
        InAppDrag.PlainCursor = true;

        // A folder or place says it opens in a new tab, as the Windows app's drag window does
        if (e.DragEffects is DragDropEffects.Copy)
            AppDrag.Ghost?.SetLabel(Strings.Resources.S_DRAG_OPEN_IN_NEW_TAB);
        else
            AppDrag.Ghost?.SetEffect(DragDropEffects.None, null);

        TabDropHints.HideSplit();
        if (e.DragEffects is DragDropEffects.None)
            TabDropHints.HidePill();
        else
            ShowStripPill(e);
    }

    private void OnTabStripDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        TabDropHints.HidePill();
        if (ViewModel is not { } viewModel)
            return;

        var index = TabInsertIndex(e);
        var tabs = viewModel.Tabs;

        if (e.DataTransfer.Contains(AppDrag.TabFormat))
        {
            if (AppDrag.Tab is not { } tab)
                return;

            var from = tabs.Tabs.IndexOf(tab);
            if (from < 0)
                return;

            // The tab leaves its place first, so the places after it shift down by one
            var to = index > from ? index - 1 : index;
            if (to == from)
                return;

            // The strip drops its selection while the tab moves
            var active = tabs.ActiveTab;
            tabs.Tabs.Move(from, to);
            tabs.ActiveTab = active;

            return;
        }

        if (AppDrag.Location is { } dragged)
        {
            OpenInNewTab(viewModel, dragged, index);
            return;
        }

        var device = viewModel.DragSource?.SelectedDevice;
        foreach (var folder in DraggedFolders())
        {
            OpenInNewTab(viewModel, new(device, new(folder.FullPath)), index++);
        }
    }

    private static void OpenInNewTab(MainViewModel viewModel, DraggedLocation dragged, int index)
    {
        if (dragged.Location.IsPage)
        {
            viewModel.Tabs.AddTab(index);
            viewModel.ActivePage = dragged.Location.Location;
            return;
        }

        if (dragged.Device is not { } device)
            return;

        var tab = viewModel.Tabs.AddDeviceTab(device, index: index);
        tab.OpenAt(device, ExplorerPaneViewModel.PathOf(dragged.Location));
    }
}

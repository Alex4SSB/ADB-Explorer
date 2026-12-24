using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>The shared navigation tree: devices, saved locations, drives and folders.</summary>
    public NavigationTreeViewModel Tree { get; }

    /// <summary>The shared pages list below the tree.</summary>
    public SidebarItems Sidebar { get; } = new();

    /// <summary>Where a device opened from the tree goes once it's open, instead of its drives.</summary>
    private AdbLocation? _pendingLocation;

    private NavigationTreeViewModel CreateTree()
    {
        CoreData.GetActiveTab = () => Pane;
        CoreData.TreeActions = new WindowTreeActions(this);
        Sidebar.Update(navigationEnabled: true, isExplorerPage: true, isFooterHovered: false);

        return new(() => Pane.CurrentListing);
    }

    internal void SyncTree()
    {
        // The tree is created last in the constructor; panes made before it sync once it exists
        if (Tree is null)
            return;

        Tree.SubscribeDriveLists();
        Tree.Sync();
    }

    /// <summary>Takes the location a device was opened for, if any.</summary>
    internal string? TakePendingPath()
    {
        var location = _pendingLocation;
        _pendingLocation = null;

        if (location is null)
            return null;

        return ExplorerPaneViewModel.PathOf(location);
    }

    /// <summary>Where the device about to open goes instead of its drives.</summary>
    internal void SetPendingPath(string path) => _pendingLocation = ExplorerPaneViewModel.LocationOf(path);

    /// <summary>Shows a device's drives, as its tree menu's open item does.</summary>
    public void OpenDevice(LogicalDeviceViewModel device)
    {
        ShowExplorer();
        _pendingLocation = null;
        SelectedDevice = device;
    }

    // The folder becomes the step after the page first, so leaving the page needn't list the old folder again
    private async void NavigateTo(AdbLocation location)
    {
        var pane = Pane;
        if (await pane.NavigateTo(location) && ReferenceEquals(pane, Pane))
            ShowExplorer();
    }

    private sealed class WindowTreeActions(MainViewModel owner) : NavigationTreeActions
    {
        public override bool IsDriveViewVisible => owner.Pane.IsDrivesView;

        public override bool ListingInProgress => owner.Pane.IsBusy;

        public override NodeCutState GetCutState(NavigationTreeNode node) => owner.CopyPaste.CutStateOf(node.OwnerDevice, node.Path);

        public override void RenameNode(NavigationTreeNode node, string text) => _ = owner.Pane.RenameTreeNode(node, text);

        public override void Navigate(AdbLocation location) => owner.NavigateTo(location);

        public override void SwitchTabToDevice(LogicalDeviceViewModel device, AdbLocation? location)
        {
            owner.ShowExplorer();
            owner._pendingLocation = location;
            owner.SelectedDevice = device;
        }

        public override void OpenDeviceInNewTab(LogicalDeviceViewModel device, AdbLocation? location) => owner.OpenInNewTab(device, location);
    }
}

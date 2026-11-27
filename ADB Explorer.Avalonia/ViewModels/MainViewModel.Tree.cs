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
        CoreData.GetActiveTab = () => _tab;
        CoreData.TreeActions = new WindowTreeActions(this);
        Sidebar.Update(navigationEnabled: true, isExplorerPage: true, isFooterHovered: false);

        return new(() => CurrentListing);
    }

    /// <summary>The finished listing of the folder shown, which the tree takes the current folder's subfolders from.</summary>
    private IEnumerable<IBrowserItem>? CurrentListing
        => _lister is { InProgress: false } lister && lister.CurrentPath == CurrentPath ? lister.FileList : null;

    private void SyncTree()
    {
        Tree.SubscribeDriveLists();
        Tree.Sync();
    }

    /// <summary>The tab state the tree reads: device, folder and drive.</summary>
    private void UpdateTabState(string path)
    {
        _tab.Files.Device = SelectedDevice;
        _tab.Files.Path = path;
        _tab.Files.CurrentDrive = path == DrivesLocation ? null : DrivePaths.GetCurrentDrive(path, SelectedDevice);
    }

    /// <summary>Takes the location a device was opened for, if any.</summary>
    private string? TakePendingPath()
    {
        var location = _pendingLocation;
        _pendingLocation = null;

        if (location is null)
            return null;

        return PathOf(location);
    }

    /// <summary>Shows a device's drives, as its tree menu's open item does.</summary>
    public void OpenDevice(LogicalDeviceViewModel device)
    {
        ShowExplorer();
        _pendingLocation = null;
        SelectedDevice = device;
    }

    private void NavigateTo(AdbLocation location)
    {
        ShowExplorer();

        if (location.Location is Navigation.SpecialLocation.RecycleBin)
        {
            Navigate(AdbExplorerConst.RECYCLE_PATH);
            return;
        }

        // Apps and search have no view here yet
        if (location.Location is not (Navigation.SpecialLocation.None or Navigation.SpecialLocation.DriveView))
            return;

        Navigate(PathOf(location));
    }

    private sealed class WindowTreeActions(MainViewModel owner) : NavigationTreeActions
    {
        public override bool IsDriveViewVisible => owner.IsDrivesView;

        public override bool ListingInProgress => owner.IsBusy;

        public override void Navigate(AdbLocation location) => owner.NavigateTo(location);

        public override void SwitchTabToDevice(LogicalDeviceViewModel device, AdbLocation? location)
        {
            owner.ShowExplorer();
            owner._pendingLocation = location;
            owner.SelectedDevice = device;
        }

        public override void OpenDeviceInNewTab(LogicalDeviceViewModel device, AdbLocation? location)
            => SwitchTabToDevice(device, location);
    }
}

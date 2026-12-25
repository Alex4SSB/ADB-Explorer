using System.Collections.ObjectModel;
using System.Collections.Specialized;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>
/// The window: devices, pages, the navigation tree, the details pane, the clipboard and transfers, and the
/// explorer tabs. The explorer itself is the focused <see cref="ExplorerPaneViewModel"/>.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <inheritdoc cref="ExplorerPaneViewModel.DrivesLocation"/>
    public const string DrivesLocation = ExplorerPaneViewModel.DrivesLocation;

    private readonly Devices _devices;

    internal DevicePolling Polling { get; }

    /// <summary>A folder to open on a device instead of its drives, from the command line.</summary>
    internal string? StartPath { get; }

    public ObservableCollection<LogicalDeviceViewModel> DeviceList { get; } = [];

    public DetailsColumns Columns { get; } = new();

    /// <summary>The explorer's tabs and split panes.</summary>
    public ExplorerTabs Tabs { get; }

    /// <summary>The focused pane, which the explorer area shows and the file actions apply to.</summary>
    public ExplorerPaneViewModel Pane => Tabs.EnsureFocusedPane();

    /// <summary>Shift, and only it, was held at the last mouse press: Delete from a menu or the toolbar then skips the bin.</summary>
    public bool IsShiftHeld { get; internal set; }

    private ExplorerPaneViewModel? _lastPane;

    /// <summary>Another pane got focus: the previous one (or null at start), then the new one.</summary>
    public event Action<ExplorerPaneViewModel?, ExplorerPaneViewModel>? PaneChanged;

    /// <summary>The focused pane's device.</summary>
    public LogicalDeviceViewModel? SelectedDevice
    {
        get => Pane.SelectedDevice;
        set => Pane.SelectedDevice = value;
    }

    /// <param name="startPath">A folder to open on the first device instead of its drives.</param>
    public MainViewModel(Devices devices, DevicePolling polling, AppDeviceActions actions, string? startPath = null)
    {
        _devices = devices;
        Polling = polling;
        StartPath = string.IsNullOrWhiteSpace(startPath) ? null : startPath;

        // A path to start at opens the explorer instead of the Devices page
        if (StartPath is not null)
            ActivePage = Navigation.SpecialLocation.None;

        Tabs = new(this);
        Tabs.EnsureActiveTab();
        _lastPane = Pane;
        Tabs.PropertyChanged += OnTabsPropertyChanged;

        // The tab menu's split items follow the orientation, which changes without a new split pane
        Tabs.SplitChanged += (tab, _) => tab.NotifyTabLabelChanged();

        // The shared thumbnail cache and link resolution read the device of the focused pane
        CoreData.GetActiveDevice = () => SelectedDevice;

        _devices.UIList.CollectionChanged += OnDeviceListChanged;
        _devices.PropertyChanged += OnDevicesPropertyChanged;
        Terminal.AttachToDevices(_devices);
        Polling.DrivesChanged += SyncDrives;

        // A package hides once its emulator is online and named: a property change, not a list change
        Polling.EmulatorsChanged += SyncDevicePage;
        Polling.IsTransferring = () => Queue.IsActive;
        actions.Prompts = () => Prompts;
        actions.DeviceOpenRequested += device => SelectedDevice = device;
        actions.DeviceBrowseRequested += OpenDevice;
        actions.DeviceWentOffline += device => Queue.MoveOperationsToPast(true, device);
        actions.DriveBrowseRequested += drive => Pane.NavigateToPath(drive.Path);

        Tree = CreateTree();
        SyncDevices();
        CoreData.Settings.PropertyChanged += OnDriveSettingsChanged;
        CoreData.Settings.SavedLocations.CollectionChanged += (_, _) =>
        {
            foreach (var pane in Tabs.AllInstances)
            {
                pane.RefreshSavedItems();
            }

            // Later, as a menu of the tree may have made the change
            Dispatcher.UIThread.Post(Tree.Sync);
        };

        // The starting page is the property's initial value, so its change handler hasn't run
        Polling.IsDevicesPage = IsDevicesPage;
        if (AdbLocation.PageLocations.Contains(ActivePage))
            Pane.RecordPage(ActivePage);

        UpdateSidebar();
        Pane.UpdateCrumbs();
        WireDetailsPane();
    }

    private void OnTabsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(ExplorerTabs.FocusedPane) || ReferenceEquals(_lastPane, Pane))
            return;

        var old = _lastPane;
        _lastPane = Pane;
        PaneChanged?.Invoke(old, Pane);
        OnPropertyChanged(nameof(Pane));
        OnPropertyChanged(nameof(SelectedDevice));
        Devices.SetOpenDevice(SelectedDevice);
        ShowPageOf(Pane.History.Current);
        Pane.UpdateCrumbs();
        SyncTree();
        UpdateDetailsPane();
    }

    private void OnDeviceListChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncDevices();

    private void SyncDevices()
    {
        var current = _devices.LogicalDeviceViewModels.Where(d => Devices.IsShown(d, _devices)).ToList();

        for (var i = DeviceList.Count - 1; i >= 0; i--)
        {
            if (current.Contains(DeviceList[i]))
                continue;

            DeviceList[i].PropertyChanged -= OnListedDevicePropertyChanged;
            DeviceList.RemoveAt(i);
        }

        foreach (var device in current.Where(d => !DeviceList.Contains(d)))
        {
            device.PropertyChanged += OnListedDevicePropertyChanged;
            DeviceList.Add(device);
        }

        // As the Windows app: a pane whose device came back as a new object follows it, where it was;
        // one whose device went away shows nothing until it's pointed at another
        foreach (var pane in Tabs.AllInstances.ToList())
        {
            if (pane.SelectedDevice is not { } stale || DeviceList.Contains(stale))
                continue;

            if (DeviceList.FirstOrDefault(d => d.Matches(stale.ID) && d.Status is DeviceStatus.Ok) is { } back)
                pane.OpenAt(back, pane.IsSearchMode ? ExplorerPaneViewModel.DrivesLocation : pane.CurrentPath);
            else
            {
                if (pane == Pane)
                {
                    ThumbnailStore.StopLoading();
                    ApkIconService.CancelPending();
                }

                pane.SelectedDevice = null;
            }
        }

        // A tab opened in the background that was switched to before its device was ready
        Pane.OpenDeferred();

        if (SelectedDevice is null && Pane.DeferredLocation is null)
        {
            List<LogicalDeviceViewModel> available = [.. DeviceList.Where(d => d.Status is DeviceStatus.Ok)];
            SelectedDevice = Devices.PickDeviceToOpen(available) ?? available.FirstOrDefault();
        }

        if (SelectedDevice is not null && !_autoOpenDone)
        {
            _autoOpenDone = true;

            if (CoreData.Settings.AutoOpen && ActivePage is Navigation.SpecialLocation.Devices)
                ShowExplorer();
        }

        foreach (var pane in Tabs.AllInstances.Where(p => p.SelectedDevice is null))
        {
            pane.UpdateStatus();
        }

        SyncTree();
        SyncDevicePage();
    }

    /// <summary>As the Windows app: the drive features' settings show or hide their drives at once, in every pane and the tree.</summary>
    private void OnDriveSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The Log page's item shows or goes at once, not on the drawer's next hover
        if (e.PropertyName is nameof(AppSettingsBase.EnableLog))
        {
            UpdateSidebar();
            return;
        }

        // Names drop or regain their extensions at once, as the Windows app's DisplayName
        if (e.PropertyName is nameof(AppSettingsBase.ShowHiddenItems) or nameof(AppSettingsBase.ShowExtensions))
        {
            foreach (var pane in Tabs.AllInstances)
            {
                pane.RefreshHidden();
            }

            return;
        }

        // An open Apps drive lists the system apps, or stops listing them, at once
        if (e.PropertyName is nameof(AppSettingsBase.ShowSystemPackages))
        {
            foreach (var pane in Tabs.AllInstances.Where(p => p.IsAppDrive).ToList())
            {
                pane.RefreshCommand.Execute(null);
            }

            return;
        }

        if (e.PropertyName is not (nameof(AppSettingsBase.EnableApk) or nameof(AppSettingsBase.EnableRecycle)))
            return;

        // The temp drive stays, with or without its installer count
        foreach (var temp in DeviceList.SelectMany(d => d.Drives).OfType<VirtualDriveViewModel>().Where(d => d.Type is AbstractDrive.DriveType.Temp))
        {
            temp.NotifyItemsCountText();
        }

        SyncDrives();
    }

    private void SyncDrives()
    {
        foreach (var pane in Tabs.AllInstances.ToList())
        {
            pane.SyncDrives();
        }

        SyncTree();
    }

    /// <summary>Lists a folder again in every pane it's open in, as an operation from another pane or device changed it.</summary>
    internal void ReloadFolder(LogicalDeviceViewModel device, string folder, ExplorerPaneViewModel? except = null)
    {
        foreach (var pane in Tabs.AllInstances.Where(p => p != except && p.SelectedDevice?.ID == device.ID && p.CurrentPath == folder).ToList())
        {
            pane.ReloadListing();
        }
    }

    /// <summary>Takes items that are gone out of the search results of every pane, which keep the rest.</summary>
    internal void RemoveFromSearches(LogicalDeviceViewModel device, IReadOnlySet<string> gone)
    {
        foreach (var pane in Tabs.AllInstances.Where(p => p.IsSearchMode && p.SelectedDevice?.ID == device.ID))
        {
            pane.RemoveResults(gone);
        }
    }

    /// <summary>A search result was renamed or changed: panes that show it follow.</summary>
    internal void UpdateInSearches(LogicalDeviceViewModel device, string path, Action<FileClassBase> change)
    {
        foreach (var pane in Tabs.AllInstances.Where(p => p.IsSearchMode && p.SelectedDevice?.ID == device.ID))
        {
            pane.UpdateResult(path, change);
        }
    }

    /// <summary>A pane opened another device; the focused one is the window's.</summary>
    internal void OnPaneDeviceChanged(ExplorerPaneViewModel pane)
    {
        if (!ReferenceEquals(pane, Pane))
            return;

        Devices.SetOpenDevice(pane.SelectedDevice);
        OnPropertyChanged(nameof(SelectedDevice));
    }
}

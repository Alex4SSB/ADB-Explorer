using System.Collections.ObjectModel;
using System.Collections.Specialized;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.Strings;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>The location of the drives view.</summary>
    public const string DrivesLocation = "";

    private readonly Devices _devices;

    private readonly DevicePolling _polling;

    private readonly string? _startPath;

    /// <summary>The shared tab state: this window's device and back/forward history.</summary>
    private readonly ExplorerTabState _tab = new();

    private DirectoryLister<FileClassBase>? _lister;

    private List<FileItem> _listing = [];

    public ObservableCollection<LogicalDeviceViewModel> DeviceList { get; } = [];

    public ObservableCollection<DriveViewModel> Drives { get; } = [];

    public ObservableCollection<FileItem> Items { get; } = [];

    public ObservableCollection<FileItem> SelectedItems { get; } = [];

    public ObservableCollection<Crumb> Crumbs { get; } = [];

    [ObservableProperty]
    public partial LogicalDeviceViewModel? SelectedDevice { get; set; }

    /// <summary>The folder shown, or <see cref="DrivesLocation"/> for the drives view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDrivesView))]
    [NotifyPropertyChangedFor(nameof(IsRecycleBin))]
    [NotifyCanExecuteChangedFor(nameof(GoUpCommand))]
    public partial string CurrentPath { get; set; } = DrivesLocation;

    public bool IsDrivesView => CurrentPath == DrivesLocation;

    /// <summary>The app's recycle bin, whose items show their original names and can be restored.</summary>
    public bool IsRecycleBin => CurrentPath == AdbExplorerConst.RECYCLE_PATH;

    [ObservableProperty]
    public partial string PathText { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public DetailsColumns Columns { get; } = new();

    [ObservableProperty]
    public partial SortColumn SortColumn { get; set; } = SortColumn.Name;

    [ObservableProperty]
    public partial bool SortDescending { get; set; }

    /// <param name="startPath">A folder to open on the first device instead of its drives.</param>
    public MainViewModel(Devices devices, DevicePolling polling, AppDeviceActions actions, string? startPath = null)
    {
        _devices = devices;
        _polling = polling;
        _startPath = string.IsNullOrWhiteSpace(startPath) ? null : startPath;

        // A path to start at opens the explorer instead of the Devices page
        if (_startPath is not null)
            ActivePage = Navigation.SpecialLocation.None;

        // The shared thumbnail cache and link resolution read the device this window shows
        CoreData.GetActiveDevice = () => SelectedDevice;

        _devices.UIList.CollectionChanged += OnDeviceListChanged;
        _devices.PropertyChanged += OnDevicesPropertyChanged;
        Terminal.AttachToDevices(_devices);
        _polling.DrivesChanged += SyncDrives;

        // A package hides once its emulator is online and named: a property change, not a list change
        _polling.EmulatorsChanged += SyncDevicePage;
        actions.Prompts = () => Prompts;
        actions.DeviceOpenRequested += device => SelectedDevice = device;
        actions.DeviceBrowseRequested += OpenDevice;
        actions.DriveBrowseRequested += drive => Navigate(drive.Path);
        SelectedItems.CollectionChanged += (_, _) =>
        {
            UpdateStatus();
            UpdateFileActions();
        };

        Tree = CreateTree();
        SyncDevices();
        UpdateStatus();

        // The starting page is the property's initial value, so its change handler hasn't run
        _polling.PollServices = IsDevicesPage;
        UpdateSidebar();
        UpdateCrumbs();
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

        if (SelectedDevice is not null && !DeviceList.Contains(SelectedDevice))
            SelectedDevice = null;

        SelectedDevice ??= DeviceList.FirstOrDefault(d => d.Status is DeviceStatus.Ok);

        if (SelectedDevice is not null && !_autoOpenDone)
        {
            _autoOpenDone = true;

            if (CoreData.Settings.AutoOpen && ActivePage is Navigation.SpecialLocation.Devices)
                ShowExplorer();
        }

        if (SelectedDevice is null)
            UpdateStatus();

        SyncTree();
        SyncDevicePage();
    }

    private void SyncDrives()
    {
        foreach (var drive in Drives)
        {
            drive.PropertyChanged -= OnDrivePropertyChanged;
        }

        Drives.Clear();
        if (SelectedDevice is null)
            return;

        foreach (var drive in SelectedDevice.Drives)
        {
            Drives.Add(drive);
            drive.PropertyChanged += OnDrivePropertyChanged;
        }

        if (IsDrivesView)
            UpdateStatus();
        else
            UpdateCrumbs(); // a folder opened before the drives arrived gets its drive's crumb (and restrictions) now

        SyncTree();
    }

    /// <summary>A drive's name and mount options arrive after the drive itself; the crumbs (and restrictions icon) follow them.</summary>
    private void OnDrivePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!IsDrivesView && e.PropertyName is nameof(DriveViewModel.DisplayName) or nameof(DriveViewModel.HasDriveRestrictions))
            Avalonia.Threading.Dispatcher.UIThread.Post(UpdateCrumbs);
    }

    // The friendly name loads after the device appears; the first crumb follows it
    partial void OnSelectedDeviceChanged(LogicalDeviceViewModel? oldValue, LogicalDeviceViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.PropertyChanged -= OnSelectedDevicePropertyChanged;

        if (newValue is not null)
            newValue.PropertyChanged += OnSelectedDevicePropertyChanged;

        UpdateFileActions();
    }

    partial void OnCurrentPathChanged(string value)
    {
        UpdateFileActions();
        ApplyLocationThumbSize();
    }

    private void OnSelectedDevicePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LogicalDeviceViewModel.Name) or null)
            UpdateCrumbs();
    }

    partial void OnSelectedDeviceChanged(LogicalDeviceViewModel? value)
    {
        Devices.SetOpenDevice(value);
        _tab.Device = value;
        _tab.History.Reset();
        SetLister(value);
        SyncDrives();

        if (value is null)
        {
            ShowLocation(DrivesLocation);
            return;
        }

        _ = _polling.PollDrivesAsync(value, CancellationToken.None);
        ThumbnailLoader.Preload(value, AppSettingsBase.ThumbnailMode.OnConnect);
        Navigate(TakePendingPath() ?? _startPath ?? DrivesLocation);
    }

    [RelayCommand]
    private void NavigateToPathText()
    {
        var path = PathText.Trim();
        if (path.Length > 0)
            Navigate(path);
    }

    [RelayCommand]
    private void ShowDrives() => Navigate(DrivesLocation);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack()
    {
        if (_tab.History.GoBack(SelectedDevice) is { } location)
            ShowHistoryLocation(location);
    }

    private bool CanGoBack() => _tab.History.BackAvailable;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void GoForward()
    {
        if (_tab.History.GoForward(SelectedDevice) is { } location)
            ShowHistoryLocation(location);
    }

    private bool CanGoForward() => _tab.History.ForwardAvailable;

    private void ShowHistoryLocation(AdbLocation location)
    {
        if (location.Location is Navigation.SpecialLocation.SearchMode)
            RestoreSearch(location);
        else
            ShowLocation(PathOf(location));
    }

    private static AdbLocation LocationOf(string path)
        => path == DrivesLocation ? new(Navigation.SpecialLocation.DriveView) : new(path);

    private static string PathOf(AdbLocation location)
        => location.Location is Navigation.SpecialLocation.DriveView ? DrivesLocation : location.Path;

    /// <summary>Up from a drive's root leads to the drives view.</summary>
    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void GoUp()
    {
        var parent = ParentPath(CurrentPath);
        if (parent is null || Drives.Any(d => d.Path == CurrentPath))
            parent = DrivesLocation;

        Navigate(parent);
    }

    private bool CanGoUp() => !IsDrivesView;

    [RelayCommand]
    private void Refresh()
    {
        if (IsSearchMode)
            StartSearch(SearchQueryText);
        else if (IsDrivesView)
            _ = _polling.PollDrivesAsync(SelectedDevice, CancellationToken.None);
        else
            ShowLocation(CurrentPath);
    }

    /// <summary>Sorts by a column in a given direction, as the context menu's Sort choices do.</summary>
    public void SortByColumn(SortColumn column, bool descending)
    {
        SortColumn = column;
        SortDescending = descending;
        ApplySort();
    }

    [RelayCommand]
    private void SortBy(SortColumn column)
    {
        if (SortColumn == column)
            SortDescending = !SortDescending;
        else
        {
            SortColumn = column;
            SortDescending = false;
        }

        ApplySort();
    }

    /// <summary>Opens a folder or a link to one; files have nothing to open yet.</summary>
    public void Open(FileItem? item)
    {
        if (item is { IsFolderLike: true })
            Navigate(item.FullPath);
    }

    public void OpenDrive(DriveViewModel? drive)
    {
        if (drive is not null)
            Navigate(drive.Path);
    }

    /// <summary>The tab's visited locations, newest first, named as their crumbs are; the current one is marked.</summary>
    public IEnumerable<(string Name, string Path, bool IsCurrent)> HistoryEntries()
    {
        var current = _tab.History.Current;
        foreach (var location in Enumerable.Reverse(_tab.History.PathHistory).Distinct())
        {
            if (location.Location is not (Navigation.SpecialLocation.None or Navigation.SpecialLocation.DriveView))
                continue;

            var path = PathOf(location);

            yield return (LocationName(path), path, Equals(location, current));
        }
    }

    private string LocationName(string path)
    {
        if (path == DrivesLocation)
            return SelectedDevice?.Name ?? "";

        if (Drives.FirstOrDefault(d => d.Path.TrimEnd('/') == path.TrimEnd('/')) is { } drive)
            return drive.DisplayName;

        var trimmed = path.TrimEnd('/');

        return trimmed.Length == 0 ? "/" : trimmed[(trimmed.LastIndexOf('/') + 1)..];
    }

    /// <summary>Goes to a folder (or <see cref="DrivesLocation"/>) as a new history step, as the location box does.</summary>
    public void NavigateToPath(string path) => Navigate(path);

    /// <summary>Goes to a location as a new history step.</summary>
    private void Navigate(string path)
    {
        _tab.History.Navigate(LocationOf(path), SelectedDevice);
        ShowLocation(path);
    }

    private void ShowLocation(string path)
    {
        // A refresh of the same folder keeps the box's filter
        ResetSearchOnNavigate(keepSearchText: path == CurrentPath);
        _lister?.Stop();

        CurrentPath = path;
        PathText = path;
        UpdateTabState(path);
        UpdateCrumbs();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
        Items.Clear();
        SelectedItems.Clear();

        if (path == DrivesLocation || SelectedDevice is not { } device)
        {
            UpdateStatus();
            SyncTree();
            return;
        }

        List(device, path);
        SyncTree();
    }

    /// <summary>One shared Core listing per open device; its rows are shown once it finishes, and again when link types resolve.</summary>
    private void SetLister(LogicalDeviceViewModel? device)
    {
        if (_lister is not null)
        {
            _lister.Stop();
            _lister.PropertyChanged -= OnListerPropertyChanged;
        }

        _lister = device is null ? null : new DirectoryLister<FileClassBase>(device, stat => new FileClassBase(stat));

        if (_lister is not null)
            _lister.PropertyChanged += OnListerPropertyChanged;
    }

    private void List(LogicalDeviceViewModel device, string path)
    {
        if (_lister?.Device != device)
            SetLister(device);

        IsBusy = true;
        Status = "";
        _recycleIndex = path == AdbExplorerConst.RECYCLE_PATH ? Task.Run(() => RecycleBin.ReadIndex(device.ID)) : null;
        _lister!.Navigate(path);
    }

    private void OnListerPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender != _lister || _lister is null || IsDrivesView)
            return;

        var listedPath = IsSearchMode ? SearchLocation : CurrentPath;
        if (_lister.CurrentPath != listedPath)
            return;

        // The location's access is probed after it opens; writability decides what can change here
        if (e.PropertyName == nameof(DirectoryLister<FileClassBase>.CurrentLocation))
            UpdateFileActions();

        var listingDone = e.PropertyName == nameof(DirectoryLister<FileClassBase>.InProgress) && !_lister.InProgress;
        var linksDone = e.PropertyName == nameof(DirectoryLister<FileClassBase>.IsLinkListingFinished) && _lister.IsLinkListingFinished;
        if (!listingDone && !linksDone)
            return;

        if (listingDone && !IsSearchMode && SelectedDevice is { } device && PathHelper.IsPhotoDir(_lister.FileList))
            ThumbnailLoader.Preload(device, AppSettingsBase.ThumbnailMode.OnPhotoDir);

        List<FileItem> listing = [.. _lister.FileList
            .Where(f => f.FullName is not ("." or ".."))
            .Select(FileItem.From)
            .Select(WithSearchPath)];

        if (_recycleIndex is { } index)
            _ = ShowRecycleListingAsync(listing, index, CurrentPath);
        else
            ShowListing(listing);
    }

    /// <summary>The recycle bin's index, read while the bin lists.</summary>
    private Task<IReadOnlyList<TrashIndexer>>? _recycleIndex;

    /// <summary>Hides the index files and names each item as it was before it was deleted.</summary>
    private async Task ShowRecycleListingAsync(List<FileItem> listing, Task<IReadOnlyList<TrashIndexer>> index, string path)
    {
        var indexers = await index;
        if (CurrentPath != path)
            return;

        ShowListing([.. listing
            .Where(i => !i.Name.EndsWith(AdbExplorerConst.RECYCLE_INDEX_SUFFIX, StringComparison.Ordinal))
            .Select(i => indexers.FirstOrDefault(x => x.MatchesRecycleFile(i.Name)) is { } indexer
                ? i with { Name = PathHelper.GetFullName(indexer.OriginalPath), TrashIndex = indexer }
                : i)]);
    }

    private void ShowListing(List<FileItem> listing)
    {
        IsBusy = false;
        _listing = listing;

        ApplySort();
        UpdateStatus();
        SyncTree();

        if (_pendingError is not null)
        {
            Status = _pendingError;
            _pendingError = null;
        }
    }

    /// <summary>Natural name order, as the Windows app sorts names.</summary>
    private static readonly IComparer<string> NameComparer = Comparer<string>.Create(FileNameSort.Compare);

    private void ApplySort()
    {
        var shown = _listing.Where(PassesFilter);
        IEnumerable<FileItem> sorted = SortColumn switch
        {
            SortColumn.Size => Order(shown, i => i.Size ?? -1),
            SortColumn.Modified => Order(shown, i => i.Modified ?? DateTime.MinValue),
            SortColumn.Type => Order(shown, i => i.TypeName, StringComparer.CurrentCultureIgnoreCase),
            _ => Order(shown, i => i.Name, NameComparer),
        };

        Items.Clear();
        foreach (var item in sorted)
        {
            Items.Add(item);
        }
    }

    /// <summary>Folders stay first in either direction.</summary>
    private IEnumerable<FileItem> Order<TKey>(IEnumerable<FileItem> items, Func<FileItem, TKey> key, IComparer<TKey>? comparer = null)
    {
        var folders = items.OrderByDescending(i => i.IsFolderLike);

        return SortDescending ? folders.ThenByDescending(key, comparer) : folders.ThenBy(key, comparer);
    }

    private void UpdateCrumbs()
    {
        Crumbs.Clear();

        // A page's single crumb is the page name, not the device
        if (!IsExplorerPage)
        {
            Crumbs.Add(new(ActivePageTitle, "", IsPage: true));
            return;
        }

        if (SelectedDevice is null)
            return;

        Crumbs.Add(new(SelectedDevice.Name, DrivesLocation));
        if (IsDrivesView)
            return;

        // Start from the deepest drive containing the path, shown by its name
        var drive = Drives.Where(d => IsUnder(CurrentPath, d.Path)).MaxBy(d => d.Path.Length);
        var prefix = drive?.Path.TrimEnd('/') ?? "";
        if (drive is not null)
            Crumbs.Add(new(drive.DisplayName, drive.Path));
        else
            Crumbs.Add(new("/", "/"));

        var built = prefix;
        foreach (var part in CurrentPath[prefix.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            built = $"{built}/{part}";
            Crumbs.Add(new(part, built));
        }

        // Search results end in a crumb naming the query, as the Windows app's title does
        if (IsSearchMode && _searchOrigin is not null)
            Crumbs.Add(new(AdbLocation.ForSearch(SearchQueryText, _searchOrigin).SearchTitle ?? "", "", IsPage: true));
    }

    private static bool IsUnder(string path, string root)
    {
        var trimmed = root.TrimEnd('/');

        return path == root || path == trimmed || path.StartsWith(trimmed + "/", StringComparison.Ordinal);
    }

    private static string? ParentPath(string path)
    {
        var trimmed = path.TrimEnd('/');
        if (trimmed.Length == 0)
            return null;

        var slash = trimmed.LastIndexOf('/');

        return slash <= 0 ? "/" : trimmed[..slash];
    }

    private void UpdateStatus()
    {
        if (SelectedDevice is null)
        {
            Status = DeviceList.Count == 0
                ? "No device. Connect one with USB debugging allowed."
                : "Select a device.";
            return;
        }

        if (IsDrivesView)
        {
            Status = "";
            return;
        }

        // As the Windows app's status: the count, and the selection's when there is one
        Status = SelectedItems.Count > 0
            ? $"{Plurals.ItemCount(Items.Count)}    {Plurals.ItemsSelected(SelectedItems.Count)}"
            : Plurals.ItemCount(Items.Count);
    }
}

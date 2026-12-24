using System.Collections.ObjectModel;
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

/// <summary>
/// One explorer tab or split pane: its device, location, history, listing, selection, search and view size.
/// The window (<see cref="MainViewModel"/>) shows the focused one and owns what all panes share.
/// </summary>
public sealed partial class ExplorerPaneViewModel : ExplorerPane<ExplorerPaneViewModel>
{
    /// <summary>The location of the drives view.</summary>
    public const string DrivesLocation = "";

    /// <summary>The location of the Apps drive, which lists the device's packages.</summary>
    public static readonly string AppsLocation = Navigation.StringFromLocation(Navigation.SpecialLocation.PackageDrive);

    private readonly MainViewModel _host;

    private DirectoryLister<FileClassBase>? _lister;

    private List<FileItem> _listing = [];

    public ObservableCollection<DriveViewModel> Drives { get; } = [];

    public ObservableCollection<FileItem> Items { get; } = [];

    public ObservableCollection<FileItem> SelectedItems { get; } = [];

    public ObservableCollection<Crumb> Crumbs { get; } = [];

    /// <summary>The device this pane browses.</summary>
    [ObservableProperty]
    public partial LogicalDeviceViewModel? SelectedDevice { get; set; }

    /// <summary>The folder shown, or <see cref="DrivesLocation"/> for the drives view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDrivesView))]
    [NotifyPropertyChangedFor(nameof(IsRecycleBin))]
    [NotifyPropertyChangedFor(nameof(IsAppDrive))]
    [NotifyCanExecuteChangedFor(nameof(GoUpCommand))]
    public partial string CurrentPath { get; set; } = DrivesLocation;

    public bool IsDrivesView => CurrentPath == DrivesLocation;

    /// <summary>The app's recycle bin, whose items show their original names and can be restored.</summary>
    public bool IsRecycleBin => CurrentPath == AdbExplorerConst.RECYCLE_PATH;

    /// <summary>The Apps drive: its rows are the device's packages.</summary>
    public bool IsAppDrive => CurrentPath == AppsLocation;

    [ObservableProperty]
    public partial string PathText { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>The selection's part of the status, after a separator as in the Windows app; empty with nothing selected.</summary>
    [ObservableProperty]
    public partial string SelectionStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>The drive selected in the drives view, which the details pane describes.</summary>
    [ObservableProperty]
    public partial DriveViewModel? SelectedDrive { get; set; }

    // The bin's card, selected, enables Delete as Empty recycle bin
    partial void OnSelectedDriveChanged(DriveViewModel? value) => UpdateFileActions();

    /// <summary>Column widths are the window's, shared by every pane.</summary>
    public DetailsColumns Columns => _host.Columns;

    [ObservableProperty]
    public partial SortColumn SortColumn { get; set; } = SortColumn.Name;

    [ObservableProperty]
    public partial bool SortDescending { get; set; }

    public ExplorerPaneViewModel(MainViewModel host)
        : base(new FileListBase())
    {
        _host = host;

        // A drive's icon replaces the folder icon once the drives are known
        Drives.CollectionChanged += (_, _) => OnPropertyChanged(nameof(TabIcon));
        SelectedItems.CollectionChanged += (_, _) =>
        {
            UpdateStatus();
            UpdateFileActions();
            _host.OnPaneSelectionChanged(this);
        };

        Items.CollectionChanged += (_, _) => UpdateEmptyNotice();

        UpdateStatus();
        UpdateCrumbs();
    }

    private bool IsFocused => ReferenceEquals(_host.Pane, this);

    /// <summary>The window, which owns what all panes share.</summary>
    public MainViewModel Host => _host;

    /// <summary>Whether this tab shows a second pane, for the tab menu.</summary>
    public bool HasSplit => SplitInstance is not null;

    /// <summary>Split side by side, for the tab menu's orientation and close items.</summary>
    public bool IsSideSplit => HasSplit && !IsSplitStacked;

    /// <summary>Split top and bottom.</summary>
    public bool IsStackedSplit => HasSplit && IsSplitStacked;

    public override void NotifyTabLabelChanged()
    {
        base.NotifyTabLabelChanged();
        OnPropertyChanged(nameof(TabIcon));
        OnPropertyChanged(nameof(HasSplit));
        OnPropertyChanged(nameof(IsSideSplit));
        OnPropertyChanged(nameof(IsStackedSplit));
    }

    /// <summary>Stops this pane's listing, e.g. when its tab closes.</summary>
    public void Stop()
    {
        _lister?.Stop();
        CancelSearchWork();
    }

    internal void SyncDrives()
    {
        foreach (var drive in Drives)
        {
            drive.PropertyChanged -= OnDrivePropertyChanged;
        }

        Drives.Clear();
        if (SelectedDevice is null)
            return;

        foreach (var drive in SelectedDevice.Drives.Where(d => NavigationTreeViewModel.IsDriveEnabled(d.Type)))
        {
            Drives.Add(drive);
            drive.PropertyChanged += OnDrivePropertyChanged;
        }

        if (IsDrivesView)
            UpdateStatus();
        else
            UpdateCrumbs(); // a folder opened before the drives arrived gets its drive's crumb (and restrictions) now

        NotifyTabChanged();
        SyncTree();
    }

    /// <summary>Images, and videos when video thumbnails are on: the types the device keeps thumbnails for.</summary>
    private static bool HasDeviceThumbnailType(string extension)
    {
        var mimeType = Platform.Linux.MimeIcons.System.MimeTypeOf($"file{extension}");
        if (mimeType.StartsWith("image/", StringComparison.Ordinal))
            return true;

        return CoreData.Settings.MovieThumbsEnabled && mimeType.StartsWith("video/", StringComparison.Ordinal);
    }

    /// <summary>A drive's name and mount options arrive after the drive itself; the crumbs (and restrictions icon) follow them.</summary>
    private void OnDrivePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!IsDrivesView && e.PropertyName is nameof(DriveViewModel.DisplayName) or nameof(DriveViewModel.HasDriveRestrictions))
            Avalonia.Threading.Dispatcher.UIThread.Post(UpdateCrumbs);

        // The bin's count decides whether Delete can empty it from its selected card
        if (ReferenceEquals(sender, SelectedDrive) && e.PropertyName is nameof(VirtualDriveViewModel.ItemsCount) or nameof(DriveViewModel.IsTrashEmpty))
            Avalonia.Threading.Dispatcher.UIThread.Post(UpdateFileActions);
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
        OnAppsPathChanged();
        UpdateFileActions();
        ApplyLocationThumbSize();
        NotifyColumnHeaders();
        UpdateEmptyNotice();
    }

    private void OnSelectedDevicePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LogicalDeviceViewModel.Root))
            Avalonia.Threading.Dispatcher.UIThread.Post(UpdateEmptyNotice);

        if (e.PropertyName is not (nameof(LogicalDeviceViewModel.Name) or null))
            return;

        UpdateCrumbs();
        NotifyTabChanged();
    }

    partial void OnSelectedDeviceChanged(LogicalDeviceViewModel? value)
    {
        Device = value;
        TracksAppWideCurrentDevice = false;
        KnownPackages = [];
        SetLister(value);
        SyncDrives();
        _host.OnPaneDeviceChanged(this);

        if (value is null)
        {
            ShowLocation(DrivesLocation);
            return;
        }

        _ = _host.Polling.PollDrivesAsync(value, CancellationToken.None);
        _ = LoadDeviceDetailsAsync(value);
        ThumbnailLoader.Preload(value, AppSettingsBase.ThumbnailMode.OnConnect);

        // A history step on another device opens it without recording a new step
        if (_historyStep is { } step)
        {
            _historyStep = null;
            ShowHistoryLocation(step);
            return;
        }

        Navigate(_host.TakePendingPath() ?? _host.StartPath ?? DrivesLocation);
    }

    /// <summary>A history step whose device is being selected, shown once it is.</summary>
    private AdbLocation? _historyStep;

    /// <summary>The brand name and Android version, as the Windows app reads them when a device opens.</summary>
    private async Task LoadDeviceDetailsAsync(LogicalDeviceViewModel device)
    {
        try
        {
            await device.LoadOpenDetailsAsync();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Reading the device's details failed: {e.Message}");
            return;
        }

        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            device.SetAndroidVersion();
            device.UpdateName();

            if (!ReferenceEquals(SelectedDevice, device))
                return;

            UpdateCrumbs();
            NotifyTabChanged();
        });
    }

    /// <summary>Goes where <paramref name="source"/> is, on its device, as a split or duplicated tab starts.</summary>
    public void NavigateLike(ExplorerPaneViewModel source)
    {
        // A tab that hasn't opened yet is copied by where it will
        if (source.DeferredLocation is { } deferred)
        {
            OpenAt(source.Device, PathOf(deferred));
            return;
        }

        var path = source.IsSearchMode ? source.SearchOrigin ?? DrivesLocation : source.CurrentPath;
        OpenAt(source.SelectedDevice, path);
    }

    /// <summary>
    /// A tab opened in the background opens its device once it's first switched to, as the Windows app's
    /// OpenDeferredTab: where it was opened for, or behind its page. A device that isn't ready leaves it waiting.
    /// </summary>
    internal void OpenDeferred()
    {
        if (SelectedDevice is not null || Device is not { } known
            || _host.DeviceList.FirstOrDefault(d => d.Matches(known.ID) && d.Status is DeviceStatus.Ok) is not { } device)
            return;

        if (History.Current is { IsPage: true } page)
        {
            _historyStep = page;
            SelectedDevice = device;
        }
        else if (DeferredLocation is { } location)
        {
            DeferredLocation = null;
            OpenAt(device, PathOf(location));
        }
    }

    /// <summary>Opens <paramref name="device"/> at <paramref name="path"/>, or just goes there when it's already open.</summary>
    public void OpenAt(LogicalDeviceViewModel? device, string path)
    {
        if (ReferenceEquals(SelectedDevice, device))
        {
            NavigateToPath(path);
            return;
        }

        _host.SetPendingPath(path);
        SelectedDevice = device;
    }

    [RelayCommand]
    private void NavigateToPathText()
    {
        var path = PathText.Trim();
        if (path.Length > 0)
            NavigateToPath(path);
    }

    [RelayCommand]
    private void ShowDrives() => Navigate(DrivesLocation);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack()
    {
        if (History.GoBack(SelectedDevice) is not { } location)
            return;

        // The folder come from is selected once its parent lists
        _selectAfterListing = History.TakePendingSelectionPath();
        ShowHistoryLocation(location);

        if (location.IsPage || PathOf(location) == DrivesLocation)
            _selectAfterListing = null;
    }

    private bool CanGoBack() => History.BackAvailable && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void GoForward()
    {
        if (History.GoForward(SelectedDevice) is { } location)
            ShowHistoryLocation(location);
    }

    private bool CanGoForward() => History.ForwardAvailable && !IsBusy;

    private void ShowHistoryLocation(AdbLocation location)
    {
        _host.ShowPageOf(location);
        if (location.IsPage)
        {
            OnPageStep();
            return;
        }

        // As the Windows app, one tab's history spans devices
        if (location.DeviceId is { } id && SelectedDevice?.Matches(id) is not true
            && _host.DeviceList.FirstOrDefault(d => d.Matches(id)) is { } owner)
        {
            _historyStep = location;
            SelectedDevice = owner;
            return;
        }

        if (location.Location is Navigation.SpecialLocation.SearchMode)
            RestoreSearch(location);
        else
            _ = OpenFolderAsync(PathOf(location), ShowLocation);
    }

    /// <summary>Records an app page opened from this pane as a step in its history, as the Windows app does.</summary>
    internal void RecordPage(Navigation.SpecialLocation page)
    {
        if (History.Current?.Location == page)
            return;

        History.Navigate(new AdbLocation(page), SelectedDevice);
        OnPageStep();
    }

    /// <summary>Back to the explorer from a page, by any way but history: the folder again, as a new step.</summary>
    internal void LeavePage()
    {
        // With no device yet, the one about to be opened records its own first step
        if (SelectedDevice is not null)
            Navigate(CurrentPath);
    }

    private void OnPageStep()
    {
        // A folder still being looked up doesn't open behind the page
        ForgetOpening();

        NotifyTabChanged();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
    }

    internal static AdbLocation LocationOf(string path)
        => path == DrivesLocation ? new(Navigation.SpecialLocation.DriveView) : new(path);

    internal static string PathOf(AdbLocation location) => location.Location switch
    {
        Navigation.SpecialLocation.DriveView => DrivesLocation,
        Navigation.SpecialLocation.PackageDrive => AppsLocation,
        _ => location.Path,
    };

    /// <summary>Up from a drive's root leads to the drives view.</summary>
    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void GoUp()
    {
        var parent = ParentPath(CurrentPath);
        if (parent is null || Drives.Any(d => d.Path == CurrentPath))
            parent = DrivesLocation;

        NavigateToPath(parent);
    }

    /// <summary>As the Windows app's ParentEnabled: not from search results, the recycle bin or the Apps drive.</summary>
    private bool CanGoUp() => !IsDrivesView && !IsBusy && !IsSearchMode && !IsRecycleBin && !IsAppDrive;

    /// <summary>A running search, which Refresh stops, as in the Windows app.</summary>
    private bool IsSearching => IsSearchMode && IsBusy;

    /// <summary>Refresh's tooltip: what it stops while a search runs.</summary>
    public string RefreshDescription => IsSearching
        ? ExplorerSearch.StopDescription(SearchOrigin, SearchQueryText, SelectedDevice?.ID)
        : Strings.Resources.S_MENU_REFRESH;

    public ADB_Explorer.Models.Icons.AppIcon RefreshIcon => IsSearching ? ADB_Explorer.Models.Icons.AppIcon.Dismiss : ADB_Explorer.Models.Icons.AppIcon.Refresh;

    private bool CanRefresh() => !IsBusy || IsSearchMode;

    private void NotifyNavigationChanged()
    {
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
        GoUpCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(RefreshDescription));
        OnPropertyChanged(nameof(RefreshIcon));
    }

    private Avalonia.Threading.DispatcherTimer? _unfinishedTimer;

    /// <summary>The progress line shows only for what takes a while, so quick folders don't flash it.</summary>
    private void UpdateUnfinished()
    {
        _unfinishedTimer?.Stop();
        if (!IsBusy)
        {
            IsListingUnfinished = false;
            return;
        }

        if (_unfinishedTimer is null)
        {
            _unfinishedTimer = new() { Interval = AdbExplorerConst.DIR_LIST_VISIBLE_PROGRESS_DELAY };
            _unfinishedTimer.Tick += (_, _) =>
            {
                _unfinishedTimer.Stop();
                IsListingUnfinished = IsBusy;
            };
        }

        _unfinishedTimer.Start();
    }

    /// <summary>Whether the folder is known to be empty: listed, with nothing to show.</summary>
    public bool IsEmptyNoticeVisible => !IsDrivesView && SelectedDevice is not null && !IsBusy && Items.Count == 0;

    /// <summary>The Windows app's texts; without root, one with XAML tags.</summary>
    public string EmptyNotice
    {
        get
        {
            if (SearchQueryText.Length > 0)
                return Strings.Resources.S_EMPTY_FILTER;

            if (IsAppDrive)
                return Strings.Resources.S_EMPTY_APP_DRIVE;

            return SelectedDevice?.Root is RootStatus.Enabled ? Strings.Resources.S_FOLDER_EMPTY : Strings.Resources.S_NON_ROOT_EMPTY_FOLDER;
        }
    }

    private bool _wasEmptyNoticeVisible;

    private void UpdateEmptyNotice()
    {
        var visible = IsEmptyNoticeVisible;
        if (visible)
            OnPropertyChanged(nameof(EmptyNotice));

        if (visible == _wasEmptyNoticeVisible)
            return;

        _wasEmptyNoticeVisible = visible;
        OnPropertyChanged(nameof(IsEmptyNoticeVisible));
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private void Refresh()
    {
        if (IsSearching)
        {
            _searchCts?.Cancel();
            _lister?.Stop(keepPending: true);
        }
        else if (IsSearchMode)
            StartSearch(SearchQueryText);
        else if (IsDrivesView)
            _ = _host.Polling.PollDrivesAsync(SelectedDevice, CancellationToken.None);
        else
            _ = OpenFolderAsync(CurrentPath, ShowLocation);
    }

    /// <summary>Sorts by a column in a given direction, as the context menu's Sort choices do.</summary>
    public void SortByColumn(SortColumn column, bool descending)
    {
        SortColumn = column;
        SortDescending = descending;
        ApplySort();
        RememberSort();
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
        RememberSort();
    }

    /// <summary>Opens a folder, a link to one, or an archive that can be browsed; other files have nothing to open yet.</summary>
    public void Open(FileItem? item)
    {
        // Nothing opens while a listing or search runs, as in the Windows app
        if (item is null || IsBusy)
            return;

        if (item.Package is { } package)
            OpenPathLocation(package.Path);
        else if (OpenedPath(item) is { } path)
            NavigateToPath(path);
    }

    /// <summary>Where opening the item goes: a folder, a link's target or an archive's contents; null when it doesn't open.</summary>
    public string? OpenedPath(FileItem item) => NewTabPath(item.File, searchMode: false);

    /// <summary>The location a drive, or an item's file, opens in a new tab; null when it can't.</summary>
    public string? NewTabPath(object? target) => NewTabPath(target, IsSearchLike);

    private string? NewTabPath(object? target, bool searchMode)
    {
        if (SelectedDevice is not { } device)
            return null;

        return FileActionRules.NewTabPath(target, device, IsAppDrive, ArchivePath.IsArchivePath(CurrentPath, device.ID), searchMode);
    }

    public void OpenDrive(DriveViewModel? drive)
    {
        if (drive is not null)
            NavigateToPath(drive.Path);
    }

    /// <summary>
    /// As the Windows app's history menu: the tab's other steps, oldest first, named by Core's history names,
    /// with their device's name once the history spans devices.
    /// </summary>
    public IEnumerable<(string Name, AdbLocation Location)> HistoryEntries()
    {
        var spansDevices = History.PathHistory.Select(l => l.DeviceId).OfType<string>().Distinct().Skip(1).Any();
        foreach (var location in History.PathHistory.Distinct().Where(l => !l.Equals(History.Current)))
        {
            var device = DeviceOf(location);
            var name = location.GetHistoryName(device);
            if (spansDevices && !location.IsPage && device is not null)
                name = $"{name} - {device.Name}";

            yield return (name, location);
        }
    }

    /// <summary>The connected device a history step was on; the open one for a step without a device.</summary>
    private LogicalDeviceViewModel? DeviceOf(AdbLocation location)
    {
        if (location.DeviceId is not { } id)
            return SelectedDevice;

        return _host.DeviceList.FirstOrDefault(d => d.Matches(id));
    }

    /// <summary>Goes to a step picked from the history menu, as a new step: a page, or a folder on its device.</summary>
    public void OpenHistoryEntry(AdbLocation location)
    {
        if (location.IsPage)
        {
            _host.ActivePage = location.Location;
            return;
        }

        // A new step, shown as a history step is: on its device, a search restored
        History.Navigate(location, SelectedDevice);
        ShowHistoryLocation(location);
    }

    /// <summary>Goes to a folder (or <see cref="DrivesLocation"/>) as a new history step, as the location box does.</summary>
    public void NavigateToPath(string path) => _ = OpenFolderAsync(path, Navigate);

    /// <summary>Counts what was opened, so a folder still being looked up gives way to anything opened after it.</summary>
    private int _openings;

    /// <summary>A folder is being looked up on the device before it opens.</summary>
    internal bool IsOpeningFolder { get; private set; }

    private void ForgetOpening()
    {
        _openings++;
        IsOpeningFolder = false;
    }

    /// <summary>Shows a folder once the device confirms it's there. As in the Windows app, one that can't be opened
    /// shows the device's error, and the pane stays where it is.</summary>
    /// <returns>Whether it opened.</returns>
    private async Task<bool> OpenFolderAsync(string path, Action<string> show)
    {
        var opening = ++_openings;
        if (SelectedDevice is not { } device || path == DrivesLocation || path == AppsLocation || path == AdbExplorerConst.RECYCLE_PATH)
        {
            show(path);
            return true;
        }

        IsOpeningFolder = true;
        var error = "";
        var folder = await Task.Run(() => FolderPaths.Resolve(path, device, out error));
        if (opening != _openings)
            return false;

        IsOpeningFolder = false;
        if (!ReferenceEquals(SelectedDevice, device))
            return false;

        if (folder is not null)
        {
            show(folder);
            return true;
        }

        if (Prompts is { } prompts)
            await prompts.ShowMessageAsync(Strings.Resources.S_NAV_ERR_TITLE, error.Trim());

        return false;
    }

    /// <summary>Goes to a tree node's location, as the tree's navigation does.</summary>
    /// <returns>Whether it opened.</returns>
    internal async Task<bool> NavigateTo(AdbLocation location)
    {
        if (location.Location is Navigation.SpecialLocation.RecycleBin)
        {
            Navigate(AdbExplorerConst.RECYCLE_PATH);
            return true;
        }

        // Search has no location of its own here
        if (location.Location is not (Navigation.SpecialLocation.None or Navigation.SpecialLocation.DriveView or Navigation.SpecialLocation.PackageDrive))
            return false;

        return await OpenFolderAsync(PathOf(location), Navigate);
    }

    /// <summary>Goes to a location as a new history step.</summary>
    private void Navigate(string path)
    {
        History.Navigate(LocationOf(path), SelectedDevice);
        ShowLocation(path);
    }

    /// <summary>Lists the open folder again; search results stay, as they're of many folders.</summary>
    internal void ReloadListing()
    {
        if (!IsSearchMode)
            ShowLocation(CurrentPath);
    }

    private void ShowLocation(string path)
    {
        ForgetOpening();

        // A refresh of the same folder keeps the box's filter
        ResetSearchOnNavigate(keepSearchText: path == CurrentPath);
        _lister?.Stop();

        CurrentPath = path;
        PathText = path;
        UpdateTabState(path);
        RestoreSort();
        UpdateCrumbs();
        NotifyTabChanged();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
        Items.Clear();
        SelectedItems.Clear();

        // As the Windows app's new listing, with new folder items: their sizes are counted again
        if (SelectedDevice is { } listed)
            FolderSizes.ForgetChildrenOf(listed.ID, path);

        if (path == DrivesLocation || SelectedDevice is not { } device)
        {
            UpdateStatus();
            SyncTree();
            return;
        }

        List(device, path);
        SyncTree();
    }

    /// <summary>The tab state the tree reads: device, folder and drive.</summary>
    private void UpdateTabState(string path)
    {
        Files.Device = SelectedDevice;
        Files.Path = path;
        Files.CurrentDrive = path == DrivesLocation ? null : DrivePaths.GetCurrentDrive(path, SelectedDevice);
    }

    /// <summary>The finished listing of the folder shown, which the tree takes the current folder's subfolders from.</summary>
    internal IEnumerable<IBrowserItem>? CurrentListing
        => _lister is { InProgress: false } lister && lister.CurrentPath == CurrentPath ? lister.FileList : null;

    /// <summary>The tree follows the focused pane only.</summary>
    private void SyncTree()
    {
        if (IsFocused)
            _host.SyncTree();
    }

    /// <summary>One shared Core listing per open device; its rows are shown once it finishes, and again when link types resolve.</summary>
    private void SetLister(LogicalDeviceViewModel? device)
    {
        if (_lister is not null)
        {
            _lister.Stop();
            _lister.PropertyChanged -= OnListerPropertyChanged;
        }

        _lister = device is null ? null : new PaneLister(device, () => Prompts);

        if (_lister is not null)
            _lister.PropertyChanged += OnListerPropertyChanged;
    }

    /// <summary>The shared listing, which tells the user when a folder can't be listed.</summary>
    private sealed class PaneLister(LogicalDeviceViewModel device, Func<IUserPrompts?> prompts)
        : DirectoryLister<FileClassBase>(device, stat => new FileClassBase(stat))
    {
        protected override void ShowListingError(Exception e) => Avalonia.Threading.Dispatcher.UIThread.Post(
            () => _ = prompts()?.ShowMessageAsync(Strings.Resources.S_LS_ERROR_TITLE, ListingErrorText(e)));
    }

    private void List(LogicalDeviceViewModel device, string path)
    {
        if (path == AppsLocation)
        {
            _ = ListPackagesAsync(device, path);
            return;
        }

        if (_lister?.Device != device)
            SetLister(device);

        IsBusy = true;
        Status = "";
        _recycleIndex = path == AdbExplorerConst.RECYCLE_PATH ? Task.Run(() => RecycleBin.ReadIndex(device.ID)) : null;
        _lister!.Navigate(path);
    }

    /// <summary>The listed folder's own entry, for the details pane when nothing is selected.</summary>
    internal FileClassBase? ListedLocation => IsSearchMode ? null : _lister?.CurrentLocation;

    private void OnListerPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender != _lister || _lister is null || IsDrivesView)
            return;

        var listedPath = IsSearchMode ? SearchLocation : CurrentPath;
        if (_lister.CurrentPath != listedPath)
            return;

        // The location's access is probed after it opens; writability decides what can change here
        if (e.PropertyName == nameof(DirectoryLister<FileClassBase>.CurrentLocation))
        {
            UpdateFileActions();
            _host.OnPaneLocationChanged(this);
        }

        var listingDone = e.PropertyName == nameof(DirectoryLister<FileClassBase>.InProgress) && !_lister.InProgress;
        var linksDone = e.PropertyName == nameof(DirectoryLister<FileClassBase>.IsLinkListingFinished) && _lister.IsLinkListingFinished;
        if (!listingDone && !linksDone)
            return;

        if (listingDone && !IsSearchMode && SelectedDevice is { } device && PathHelper.IsPhotoDir(_lister.FileList, HasDeviceThumbnailType))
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
            .Select(i => indexers.FirstOrDefault(x => x.MatchesRecycleFile(i.Name)) is { } indexer ? AsRecycled(i, indexer) : i)]);
    }

    private static FileItem AsRecycled(FileItem item, TrashIndexer indexer) => item with
    {
        Name = PathHelper.GetFullName(indexer.OriginalPath),
        TrashIndex = indexer,
        Kind = indexer.IsLink ? FileKind.Link : item.Kind,
    };

    private void ShowListing(List<FileItem> listing)
    {
        _listing = listing;
        ApplySort();

        // After the items: what can be done, and whether the folder is empty, follow from them
        IsBusy = false;
        UpdateStatus();
        SyncTree();

        if (_pendingError is not null)
        {
            Status = _pendingError;
            _pendingError = null;
        }

        SelectAfterListing();
        RefreshFolderFilter();
    }

    /// <summary>Natural name order, as the Windows app sorts names.</summary>
    private static readonly IComparer<string> NameComparer = Comparer<string>.Create(FileNameSort.Compare);

    /// <summary>Shows or hides the hidden items at once, as the View menu's toggle does in the Windows app.</summary>
    internal void RefreshHidden()
    {
        if (!IsDrivesView && !IsAppDrive)
            ApplySort();
    }

    /// <summary>
    /// As the Windows app's list: the Trash folder and its index files are never shown, and
    /// dot-named items only with Show hidden items on.
    /// </summary>
    private bool IsHiddenItem(FileItem item)
    {
        if (IsAppDrive)
            return false;

        FilePath path = new(item.FullPath, item.Name);

        return PathHelper.IsHiddenRecycleItem(path) || (!CoreData.Settings.ShowHiddenItems && path.IsHidden);
    }

    private void ApplySort()
    {
        var shown = _listing.Where(i => !IsHiddenItem(i) && PassesFilter(i));
        IEnumerable<FileItem> sorted = SortColumn switch
        {
            _ when IsAppDrive => SortPackages(shown),
            SortColumn.Size => Order(shown, i => i.Size ?? -1),
            SortColumn.Modified => Order(shown, i => i.Modified ?? DateTime.MinValue),
            SortColumn.Type => Order(shown, i => i.TypeName, StringComparer.CurrentCultureIgnoreCase),
            _ => Order(shown, i => i.Name, NameComparer),
        };

        UpdateCutStates(_listing);

        // The selection survives a re-sort, a hidden items change and the listing's second pass, which makes
        // new items once the links are known
        var selected = SelectedItems.Select(i => i.FullPath).ToHashSet(StringComparer.Ordinal);
        Items.Clear();
        foreach (var item in sorted)
        {
            Items.Add(item);
        }

        if (selected.Count > 0)
            SetSelection([.. Items.Where(i => selected.Contains(i.FullPath))], scrollTo: false);

        UpdateStatus();
    }

    /// <summary>The selection was set here rather than in the list, which then shows it; whether to scroll to it.</summary>
    public event Action<bool>? SelectionSet;

    private void SetSelection(IReadOnlyList<FileItem> items, bool scrollTo)
    {
        SelectedItems.Clear();
        foreach (var item in items)
        {
            SelectedItems.Add(item);
        }

        SelectionSet?.Invoke(scrollTo);
    }

    /// <summary>Folders stay first in either direction.</summary>
    private IEnumerable<FileItem> Order<TKey>(IEnumerable<FileItem> items, Func<FileItem, TKey> key, IComparer<TKey>? comparer = null)
    {
        var folders = items.OrderByDescending(i => i.IsDirectory);

        return SortDescending ? folders.ThenByDescending(key, comparer) : folders.ThenBy(key, comparer);
    }

    internal void UpdateCrumbs()
    {
        Crumbs.Clear();

        // A page's single crumb is the page name, not the device
        if (!_host.IsExplorerPage)
        {
            Crumbs.Add(new(_host.ActivePageTitle, "", IsPage: true));
            return;
        }

        // A location change can start or end the folder's search (the drives view has none)
        RefreshFolderFilter();

        if (SelectedDevice is null)
            return;

        // Search results: the device, then a crumb naming them, as the Windows app's breadcrumb
        if (IsSearchMode && SearchOrigin is { } origin)
        {
            Crumbs.Add(new(SelectedDevice.Name, DrivesLocation));
            Crumbs.Add(new(AdbLocation.ForSearch(SearchQueryText, origin).GetBreadcrumbLabel(SelectedDevice), "", IsPage: true));
            return;
        }

        if (IsFolderFilter && OwnLabelOverride is { } filterLabel)
        {
            Crumbs.Add(new(filterLabel, "", IsPage: true));
            return;
        }

        Crumbs.Add(new(SelectedDevice.Name, DrivesLocation));
        if (IsDrivesView)
            return;

        // The Windows app's split: deepest named drive, then folders and archive levels
        DisplayNames.Combine(SelectedDevice);
        var driveView = Navigation.StringFromLocation(Navigation.SpecialLocation.DriveView);
        foreach (var location in AdbLocation.SeparatePath($"{driveView}{CurrentPath}", SelectedDevice))
        {
            if (location.Location is Navigation.SpecialLocation.DriveView)
                continue;

            Crumbs.Add(new(location.GetNavigationName(SelectedDevice), location.StringFromLocation()));
        }
    }

    private static bool IsUnder(string path, string root)
    {
        var trimmed = root.TrimEnd('/');

        return path == root || path == trimmed || path.StartsWith(trimmed + "/", StringComparison.Ordinal);
    }

    internal static string? ParentPath(string path)
    {
        var trimmed = path.TrimEnd('/');
        if (trimmed.Length == 0)
            return null;

        var slash = trimmed.LastIndexOf('/');

        return slash <= 0 ? "/" : trimmed[..slash];
    }

    internal void UpdateStatus()
    {
        SelectionStatus = "";
        if (SelectedDevice is null || IsDrivesView)
        {
            Status = "";
            return;
        }

        // As the Windows app's status: the count, and the selection's with its size when there is one
        Status = Plurals.ItemCount(Items.Count);
        if (SelectedItems.Count == 0)
            return;

        SelectionStatus = Plurals.ItemsSelected(SelectedItems.Count);
        if (SelectedTotalSize() is > 0 and var size)
            SelectionStatus += $"  {size.BytesToSize(true)}";
    }

    /// <summary>As the Windows app's FileHelper.TotalSize: nothing unless every selected item is a file, not a link.</summary>
    private long SelectedTotalSize()
    {
        if (IsAppDrive || SelectedItems.Any(i => i.Type is not AbstractFile.FileType.File || i.File?.IsLink is true))
            return 0;

        return SelectedItems.Sum(i => i.Size ?? 0);
    }
}

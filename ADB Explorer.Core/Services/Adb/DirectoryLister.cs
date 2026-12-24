using static ADB_Explorer.Models.AbstractFile;
using static ADB_Explorer.Models.AdbExplorerConst;

namespace ADB_Explorer.Services;

/// <summary>
/// Lists a device folder, or search results, into <see cref="FileList"/> in batches on the UI thread,
/// then resolves link types and the folder's own access. The Windows app derives from it for its <c>FileClass</c> items.
/// </summary>
public partial class DirectoryLister<T>(LogicalDeviceViewModel device, Func<FileStat, T> createItem) : ObservableObject
    where T : FileClassBase
{
    public LogicalDeviceViewModel Device { get; } = device;

    public ObservableList<T> FileList { get; } = [];

    private string _currentPath = "";
    public string CurrentPath
    {
        get => _currentPath;
        private set => FieldHelper.TrySet(ref _currentPath, value);
    }

    private bool _inProgress;
    public bool InProgress
    {
        get => _inProgress;
        private set => SetProperty(ref _inProgress, value);
    }

    private bool _isProgressVisible = false;
    public bool IsProgressVisible
    {
        get => _isProgressVisible;
        private set => SetProperty(ref _isProgressVisible, value);
    }

    private bool _isLinkListingFinished = false;
    public bool IsLinkListingFinished
    {
        get => _isLinkListingFinished;
        private set => SetProperty(ref _isLinkListingFinished, value);
    }

    private static IUiDispatcher Dispatcher => PlatformServices.Dispatcher;

    private Task? UpdateTask { get; set; }
    private TimeSpan UpdateInterval { get; set; }
    private int MinUpdateThreshold { get; set; }
    private Task? ReadTask { get; set; } = null;
    private bool _isReadComplete;
    private CancellationTokenSource? CurrentCancellationToken { get; set; }
    private CancellationTokenSource? LinkListCancellation { get; set; }

    private ConcurrentQueue<FileStat>? _currentFileQueue;

    private bool _isSearchListing;

    /// <summary>The last listing of <see cref="CurrentPath"/> ran to the end.</summary>
    protected bool IsListingComplete { get; private set; }

    private T? _locationSource;

    [ObservableProperty]
    public partial T? CurrentLocation { get; protected set; }

    #region Hooks

    /// <summary>Gives a new listed item its final form, e.g. names adjusted for display.</summary>
    protected virtual T PrepareItem(T item) => item;

    /// <summary>The restrictions of the drive holding <paramref name="path"/>.</summary>
    protected virtual DriveRestrictions GetRestrictions(string path) => DrivePaths.GetRestrictions(path, Device);

    /// <summary>The item for the listed folder itself, from what is known so far.</summary>
    protected virtual T BuildLocation(string path, LocationInfo? info, T? source, ShellIdentity? identity, DriveRestrictions restrictions)
    {
        if (source is not null && (source.FullPath == path || source.LinkTarget == path))
            return source;

        var location = createItem(new(PathHelper.GetFullName(path), path, FileType.Folder, false, null, info?.ModifiedTime?.LocalDateTime, info?.Permissions));
        location.EffectiveAccess = ShellAccessHelper.ResolveLocationAccess(path, info, identity, restrictions);

        return location;
    }

    /// <summary>Called on the UI thread with the resolved location, before it becomes <see cref="CurrentLocation"/>.</summary>
    protected virtual void OnLocationResolved(T location, string path, bool listingComplete) { }

    /// <summary>Called on the UI thread right after a resolved location becomes <see cref="CurrentLocation"/>.</summary>
    protected virtual void OnLocationApplied() { }

    /// <summary>Called after items are added or removed once a listing has completed.</summary>
    protected virtual void OnListChangedAfterComplete(T location) { }

    /// <summary>Archive entries whose names match <paramref name="query"/>, for a search that includes archives.</summary>
    protected virtual IEnumerable<FileStat> SearchArchiveEntries(string rootPath, string query, CancellationToken cancellationToken)
        => ArchiveSearch.SearchEntries(Device.ID, rootPath, query, CoreData.Settings.SearchCaseSensitive, cancellationToken);

    /// <summary>Tells the user a folder couldn't be listed; called on a background thread.</summary>
    protected virtual void ShowListingError(Exception e) { }

    /// <summary>What that message says: the device's error, then the general one.</summary>
    protected static string ListingErrorText(Exception e)
        => string.IsNullOrEmpty(e.Message) ? Strings.Resources.S_LS_ERROR : $"{e.Message}\n\n{Strings.Resources.S_LS_ERROR}";

    #endregion

    /// <summary>Lists <paramref name="path"/> - the caller clears <see cref="ArchivePath"/>'s cache, having just used it to classify the path.</summary>
    public void Navigate(string path, T? locationSource = null)
    {
        _locationSource = locationSource;
        StartDirectoryList(path);
    }

    public void Search(string rootPath, string query, CancellationToken cancellationToken)
    {
        ArchivePath.InvalidateCache();

        _locationSource = null;

        var searchLocation = AdbLocation.StringFromLocation(Navigation.SpecialLocation.SearchMode);

        Dispatcher.Invoke(() =>
        {
            IsLinkListingFinished = false;

            LinkListCancellation?.Cancel();
            StopDirectoryList(discardPending: true);
            FileList.RemoveAll();

            _isSearchListing = true;
            InProgress = true;
            IsProgressVisible = false;
            CurrentPath = searchLocation;
            CurrentLocation = null;
        });

        CurrentCancellationToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        LinkListCancellation = new();
        _currentFileQueue = new ConcurrentQueue<FileStat>();

        var settings = CoreData.Settings;
        ReadTask = Task.Run(() =>
        {
            try
            {
                var matchedPaths = new HashSet<string>();

                foreach (var fileStat in AdbService.SearchResultsStreaming(Device.ID, rootPath, query, CurrentCancellationToken.Token, settings.SearchCaseSensitive))
                {
                    if (CurrentCancellationToken.IsCancellationRequested)
                        break;

                    matchedPaths.Add(fileStat.FullPath);
                    _currentFileQueue.Enqueue(fileStat);
                }

                if (settings.SearchContents && !CurrentCancellationToken.IsCancellationRequested)
                {
                    foreach (var fileStat in AdbService.SearchContentsStreaming(Device.ID, rootPath, query, recursive: true, CurrentCancellationToken.Token, settings.SearchCaseSensitive))
                    {
                        if (CurrentCancellationToken.IsCancellationRequested)
                            break;

                        if (matchedPaths.Add(fileStat.FullPath))
                            _currentFileQueue.Enqueue(fileStat);
                    }
                }

                // Archive filenames only - never grep inside an archive reached by an outside traversal.
                if (settings.SearchArchives && !CurrentCancellationToken.IsCancellationRequested)
                {
                    foreach (var fileStat in SearchArchiveEntries(rootPath, query, CurrentCancellationToken.Token))
                    {
                        if (CurrentCancellationToken.IsCancellationRequested)
                            break;

                        if (matchedPaths.Add(fileStat.FullPath))
                            _currentFileQueue.Enqueue(fileStat);
                    }
                }
            }
            catch (OperationCanceledException)
            { }
        }, CurrentCancellationToken.Token);

        var readTask = ReadTask;
        ReadTask.ContinueWith((t) => Dispatcher.Post(() => OnReadComplete(readTask)), CurrentCancellationToken.Token);

        Task.Delay(DIR_LIST_VISIBLE_PROGRESS_DELAY).ContinueWith(
            (t) => Dispatcher.Post(() => IsProgressVisible = InProgress),
            CurrentCancellationToken.Token);

        ScheduleUpdate();
    }

    public void RefreshLocationAccess()
    {
        if (string.IsNullOrEmpty(_currentPath))
            return;

        var path = _currentPath;
        var source = CurrentLocation;
        var token = LinkListCancellation?.Token ?? CoreData.GetDeviceToken();
        var listingComplete = IsListingComplete;

        Task.Run(() => UpdateLocationAccess(path, source, listingComplete, token), token);
    }

    public void ClearCurrentLocation() => CurrentLocation = null;

    /// <param name="keepPending">Add what was already read instead of dropping it, e.g. when a search is stopped.</param>
    public void Stop(bool keepPending = false)
    {
        LinkListCancellation?.Cancel();
        StopDirectoryList(discardPending: !keepPending);
        IsLinkListingFinished = true;
    }

    private void StartDirectoryList(string path)
    {
        T? source;
        Dispatcher.Invoke(() =>
        {
            IsLinkListingFinished = false;

            LinkListCancellation?.Cancel();
            StopDirectoryList(discardPending: true);
            FileList.RemoveAll();

            _isSearchListing = false;
            IsListingComplete = false;
            InProgress = true;
            IsProgressVisible = false;
            CurrentPath = path;

            source = _locationSource;
            _locationSource = null;

            var drivePath = ArchivePath.IsArchivePath(path, Device.ID) ? ArchivePath.GetArchivePath(path, Device.ID) : path;
            var restrictions = GetRestrictions(drivePath);
            var preliminary = BuildLocation(path, null, source, Device.ShellIdentity, restrictions);
            preliminary.Device = Device;
            CurrentLocation = preliminary;
        });

        CurrentCancellationToken = new();
        LinkListCancellation = new();
        _currentFileQueue = new ConcurrentQueue<FileStat>();

        ReadTask = Task.Run(() =>
            AdbService.ListDirectory(Device.ID, path, ref _currentFileQueue, ShowListingError, CurrentCancellationToken.Token),
            CurrentCancellationToken.Token);

        var readTask = ReadTask;
        ReadTask.ContinueWith((t) => Dispatcher.Post(() => OnReadComplete(readTask)), CurrentCancellationToken.Token);

        Task.Delay(DIR_LIST_VISIBLE_PROGRESS_DELAY).ContinueWith((t) => Dispatcher.Post(() => IsProgressVisible = InProgress), CurrentCancellationToken.Token);

        ScheduleUpdate();
    }

    /// <summary>
    /// What is still queued once the device has listed everything goes in slices between renders,
    /// so the list and the progress bar keep moving.
    /// </summary>
    /// <param name="readTask">The read that finished, ignored if a newer listing has replaced it since.</param>
    private void OnReadComplete(Task readTask)
    {
        if (readTask != ReadTask)
            return;

        _isReadComplete = true;

        if (_currentFileQueue is null || _currentFileQueue.IsEmpty)
            StopDirectoryList();
        else
            ScheduleUpdate();
    }

    private void ScheduleUpdate()
    {
        if (_isReadComplete)
        {
            var token = CurrentCancellationToken?.Token ?? CancellationToken.None;
            Dispatcher.Post(() =>
            {
                if (!token.IsCancellationRequested)
                    UpdateDirectoryList(false);
            }, UiPriority.Background);

            return;
        }

        UpdateDelays(_currentFileQueue?.Count ?? 0);

        UpdateTask = Task.Delay(UpdateInterval);
        UpdateTask.ContinueWith(
            (t) => Dispatcher.Post(() =>
            {
                // Once the read is done, the slices scheduled by OnReadComplete take over
                if (!_isReadComplete)
                    UpdateDirectoryList(!InProgress);
            }),
            CurrentCancellationToken?.Token ?? CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default);
    }

    private void UpdateDelays(int queueCount)
    {
        bool manyPendingFilesExist = queueCount >= DIR_LIST_UPDATE_THRESHOLD_MAX;
        bool isListingStarting = FileList.Count < DIR_LIST_START_COUNT;

        if (isListingStarting || manyPendingFilesExist)
        {
            UpdateInterval = DIR_LIST_UPDATE_START_INTERVAL;
            MinUpdateThreshold = DIR_LIST_UPDATE_START_THRESHOLD_MIN;
        }
        else
        {
            UpdateInterval = DIR_LIST_UPDATE_INTERVAL;
            MinUpdateThreshold = DIR_LIST_UPDATE_THRESHOLD_MIN;
        }
    }

    private void UpdateDirectoryList(bool finish)
    {
        if (_currentFileQueue is null)
            return;

        if (finish || _isReadComplete || (_currentFileQueue.Count >= MinUpdateThreshold))
        {
            // Each add costs more as the list grows, so a slice is also cut short by time
            var sliceStart = Stopwatch.GetTimestamp();
            for (int i = 0; finish || (i < DIR_LIST_UPDATE_THRESHOLD_MAX); i++)
            {
                if (!finish && Stopwatch.GetElapsedTime(sliceStart) > DIR_LIST_UPDATE_SLICE_BUDGET)
                    break;

                if (!_currentFileQueue.TryDequeue(out FileStat fileStat))
                    break;

                var item = createItem(fileStat);
                item.Device = Device;

                FileList.Add(PrepareItem(item));
            }
        }

        if (finish)
            return;

        if (_isReadComplete && _currentFileQueue.IsEmpty)
            StopDirectoryList();
        else
            ScheduleUpdate();
    }

    /// <param name="discardPending">Drop what is still queued instead of adding it, for a listing about to be cleared.</param>
    private void StopDirectoryList(bool discardPending = false)
    {
        if (ReadTask == null)
            return;

        CurrentCancellationToken?.Cancel();

        // Everything the device listed is in FileList - not so for a listing cut short
        var listingComplete = _isReadComplete && !discardPending;
        IsListingComplete = listingComplete && !_isSearchListing;
        _isReadComplete = false;

        try
        {
            ReadTask.Wait();
        }
        catch (AggregateException e) when (e.InnerException is OperationCanceledException)
        { }

        if (discardPending)
            _currentFileQueue?.Clear();

        UpdateDirectoryList(true);

        InProgress = false;
        IsProgressVisible = false;
        ReadTask = null;
        CurrentCancellationToken = null;

        if (_isSearchListing)
        {
            _isSearchListing = false;
            IsLinkListingFinished = true;
            return;
        }

        var path = _currentPath;
        var source = CurrentLocation;
        var token = LinkListCancellation?.Token ?? CancellationToken.None;

        if (_currentFileQueue is null
            || (_currentFileQueue.IsEmpty && !FileList.Any())
            || ArchivePath.IsArchivePath(path, Device.ID))
        {
            IsLinkListingFinished = true;
            Task.Run(() => UpdateLocationAccess(path, source, listingComplete, token), token);
            return;
        }

        Task.Run(async () =>
        {
            try
            {
                await Task.WhenAll(
                    ListLinksAsync(token),
                    Task.Run(() => UpdateLocationAccess(path, source, listingComplete, token), token));
            }
            catch (OperationCanceledException)
            { }
        }, token);
    }

    private void UpdateLocationAccess(string path, T? source, bool listingComplete, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return;

        var identity = Device.GetOrLoadShellIdentity();
        var drivePath = ArchivePath.IsArchivePath(path, Device.ID) ? ArchivePath.GetArchivePath(path, Device.ID) : path;
        var restrictions = GetRestrictions(drivePath);

        LocationInfo? info = null;
        if (!ArchivePath.IsArchivePath(path, Device.ID))
            info = AdbService.GetLocationInfo(Device.ID, path, cancellationToken);

        if (cancellationToken.IsCancellationRequested)
            return;

        var location = BuildLocation(path, info, source, identity, restrictions);
        location.Device = Device;

        if (!ArchivePath.IsArchivePath(path, Device.ID))
            location.IsCreationTimeResolved = true;

        Dispatcher.Invoke(() =>
        {
            if (path != _currentPath)
                return;

            if (listingComplete)
                WatchFileList();

            OnLocationResolved(location, path, listingComplete);
            CurrentLocation = location;
            OnLocationApplied();
        });
    }

    private bool _isWatchingFileList;

    private void WatchFileList()
    {
        if (_isWatchingFileList)
            return;

        _isWatchingFileList = true;
        FileList.CollectionChanged += FileList_CollectionChanged;
    }

    /// <summary>Items added or removed after a complete listing (paste, delete...).</summary>
    private void FileList_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (IsListingComplete && !InProgress && CurrentLocation is { } location)
            OnListChangedAfterComplete(location);
    }

    /// <summary>Fills in the items adbd listed without a mode, among them links it may not read.</summary>
    private void ReadUnstatedItems(CancellationToken cancellationToken)
    {
        var path = _currentPath;
        var unstated = new Dictionary<string, T>();
        foreach (var item in FileList.Where(f => f is { Type: FileType.Unknown, IsLink: false, Permissions: null }))
        {
            unstated.TryAdd(item.FullName, item);
        }

        if (unstated.Count < 1)
            return;

        foreach (var stat in AdbService.GetShellStats(Device.ID, path, unstated.Keys, cancellationToken))
        {
            if (!unstated.TryGetValue(stat.FullName, out var file))
                continue;

            Dispatcher.Invoke(() =>
            {
                file.Size = stat.Size;
                file.ModifiedTime = stat.ModifiedTime;
                file.Permissions = stat.Permissions;
                file.IsLink = stat.IsLink;
                file.Type = stat.Type;
                file.UpdateType();
            });
        }
    }

    private async Task ListLinksAsync(CancellationToken cancellationToken)
    {
        try
        {
            await AsyncHelper.WaitUntil(() => FileList.Count > 0, DIR_LIST_UPDATE_INTERVAL, TimeSpan.FromMilliseconds(20), cancellationToken);

            ReadUnstatedItems(cancellationToken);

            var items = FileList.Where(f => f.IsLink && f.Type is FileType.Unknown).ToList();
            if (items.Count < 1)
                return;

            List<(string, FileType)> result;
            try
            {
                result = [.. AdbService.GetLinkType(Device.ID, items.Select(f => f.FullPath), cancellationToken)];
            }
            catch (OperationCanceledException)
            {
                return;
            }

            for (var i = 0; i < items.Count; i++)
            {
                var file = items[i];
                var target = result[i];

                Dispatcher.Invoke(() =>
                {
                    file.LinkTarget = target.Item1;
                    file.Type = target.Item2;
                    file.UpdateType();
                });
            }
        }
        finally
        {
            Dispatcher.Post(() => IsLinkListingFinished = true);
        }
    }
}

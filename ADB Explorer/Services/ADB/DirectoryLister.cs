using static ADB_Explorer.Models.AbstractFile;
using static ADB_Explorer.Models.AdbExplorerConst;

namespace ADB_Explorer.Services;

public partial class DirectoryLister(Dispatcher dispatcher, LogicalDeviceViewModel device, Func<FileClass, FileClass>? fileManipulator = null) : ObservableObject
{
    public LogicalDeviceViewModel Device { get; } = device;
    public ObservableList<FileClass> FileList { get; } = [];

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

    private Dispatcher Dispatcher { get; } = dispatcher;
    private Task? UpdateTask { get; set; }
    private TimeSpan UpdateInterval { get; set; }
    private int MinUpdateThreshold { get; set; }
    private Task? ReadTask { get; set; } = null;
    private bool _isReadComplete;
    private CancellationTokenSource? CurrentCancellationToken { get; set; }
    private CancellationTokenSource? LinkListCancellation { get; set; }
    private Func<FileClass, FileClass>? FileManipulator { get; } = fileManipulator;

    private ConcurrentQueue<FileStat>? _currentFileQueue;

    private bool _isSearchListing;

    /// <summary>The last listing of <see cref="CurrentPath"/> ran to the end.</summary>
    private bool _isListingComplete;

    private FileClass? _locationSource;
    
    [ObservableProperty]
    public partial FileClass? CurrentLocation { get; private set; }

    /// <summary>Lists <paramref name="path"/> - the caller clears <see cref="ArchivePath"/>'s cache, having just used it to classify the path.</summary>
    public void Navigate(string path, FileClass? locationSource = null)
    {
        _locationSource = locationSource;
        StartDirectoryList(path);
    }

    public void Search(string rootPath, string query, CancellationToken cancellationToken)
    {
        ArchivePath.InvalidateCache();

        _locationSource = null;

        var searchLocation = AdbLocation.StringFromLocation(Navigation.SpecialLocation.SearchMode);

        Dispatcher.BeginInvoke(() =>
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
        }).Wait();

        CurrentCancellationToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        LinkListCancellation = new();
        _currentFileQueue = new ConcurrentQueue<FileStat>();

        ReadTask = Task.Run(() =>
        {
            try
            {
                var matchedPaths = new HashSet<string>();

                foreach (var fileStat in AdbService.SearchResultsStreaming(Device.ID, rootPath, query, CurrentCancellationToken.Token, Data.Settings.SearchCaseSensitive))
                {
                    if (CurrentCancellationToken.IsCancellationRequested)
                        break;

                    matchedPaths.Add(fileStat.FullPath);
                    _currentFileQueue.Enqueue(fileStat);
                }

                if (Data.Settings.SearchContents && !CurrentCancellationToken.IsCancellationRequested)
                {
                    foreach (var fileStat in AdbService.SearchContentsStreaming(Device.ID, rootPath, query, recursive: true, CurrentCancellationToken.Token, Data.Settings.SearchCaseSensitive))
                    {
                        if (CurrentCancellationToken.IsCancellationRequested)
                            break;

                        if (matchedPaths.Add(fileStat.FullPath))
                            _currentFileQueue.Enqueue(fileStat);
                    }
                }

                // Archive filenames only - never grep inside an archive reached by an outside traversal.
                if (Data.Settings.SearchArchives && !CurrentCancellationToken.IsCancellationRequested)
                {
                    foreach (var fileStat in ArchiveHelper.SearchArchiveEntries(Device.ID, rootPath, query, CurrentCancellationToken.Token))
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

        ReadTask.ContinueWith((t) => Dispatcher.BeginInvoke(() => OnReadComplete(t)), CurrentCancellationToken.Token);

        Task.Delay(DIR_LIST_VISIBLE_PROGRESS_DELAY).ContinueWith(
            (t) => Dispatcher.BeginInvoke(() => IsProgressVisible = InProgress),
            CurrentCancellationToken.Token);

        ScheduleUpdate();
    }

    public void RefreshLocationAccess()
    {
        if (string.IsNullOrEmpty(_currentPath))
            return;

        var path = _currentPath;
        var source = CurrentLocation;
        var token = LinkListCancellation?.Token ?? Data.DeviceCts.Token;
        var listingComplete = _isListingComplete;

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
        FileClass? source;
        Dispatcher.BeginInvoke(() =>
        {
            IsLinkListingFinished = false;

            LinkListCancellation?.Cancel();
            StopDirectoryList(discardPending: true);
            FileList.RemoveAll();

            _isSearchListing = false;
            _isListingComplete = false;
            InProgress = true;
            IsProgressVisible = false;
            CurrentPath = path;

            source = _locationSource;
            _locationSource = null;

            var drivePath = ArchivePath.IsArchivePath(path, Device.ID) ? ArchivePath.GetArchivePath(path, Device.ID) : path;
            var restrictions = DriveHelper.GetRestrictions(drivePath, Device);
            var preliminary = FileClass.BuildCurrentLocation(path, null, source, Device.ShellIdentity, restrictions, Device.ID);
            preliminary.Device = Device;
            CurrentLocation = preliminary;
        }).Wait();

        CurrentCancellationToken = new();
        LinkListCancellation = new();
        _currentFileQueue = new ConcurrentQueue<FileStat>();

        ReadTask = Task.Run(() =>
            AdbService.ListDirectory(Device.ID, path, ref _currentFileQueue, ShowListingError, CurrentCancellationToken.Token),
            CurrentCancellationToken.Token);
        ReadTask.ContinueWith((t) => Dispatcher.BeginInvoke(() => OnReadComplete(t)), CurrentCancellationToken.Token);

        Task.Delay(DIR_LIST_VISIBLE_PROGRESS_DELAY).ContinueWith((t) => Dispatcher.BeginInvoke(() => IsProgressVisible = InProgress), CurrentCancellationToken.Token);

        ScheduleUpdate();
    }

    private void ShowListingError(Exception e)
    {
        var message = e.Message;
        if (!string.IsNullOrEmpty(message))
            message += "\n\n";

        Dispatcher.Invoke(() => DialogService.ShowMessage(message + Strings.Resources.S_LS_ERROR,
                                                          Strings.Resources.S_LS_ERROR_TITLE,
                                                          DialogService.DialogIcon.Critical,
                                                          true,
                                                          copyToClipboard: true,
                                                          error: DialogError.ListDirectoryFailed));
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
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (!token.IsCancellationRequested)
                    UpdateDirectoryList(false);
            });

            return;
        }

        UpdateDelays(_currentFileQueue?.Count ?? 0);

        UpdateTask = Task.Delay(UpdateInterval);
        UpdateTask.ContinueWith(
            (t) => Dispatcher.BeginInvoke(() =>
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
                {
                    break;
                }

                FileClass item = FileClass.GenerateAndroidFile(fileStat);
                item.Device = Device;

                if (FileManipulator is not null)
                {
                    item = FileManipulator(item);
                }

                FileList.Add(item);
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
        {
           return;
        }

        CurrentCancellationToken?.Cancel();

        // Everything the device listed is in FileList - not so for a listing cut short
        var listingComplete = _isReadComplete && !discardPending;
        _isListingComplete = listingComplete && !_isSearchListing;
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

    private void UpdateLocationAccess(string path, FileClass? source, bool listingComplete, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return;

        var identity = Device.GetOrLoadShellIdentity();
        var drivePath = ArchivePath.IsArchivePath(path, Device.ID) ? ArchivePath.GetArchivePath(path, Device.ID) : path;
        var restrictions = DriveHelper.GetRestrictions(drivePath, Device);

        LocationInfo? info = null;
        if (!ArchivePath.IsArchivePath(path, Device.ID))
            info = AdbService.GetLocationInfo(Device.ID, path, cancellationToken);

        if (cancellationToken.IsCancellationRequested)
            return;

        var location = FileClass.BuildCurrentLocation(path, info, source, identity, restrictions, Device.ID);
        location.Device = Device;

        if (!ArchivePath.IsArchivePath(path, Device.ID))
            location.IsCreationTimeResolved = true;

        Dispatcher.Invoke(() =>
        {
            if (path != _currentPath)
                return;

            if (ArchivePath.IsArchivePath(path, Device.ID)
                && ArchivePath.TryParse(path, out var archivePath, out var internalPath, Device.ID))
            {
                location.EffectiveAccess = ArchiveHelper.CanModify(FileHelper.GetFullName(archivePath), Device.ID)
                    ? AccessMask.Read | AccessMask.Write
                    : AccessMask.Read;

                if (string.IsNullOrEmpty(internalPath)
                    && ArchiveListing.TryGetArchiveSummary(archivePath, out var summary))
                {
                    location.CompressedSize = summary.CompressedSize;
                    location.CompressionRatio = summary.Ratio;
                }
            }

            if (listingComplete)
            {
                WatchFileList();
                location.FolderViewModel.SetSizeFromListing(FileList);
            }

            CurrentLocation = location;
            FileActionLogic.UpdateFileActions();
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

    /// <summary>Items added or removed after a complete listing (paste, delete...) - a size taken from the listing follows them.</summary>
    private void FileList_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isListingComplete && !InProgress && CurrentLocation is { } location)
            location.FolderViewModel.SetSizeFromListing(FileList);
    }

    private async Task ListLinksAsync(CancellationToken cancellationToken)
    {
        try
        {
            await AsyncHelper.WaitUntil(() => FileList.Count > 0, DIR_LIST_UPDATE_INTERVAL, TimeSpan.FromMilliseconds(20), cancellationToken);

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
            Dispatcher.BeginInvoke(() => IsLinkListingFinished = true);
        }
    }
}

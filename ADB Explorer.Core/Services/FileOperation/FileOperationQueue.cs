namespace ADB_Explorer.Services;

/// <summary>
/// Runs operations in order: several pushes or pulls on a device at a time (up to the simultaneous operations
/// setting), one at a time for the rest. Each app adds what it does around them through the virtual hooks.
/// </summary>
public class FileOperationQueue<TOperation> : ObservableObject where TOperation : FileOperationBase
{
    #region Full properties

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    private bool _isAutoPlayStopped = false;
    public bool IsAutoPlayStopped
    {
        get => _isAutoPlayStopped;
        set
        {
            if (SetProperty(ref _isAutoPlayStopped, value))
            {
                if (_isAutoPlayStopped)
                    Stop();
                else
                    Start();
            }
        }
    }

    private double _progress = 0.0;
    public double Progress
    {
        get => _progress;
        set
        {
            if (SetProperty(ref _progress, value))
                OnPropertyChanged(nameof(AnyFailedOperations));
        }
    }

    #endregion

    #region Read only properties

    public ObservableList<TOperation> Operations { get; } = [];

    public static string[] NotifyProperties => [nameof(IsActive), nameof(AnyFailedOperations), nameof(Progress)];

    public bool HasIncompleteOperations => Operations.Any(op => op.Status
        is FileOperationBase.OperationStatus.Waiting
        or FileOperationBase.OperationStatus.InProgress);

    public int TotalCount => Operations.Count(op => !op.IsPastOp);

    public string StringProgress => $"{Operations.Count(op => op.Status is FileOperationBase.OperationStatus.Completed)} / {TotalCount}";

    public bool AnyFailedOperations => Operations.Any(op => !op.IsPastOp && op.Status is FileOperationBase.OperationStatus.Failed);

    /// <summary>A push or pull is running, for "stop polling during sync".</summary>
    public bool IsSyncing => Operations.Any(op => op.IsSyncTransfer && op.Status is FileOperationBase.OperationStatus.InProgress);

    #endregion

    private readonly Mutex _mutex = new();

    public FileOperationQueue()
    {
        Operations.CollectionChanged += Operations_CollectionChanged;
        CoreData.Settings.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName is nameof(AppSettingsBase.StopPollingOnSync))
                OnSyncingChanged();
        };
    }

    #region Hooks

    /// <summary>An operation joined the queue.</summary>
    protected virtual void OnOperationAdded(TOperation operation) { }

    /// <summary>The queue was stopped while running; <paramref name="hadPush"/> when a push was among what it canceled.</summary>
    protected virtual void OnStopped(bool hadPush) { }

    /// <summary>A sync transfer started or ended, or the "stop polling during sync" setting changed.</summary>
    protected virtual void OnSyncingChanged() { }

    /// <summary>
    /// Reads a running operation's progress (0 to 100) from one of its property changes,
    /// for the queue's overall progress. Without an override, the queue counts only finished operations.
    /// </summary>
    protected virtual bool TryGetProgress(TOperation operation, PropertyChangedEventArgs e, out double percentage)
    {
        percentage = 0;

        return false;
    }

    #endregion

    public void AddOperation(TOperation fileOp)
    {
        try
        {
            _mutex.WaitOne();

            Operations.Add(fileOp);
            OnOperationAdded(fileOp);

            Start();
        }
        finally
        {
            _mutex.ReleaseMutex();
        }
    }

    public void AddOperations(IEnumerable<TOperation> operations)
    {
        try
        {
            _mutex.WaitOne();

            var added = operations.ToList();
            Operations.AddRange(added);
            added.ForEach(OnOperationAdded);

            Start();
        }
        finally
        {
            _mutex.ReleaseMutex();
        }
    }

    public void RemoveOperation(TOperation fileOp)
    {
        try
        {
            _mutex.WaitOne();

            if (fileOp.Status is FileOperationBase.OperationStatus.InProgress)
            {
                fileOp.Cancel();
                return;
            }

            Operations.Remove(fileOp);
        }
        finally
        {
            _mutex.ReleaseMutex();
        }
    }

    public void MoveOperationsToPast(bool includeAll = false, DeviceViewModel? device = null)
    {
        try
        {
            _mutex.WaitOne();

            bool IsPast(TOperation op)
            {
                if (device is not null && op.Device.ID != device.ID && op.TargetDevice?.ID != device.ID)
                    return false;

                return includeAll || op.Status
                    is not FileOperationBase.OperationStatus.Waiting
                    and not FileOperationBase.OperationStatus.InProgress;
            }

            foreach (var op in Operations.Where(IsPast))
            {
                op.IsPastOp = true;
            }
        }
        finally
        {
            _mutex.ReleaseMutex();
        }
    }

    private void UpdateProgress()
    {
        var pending = Operations.Where(op => op.Status is FileOperationBase.OperationStatus.Waiting);
        var running = Operations.Where(op => op.Status is FileOperationBase.OperationStatus.InProgress);

        double done = TotalCount - pending.Count() - running.Count();
        double current = running.Sum(op => op.LastProgress) / 100.0;

        Progress = (done + current) / TotalCount;
    }

    public void Start()
    {
        if (TotalCount < 1 || IsAutoPlayStopped)
            return;

        if (!IsActive)
        {
            IsActive = true;
            MoveOperationsToPast();
        }

        MoveToNextOperation();

        UpdateProgress();
    }

    public void Stop()
    {
        var runningOps = Operations.Where(op => op.Status is FileOperationBase.OperationStatus.InProgress).ToList();
        var isPush = runningOps.Any(op => op.OperationName is FileOperationBase.OperationType.Push);

        foreach (var item in runningOps)
        {
            item.Cancel();
        }

        IsActive = false;
        OnStopped(isPush);
    }

    private void MoveToCompleted(TOperation op)
    {
        try
        {
            _mutex.WaitOne();

            op.PropertyChanged -= CurrentOperation_PropertyChanged;
            UpdateProgress();
        }
        finally
        {
            _mutex.ReleaseMutex();
        }
    }

    private void MoveToNextOperation()
    {
        try
        {
            _mutex.WaitOne();

            var pending = Operations.Where(op => op.Status is FileOperationBase.OperationStatus.Waiting);
            if (pending.Any())
            {
                // Group by operation type and device
                var groups = pending.GroupBy(op => op.TypeOnDevice);
                foreach (var item in groups)
                {
                    var maxOps = CoreData.Settings.MaxSimultaneousOps;
                    var inProgressCount = Operations.Count(op => op.Status
                        is FileOperationBase.OperationStatus.InProgress
                        && op.TypeOnDevice == item.Key);
                    var availableSlots = maxOps - inProgressCount;
                    if (availableSlots <= 0)
                        continue;

                    // AdvancedSharpAdbClient allows (and boosts performance with) simultaneous sync operations
                    List<TOperation> operations;
                    if (item.First().OperationName
                        is FileOperationBase.OperationType.Push
                        or FileOperationBase.OperationType.Pull)
                    {
                        operations = [.. item.Take(availableSlots)];
                    }
                    else
                    {
                        operations = [item.First()];
                    }

                    foreach (var op in operations)
                    {
                        op.PropertyChanged += CurrentOperation_PropertyChanged;
                        op.ValidatesWhenDone = CoreData.Settings.ValidateTransfers;
                        op.Start();
                    }
                }
            }
            else if (!Operations.Any(op => op.Status is FileOperationBase.OperationStatus.InProgress))
            {
                IsActive = false;
            }
        }
        finally
        {
            _mutex.ReleaseMutex();
        }
    }

    private void CheckForRescan(TOperation fileOp)
    {
        // A device to device transfer writes to its target device.
        var device = fileOp.TargetDevice ?? fileOp.Device;
        var target = fileOp.TargetFolderPath;
        if (device.AndroidVersion < AdbExplorerConst.MIN_MEDIA_SCAN_ANDROID_VER
            || Operations.Any(op =>
                op.TypeOnDevice == fileOp.TypeOnDevice
                && op.TargetFolderPath == target
                && op.Status is FileOperationBase.OperationStatus.Waiting or FileOperationBase.OperationStatus.InProgress))
        {
            return;
        }

        AdbService.ForceMediaScan(device.ID);
    }

    private void CurrentOperation_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not TOperation op)
            return;

        if (e.PropertyName is nameof(FileOperationBase.Status))
        {
            OnSyncingChanged();

            if (op.Status
                is not FileOperationBase.OperationStatus.Waiting
                and not FileOperationBase.OperationStatus.InProgress)
            {
                MoveToCompleted(op);

                if (!IsAutoPlayStopped)
                    MoveToNextOperation();

                // A device to device transfer pushes too
                var pushes = op.OperationName is FileOperationBase.OperationType.Push
                    || (op.IsSyncTransfer && op.TargetDevice is not null);

                if (pushes && CoreData.Settings.RescanOnPush)
                    Task.Run(() => CheckForRescan(op));
            }
        }

        if (op.Status is FileOperationBase.OperationStatus.InProgress && TryGetProgress(op, e, out var percentage))
        {
            op.LastProgress = percentage;
            UpdateProgress();
        }
    }

    private void Operations_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateProgress();

        if (e.Action is not NotifyCollectionChangedAction.Reset && e.NewItems is null)
            return;

        foreach (var item in Operations.Where(op => op.Status is FileOperationBase.OperationStatus.None))
        {
            item.BeginWaiting();
        }
    }
}

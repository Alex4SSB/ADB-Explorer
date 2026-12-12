namespace ADB_Explorer.Services;

/// <summary>
/// An operation the queue runs: what it does, on which device, from where to where, and how it's going.
/// Each app adds how it shows (icons, progress view-models) and what opening its locations does.
/// </summary>
public abstract class FileOperationBase : ObservableObject
{
    public enum OperationStatus
    {
        InProgress,
        Waiting,
        Completed,
        Failed,
        Canceled,
        None,
    }

    public enum OperationType
    {
        Push,
        Pull,
        Move,
        Delete,
        Recycle,
        Copy,
        Restore,
        Install,
        Update,
        Rename,
        Compress,
        Extract,
    }

    #region Notifiable Properties

    public OperationType OperationName
    {
        get;
        protected set
        {
            if (SetProperty(ref field, value))
                OnOperationNameChanged();
        }
    }

    protected virtual void OnOperationNameChanged() { }

    // Volatile so a spin-wait on the UI thread can see updates written by background pull threads
    // without going through the dispatcher (which would deadlock while it's blocked).
    private volatile OperationStatus _status = OperationStatus.None;
    public OperationStatus Status
    {
        get => _status;
        protected set
        {
            if (_status == value)
                return;

            // Recorded before the volatile write below so it's visible to any thread that observes the new Status
            if (value is OperationStatus.InProgress or OperationStatus.Waiting or OperationStatus.None)
                FinishedAt = null;
            else
                FinishedAt = DateTime.UtcNow;

            _status = value;
            CancelTokenSource = value is OperationStatus.InProgress or OperationStatus.Waiting ? new() : null;

            PlatformServices.Dispatcher.Post(() =>
            {
                LastProgress = 0;
                OnPropertyChanged(nameof(Status));
            });
        }
    }

    /// <summary>When this operation last completed, failed or was canceled; null while waiting or in progress.</summary>
    public DateTime? FinishedAt { get; private set; }

    /// <summary>Running, or finished less than <paramref name="gracePeriod"/> ago (e.g. for a "just completed" notice).</summary>
    public bool IsSnackbarVisible(TimeSpan gracePeriod) =>
        Status is OperationStatus.InProgress
        || (FinishedAt is { } finishedAt && DateTime.UtcNow - finishedAt < gracePeriod);

    private bool _isPastOp;
    public bool IsPastOp
    {
        get => _isPastOp;
        set => SetProperty(ref _isPastOp, value);
    }

    private bool _isValidated;
    public bool IsValidated
    {
        get => _isValidated;
        set => SetProperty(ref _isValidated, value);
    }

    #endregion

    #region Base Properties

    public CancellationTokenSource? CancelTokenSource;

    public LogicalDeviceViewModel Device { get; }

    /// <summary>The device receiving the files when it differs from <see cref="Device"/> (device to device transfers).</summary>
    public LogicalDeviceViewModel? TargetDevice
    {
        get;
        protected set
        {
            field = value;
            OnTargetDeviceChanged();
        }
    }

    protected virtual void OnTargetDeviceChanged() { }

    public virtual FilePath FilePath { get; }

    public virtual SyncFile TargetPath { get; protected set; } = null!;

    public AdbLocation AltSource { get; protected set; } = new(Navigation.SpecialLocation.None);

    public AdbLocation AltTarget { get; protected set; } = new(Navigation.SpecialLocation.None);

    /// <summary>How far the running operation is, 0 to 100, for the queue's overall progress.</summary>
    public double LastProgress = 0.0;

    public DateTime TimeStamp { get; }

    /// <summary>When it was added, as the Operations page's Added column shows it.</summary>
    public string Time => TabularDateFormatter.Format(TimeOnly.FromDateTime(TimeStamp), Thread.CurrentThread.CurrentCulture);

    /// <summary>Which of the Operations page's filters it falls under.</summary>
    public FileOpFilter.FilterType Filter
    {
        get
        {
            if (IsValidated) return FileOpFilter.FilterType.Validated;
            if (IsPastOp) return FileOpFilter.FilterType.Previous;

            return Status switch
            {
                OperationStatus.InProgress => FileOpFilter.FilterType.Running,
                OperationStatus.Waiting or OperationStatus.None => FileOpFilter.FilterType.Pending,
                OperationStatus.Completed => FileOpFilter.FilterType.Completed,
                OperationStatus.Failed => FileOpFilter.FilterType.Failed,
                OperationStatus.Canceled => FileOpFilter.FilterType.Canceled,
                _ => throw new NotSupportedException(),
            };
        }
    }

    #endregion

    #region Read-only Properties

    /// <summary>The type of operation and the device ID it is being performed on.</summary>
    public string TypeOnDevice => TargetDevice is null
        ? $"{OperationName}@{Device?.ID}"
        : $"{OperationName}@{Device?.ID}>{TargetDevice.ID}";

    /// <summary>The device the operation is performed on, or "source → target" for a device to device transfer.</summary>
    public string DeviceName => TargetDevice is null
        ? Device.Name
        : $"{Device.Name} → {TargetDevice.Name}";

    public ObservableList<SyncFile> Children => AndroidPath?.Children ?? [];

    /// <summary>Whether this op carries several selected items, its <see cref="FilePath"/> and <see cref="TargetPath"/> being their parent folders.</summary>
    public virtual bool IsBatch => false;

    /// <summary>The folder holding the target - the target itself for a batch.</summary>
    public string TargetFolderPath => IsBatch ? TargetPath.FullPath : TargetPath.ParentPath;

    /// <summary>Moves files over the sync protocol, so it counts for "stop polling during sync" and media rescans.</summary>
    public virtual bool IsSyncTransfer => false;

    public abstract SyncFile AndroidPath { get; }

    #endregion

    protected FileOperationBase(FilePath filePath, LogicalDeviceViewModel device)
    {
        TimeStamp = DateTime.Now;
        Device = device;
        FilePath = filePath;
    }

    public abstract void Start();

    /// <summary>
    /// Runs <paramref name="onFinished"/> once the operation completes, fails or is canceled -
    /// and once more after each retry of it.
    /// </summary>
    public void WhenFinished(Action<OperationStatus> onFinished)
    {
        var isArmed = true;

        void Handler(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is not nameof(Status))
                return;

            // Waiting again means a retry, whose end is reported too
            if (Status is OperationStatus.None or OperationStatus.Waiting or OperationStatus.InProgress)
            {
                isArmed = true;
                return;
            }

            if (!isArmed)
                return;

            isArmed = false;
            onFinished(Status);
        }

        PropertyChanged += Handler;
    }

    /// <summary>Runs <paramref name="onCompleted"/> once, if the operation completes successfully.</summary>
    public void WhenCompleted(Action onCompleted) => WhenFinished(status =>
    {
        if (status is OperationStatus.Completed)
            onCompleted();
    });

    /// <summary>Changes the operation status from None to Waiting.</summary>
    public void BeginWaiting()
    {
        if (Status is OperationStatus.None)
            Status = OperationStatus.Waiting;
    }

    public abstract void ClearChildren();

    public abstract void AddUpdates(IEnumerable<FileOpProgressInfo> newUpdates);

    public abstract void AddUpdates(params FileOpProgressInfo[] newUpdates);

    public virtual void Cancel()
    {
        if (Status != OperationStatus.InProgress)
            throw new Exception("Cannot cancel a deactivated operation!");

        CancelTokenSource!.Cancel();
    }
}

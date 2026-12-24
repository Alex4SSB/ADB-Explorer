using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Platform;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.Input;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>
/// A pull or push in the shared queue, run by the shared <see cref="SyncTransfer"/> engine,
/// or a device task such as an archive change. Its source and target are the items' parent folders.
/// </summary>
public sealed partial class TransferOperation : FileOperationBase
{
    private readonly Func<CancellationToken, SyncFile>? _createSource;

    private readonly Action<TransferOperation, CancellationToken>? _work;
    private SyncFile? _source;

    /// <param name="createSource">Lists what to transfer, off the UI thread, when the operation starts.</param>
    public TransferOperation(OperationType type, LogicalDeviceViewModel device, string title, string sourceFolder, string targetFolder, Func<CancellationToken, SyncFile> createSource)
        : base(new SyncFile(sourceFolder, FileType.Folder), device)
    {
        OperationName = type;
        Title = title;
        _createSource = createSource;

        var targetType = type is OperationType.Pull ? FilePathType.Windows : FilePathType.Android;
        TargetPath = new SyncFile(targetFolder, FileType.Folder) { PathType = targetType };
    }

    /// <summary>A device task: it runs <paramref name="work"/> off the UI thread, which fails the operation by throwing.</summary>
    public TransferOperation(OperationType type, LogicalDeviceViewModel device, string title, string sourceFolder, string targetFolder, Action<TransferOperation, CancellationToken> work)
        : base(new SyncFile(sourceFolder, FileType.Folder), device)
    {
        OperationName = type;
        Title = title;
        _work = work;
        TargetPath = new SyncFile(targetFolder, FileType.Folder) { PathType = FilePathType.Android };
    }

    public string Title { get; }

    /// <summary>A device task reports no progress while it runs, and neither does validation.</summary>
    public bool IsIndeterminate => IsValidating || (_work is not null && IsRunning);

    /// <summary>Whether to show the progress bar.</summary>
    public bool IsBusy => IsRunning || IsValidating;

    /// <summary>The device folder the items are really pushed to, when it isn't the target shown (an archive's staging folder).</summary>
    public string? TransferTarget { get; init; }

    /// <inheritdoc cref="SyncTransfer.Displaced"/>
    public IReadOnlyList<string> Displaced { get; init; } = [];

    /// <summary>Runs off the UI thread once every item was transferred; throwing fails the operation.</summary>
    public Action<CancellationToken>? AfterTransfer { get; init; }

    /// <summary>Where a file is really from, when it was extracted from an archive to be transferred.</summary>
    public Func<SyncFile, FileSpot>? OriginOf { get; init; }

    /// <summary>The archive folder that <see cref="AfterTransfer"/> puts what's in <see cref="TransferTarget"/> in.</summary>
    public FileSpot? ArchiveTarget { get; init; }

    /// <summary>Deletes what a move transferred, off the UI thread; when transfers are validated, only once all files passed.</summary>
    public Action? RemoveSource { get; init; }

    /// <summary>Runs off the UI thread when the operation ends, however it ends.</summary>
    public Action? Cleanup { get; init; }

    public double Percentage
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The time left, as the Windows app's InProgSyncProgressViewModel.RemainingTime.</summary>
    public string RemainingTime
    {
        get;
        private set => SetProperty(ref field, value);
    } = "";

    public bool HasFailed => Status is OperationStatus.Failed;

    public bool IsWaiting => Status is OperationStatus.Waiting;

    public bool IsCompleted => Status is OperationStatus.Completed;

    public bool IsFailedOrCanceled => Status is OperationStatus.Failed or OperationStatus.Canceled;

    public bool IsCanceled => Status is OperationStatus.Canceled;

    /// <summary>A finished pull or push, shown with its file count and stats, as the Windows app's CompletedSyncProgressViewModel.</summary>
    public bool IsSyncCompleted => IsCompleted && _work is null && !IsValidating && ValidationText is null;

    /// <summary>A finished device task, shown with its message, as the Windows app's CompletedShellProgressViewModel.</summary>
    public bool IsShellCompleted => IsCompleted && _work is not null && !IsValidating && ValidationText is null;

    /// <summary>The status's name, as the Windows app's FileOpProgressViewModel.Name.</summary>
    public string StatusName => FileOpFilter.GetFilterName(Filter);

    public string CompletedMessage => Strings.Resources.S_FILEOP_COMPLETED;

    /// <summary>As the Windows app's FileCountCompletedString.</summary>
    public string CompletedFilesText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "";

    /// <summary>Size, time and average rate, as the Windows app's CompletedStatsConverter.</summary>
    public string CompletedStatsText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "";

    /// <summary>Why the operation failed, for the page's Copy error.</summary>
    public string? Error
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The items left out because the user chose to skip their names taken in the target.</summary>
    public int FilesSkipped { get; set; }

    /// <summary>Whether the source folder is on the device; a push's is on this computer.</summary>
    public bool IsSourceOnDevice => OperationName is not OperationType.Push;

    /// <summary>Whether the target folder is on the device; a pull's is on this computer.</summary>
    public bool IsTargetOnDevice => OperationName is not OperationType.Pull;

    public bool IsRunning => Status is OperationStatus.InProgress or OperationStatus.Waiting;

    public override bool IsBatch => true;

    public override bool IsSyncTransfer => true;

    /// <summary>The device side of the transfer.</summary>
    public override SyncFile AndroidPath => OperationName is OperationType.Pull ? _source ?? (SyncFile)FilePath : TargetPath;

    public IRelayCommand CancelCommand => field ??= new RelayCommand(() => Cancel(), () => Status is OperationStatus.InProgress);

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName is nameof(Status) or nameof(IsValidating) or nameof(ValidationText))
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(IsIndeterminate));
            OnPropertyChanged(nameof(IsSyncCompleted));
            OnPropertyChanged(nameof(IsShellCompleted));
            OnPropertyChanged(nameof(IsValidationShown));
        }

        if (e.PropertyName is nameof(Status))
        {
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(HasFailed));
            OnPropertyChanged(nameof(IsWaiting));
            OnPropertyChanged(nameof(IsCompleted));
            OnPropertyChanged(nameof(IsFailedOrCanceled));
            OnPropertyChanged(nameof(IsCanceled));
            OnPropertyChanged(nameof(StatusName));
            CancelCommand.NotifyCanExecuteChanged();
        }
    }

    public override void Start()
    {
        if (Status is OperationStatus.InProgress)
            throw new InvalidOperationException("Cannot start an already active operation!");

        Status = OperationStatus.InProgress;
        var token = CancelTokenSource!.Token;

        if (_work is { } work)
        {
            Task.Run(() => RunWork(work, token));
            return;
        }

        Task.Run(async () =>
        {
            SyncTransferResult result;
            try
            {
                _source = _createSource!(token);
                var direction = OperationName is OperationType.Pull ? SyncDirection.Pull : SyncDirection.Push;
                var transfer = new SyncTransfer(direction, Device, _source, TransferTarget ?? TargetPath.FullPath)
                {
                    TargetDevice = TargetDevice,
                    RelativeTargets = SyncTransfer.BatchTargets(_source, item => item.FullName),
                    Displaced = Displaced,
                    Validates = ValidatesWhenDone,
                    OriginOf = OriginOf,
                    OnValidating = SetValidating,
                };
                transfer.ProgressChanged += (_, _) => PlatformServices.Dispatcher.Post(() => Update(transfer));

                result = await transfer.RunAsync(token);

                if (!result.Canceled && result.Failed == 0 && result.FirstError is null)
                {
                    try
                    {
                        AfterTransfer?.Invoke(token);
                        SetTransferred(transfer, result, token);

                        if (MayRemoveSource)
                            RemoveSource?.Invoke();
                    }
                    catch (Exception e)
                    {
                        result = result with { Failed = 1, Canceled = token.IsCancellationRequested, FirstError = e.Message };
                    }
                }
            }
            catch (Exception e)
            {
                result = new(0, 0, 0, TimeSpan.Zero, token.IsCancellationRequested, e.Message);
            }
            finally
            {
                try
                {
                    Cleanup?.Invoke();
                }
                catch (Exception)
                {
                    // Cleanup is best effort; the transfer's own result stands
                }
            }

            PlatformServices.Dispatcher.Post(() => Finish(result));
        });
    }

    private void SetTransferred(SyncTransfer transfer, SyncTransferResult result, CancellationToken token)
    {
        Validation = result.Validation;
        if (ArchiveTarget is not { } archive)
        {
            Transferred = transfer.Transferred;
            return;
        }

        var staging = TransferTarget!.Length;
        Transferred = [.. transfer.Transferred.Select(file => file with { Target = archive.Below(file.Target.Path[staging..].TrimStart('/')) })];

        // The staged files matched, but the archive was written from them since
        if (Validation is not { IsPassed: true })
            return;

        ValidateBeforeCompletion(token);
    }

    private void RunWork(Action<TransferOperation, CancellationToken> work, CancellationToken token)
    {
        SyncTransferResult result;
        try
        {
            work(this, token);
            result = new(1, 0, 0, TimeSpan.Zero, false, null);
        }
        catch (Exception e)
        {
            result = new(0, 1, 0, TimeSpan.Zero, token.IsCancellationRequested, e.Message.Trim());
        }

        PlatformServices.Dispatcher.Post(() => Finish(result));
    }

    private readonly System.Diagnostics.Stopwatch _running = new();

    private void Update(SyncTransfer transfer)
    {
        if (!_running.IsRunning)
            _running.Start();

        var total = transfer.TotalBytes;
        var done = transfer.BytesTransferred;
        Percentage = total > 0 ? Math.Min(100, done * 100.0 / total) : 0;

        var seconds = _running.Elapsed.TotalSeconds;
        double? remaining = null;
        if (done > 0 && seconds > 0 && total >= done)
            remaining = (total - done) / (done / seconds);

        int digits = 0;
        if (remaining > 60)
            digits = 1;

        RemainingTime = remaining.ToTime(useMilli: false, digits: digits);
    }

    private void Finish(SyncTransferResult result)
    {
        Percentage = 100;
        _running.Stop();

        if (result.Canceled)
        {
            Status = OperationStatus.Canceled;
        }
        else if (result.Failed > 0 || result.FirstError is not null)
        {
            Error = result.FirstError;
            Status = OperationStatus.Failed;
        }
        else
        {
            CompletedFilesText = string.Format(Strings.Resources.S_COMPLETED_FILES_NUM, result.Completed, result.Completed + FilesSkipped);
            CompletedStatsText = Stats(result);
            if (Validation is { IsEmpty: false } validation)
                Show(validation, keepsSource: _isMove || RemoveSource is not null);

            Status = OperationStatus.Completed;
        }
    }

    #region Validation

    private const int MaxListedFiles = 100;

    private IReadOnlyList<PlacedItem>? _placed;
    private ValidationHashMode _placedMode;
    private bool _isMove;
    private bool _isSourceRemoved;

    /// <summary>What validating the files gave, as the operation's status.</summary>
    public string? ValidationText
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool IsValidationShown => IsCompleted && !IsValidating && ValidationText is not null;

    public bool HasValidationFailed
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The files couldn't be compared.</summary>
    public bool IsNotValidated
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The compared files, those that differ first.</summary>
    public IReadOnlyList<ValidatedRow> ValidatedFiles
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public override bool ValidationAllowed => !_isSourceRemoved && base.ValidationAllowed;

    protected override ValidationHashMode ValidationMode => _placed is null ? base.ValidationMode : _placedMode;

    protected override IReadOnlyList<TransferredFile>? ListTransferred(CancellationToken cancellationToken)
        => _placed is null ? Transferred : TransferValidation.PlacedFiles(Device.ID, _placed, cancellationToken);

    /// <summary>For a device task: keeps what it placed, and compares it with its sources when transfers are validated.</summary>
    /// <param name="isMove">The task deletes the sources after this.</param>
    /// <returns>Whether it may delete them.</returns>
    public bool ValidatePlaced(IReadOnlyList<PlacedItem> items, bool isMove, CancellationToken token)
    {
        _placed = items;
        _isMove = isMove;
        if (items.Count > 0)
            _placedMode = TransferValidation.SharedMode(items.SelectMany(i => new[] { (Device.ID, i.Source.Family), (Device.ID, i.Target.Family) }).Distinct());

        if (ValidatesWhenDone)
            ValidateBeforeCompletion(token, CoreData.Settings.AutoRetryFailedItems, file => TransferValidation.PlaceAgain(Device.ID, file, token));

        _isSourceRemoved = isMove && MayRemoveSource;

        return MayRemoveSource;
    }

    protected override void ShowValidation(ValidationResult result) => Show(result, keepsSource: false);

    private void Show(ValidationResult result, bool keepsSource)
    {
        HasValidationFailed = result.Failed.Any();
        IsNotValidated = !result.IsPossible || result.IsEmpty;
        ValidatedFiles = [.. result.Files.OrderBy(file => file.State is ValidationState.Passed).Take(MaxListedFiles).Select(ValidatedRow.From)];
        ValidationText = result.Message(keepsSource);
        Error = HasValidationFailed ? ValidationText : null;
        IsValidated = result.IsPassed;
    }

    #endregion

    /// <summary>As the Windows app's CompletedStatsConverter, with its CompletedSyncProgressViewModel's rate.</summary>
    private static string Stats(SyncTransferResult result)
    {
        var size = UnitFormatter.BytesToSize(result.Bytes);
        double? seconds = result.Duration.TotalSeconds;
        if (seconds <= 0)
            return size;

        var time = seconds.ToTime();
        if (result.Bytes <= 0 || seconds < 1)
            return string.Format(Strings.Resources.S_FILE_TRANSFER_SIZE_TIME, size, time);

        var rate = string.Format(Strings.Resources.S_SECONDS_SHORT, $"{UnitFormatter.BytesToSize(result.Bytes / (long)seconds.Value)}/");

        return string.Format(Strings.Resources.S_FILE_PROGRESS_TRANSFER, size, time, rate);
    }

    public override void ClearChildren() => AndroidPath.Children.Clear();

    public override void AddUpdates(IEnumerable<FileOpProgressInfo> newUpdates) => AndroidPath.AddUpdates(newUpdates);

    public override void AddUpdates(params FileOpProgressInfo[] newUpdates) => AndroidPath.AddUpdates(newUpdates);
}

/// <summary>A compared file in an operation's details.</summary>
public sealed record ValidatedRow(string Name, string Path, string Status, bool IsPassed)
{
    public static ValidatedRow From(ValidatedFile file)
    {
        var path = file.File.Target.Path;
        var update = file.UpdateFor(path);

        return new(PathHelper.GetFullName(path), path,
            FileOpStatusFormatter.StatusString(update.GetType(), message: (update as FileOpErrorInfo)?.Message), file.State is ValidationState.Passed);
    }
}

/// <summary>The Avalonia app's queue: it takes a transfer's progress from its <see cref="TransferOperation.Percentage"/>.</summary>
public sealed class TransferQueue : FileOperationQueue<TransferOperation>
{
    protected override bool TryGetProgress(TransferOperation operation, System.ComponentModel.PropertyChangedEventArgs e, out double percentage)
    {
        percentage = operation.Percentage;

        return e.PropertyName is nameof(TransferOperation.Percentage);
    }
}

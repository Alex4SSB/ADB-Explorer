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

    private readonly Action<CancellationToken>? _work;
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
    public TransferOperation(OperationType type, LogicalDeviceViewModel device, string title, string sourceFolder, string targetFolder, Action<CancellationToken> work)
        : base(new SyncFile(sourceFolder, FileType.Folder), device)
    {
        OperationName = type;
        Title = title;
        _work = work;
        TargetPath = new SyncFile(targetFolder, FileType.Folder) { PathType = FilePathType.Android };
    }

    public string Title { get; }

    /// <summary>A device task reports no progress while it runs.</summary>
    public bool IsIndeterminate => _work is not null && IsRunning;

    /// <summary>The device folder the items are really pushed to, when it isn't the target shown (an archive's staging folder).</summary>
    public string? TransferTarget { get; init; }

    /// <inheritdoc cref="SyncTransfer.Displaced"/>
    public IReadOnlyList<string> Displaced { get; init; } = [];

    /// <summary>Runs off the UI thread once every item was transferred; throwing fails the operation.</summary>
    public Action<CancellationToken>? AfterTransfer { get; init; }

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
    public bool IsSyncCompleted => Status is OperationStatus.Completed && _work is null;

    /// <summary>A finished device task, shown with its message, as the Windows app's CompletedShellProgressViewModel.</summary>
    public bool IsShellCompleted => Status is OperationStatus.Completed && _work is not null;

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

        if (e.PropertyName is nameof(Status))
        {
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsIndeterminate));
            OnPropertyChanged(nameof(HasFailed));
            OnPropertyChanged(nameof(IsWaiting));
            OnPropertyChanged(nameof(IsCompleted));
            OnPropertyChanged(nameof(IsFailedOrCanceled));
            OnPropertyChanged(nameof(IsCanceled));
            OnPropertyChanged(nameof(IsSyncCompleted));
            OnPropertyChanged(nameof(IsShellCompleted));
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
                };
                transfer.ProgressChanged += (_, _) => PlatformServices.Dispatcher.Post(() => Update(transfer));

                result = await transfer.RunAsync(token);

                if (!result.Canceled && result.Failed == 0 && result.FirstError is null && AfterTransfer is { } after)
                {
                    try
                    {
                        after(token);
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

    private void RunWork(Action<CancellationToken> work, CancellationToken token)
    {
        SyncTransferResult result;
        try
        {
            work(token);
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
            Status = OperationStatus.Completed;
        }
    }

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

/// <summary>The Avalonia app's queue: it takes a transfer's progress from its <see cref="TransferOperation.Percentage"/>.</summary>
public sealed class TransferQueue : FileOperationQueue<TransferOperation>
{
    protected override bool TryGetProgress(TransferOperation operation, System.ComponentModel.PropertyChangedEventArgs e, out double percentage)
    {
        percentage = operation.Percentage;

        return e.PropertyName is nameof(TransferOperation.Percentage);
    }
}

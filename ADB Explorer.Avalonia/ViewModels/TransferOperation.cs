using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Platform;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.Input;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>
/// A pull or push in the shared queue, run by the shared <see cref="SyncTransfer"/> engine.
/// Its source and target are the items' parent folders, as the Windows app's batches are.
/// </summary>
public sealed partial class TransferOperation : FileOperationBase
{
    private readonly Func<CancellationToken, SyncFile> _createSource;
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

    public string Title { get; }

    public double Percentage
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string Detail
    {
        get;
        private set => SetProperty(ref field, value);
    } = "";

    public bool HasFailed => Status is OperationStatus.Failed;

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
            OnPropertyChanged(nameof(HasFailed));
            CancelCommand.NotifyCanExecuteChanged();
        }
    }

    public override void Start()
    {
        if (Status is OperationStatus.InProgress)
            throw new InvalidOperationException("Cannot start an already active operation!");

        Status = OperationStatus.InProgress;
        var token = CancelTokenSource!.Token;

        Task.Run(async () =>
        {
            SyncTransferResult result;
            try
            {
                _source = _createSource(token);
                var direction = OperationName is OperationType.Pull ? SyncDirection.Pull : SyncDirection.Push;
                var transfer = new SyncTransfer(direction, Device, _source, TargetPath.FullPath);
                transfer.ProgressChanged += (_, _) => PlatformServices.Dispatcher.Post(() => Update(transfer));

                result = await transfer.RunAsync(token);
            }
            catch (Exception e)
            {
                result = new(0, 0, 0, TimeSpan.Zero, token.IsCancellationRequested, e.Message);
            }

            PlatformServices.Dispatcher.Post(() => Finish(result));
        });
    }

    private void Update(SyncTransfer transfer)
    {
        var total = transfer.TotalBytes;
        Percentage = total > 0 ? Math.Min(100, transfer.BytesTransferred * 100.0 / total) : 0;
        Detail = $"{transfer.FilesCompleted}/{transfer.FilesTotal} · {transfer.BytesTransferred.BytesToSize()} / {total.BytesToSize()}";
    }

    private void Finish(SyncTransferResult result)
    {
        Percentage = 100;

        if (result.Canceled)
        {
            Detail = Strings.Resources.S_FILEOP_CANCELED;
            Status = OperationStatus.Canceled;
        }
        else if (result.Failed > 0 || result.FirstError is not null)
        {
            Detail = $"{Strings.Resources.S_FILEOP_FAILED}: {result.FirstError}";
            Status = OperationStatus.Failed;
        }
        else
        {
            Detail = $"{Strings.Resources.S_FILEOP_COMPLETED} · {result.Bytes.BytesToSize()}";
            Status = OperationStatus.Completed;
        }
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

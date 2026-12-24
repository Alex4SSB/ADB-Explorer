using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;

namespace ADB_Explorer.Services;

/// <summary>
/// Copies or moves files between two Android devices. Each file is pulled from the source device
/// and pushed to the target device at the same time, through a <see cref="SyncPipe"/>.
/// </summary>
public class FileTransferOperation : AbstractSyncFileOperation
{
    private static readonly long UiUpdateThrottleTicks = TimeSpan.FromMilliseconds(150).Ticks;

    private sealed class ByteCounter
    {
        private ulong _lastRaw;
        private long _carry;

        public long Current { get; private set; }

        // The sync protocol reports 32-bit byte counts that can wrap on large files.
        public long Update(ulong raw)
        {
            if (raw < _lastRaw)
                _carry += 1L << 32;

            _lastRaw = raw;
            Current = _carry + (long)raw;

            return Current;
        }
    }

    private sealed class FileProgress
    {
        public ByteCounter Pull { get; } = new();
        public ByteCounter Push { get; } = new();
    }

    private readonly ConcurrentDictionary<string, FileProgress> _progress = new();

    private long _lastUiUpdateTicks;
    private int _activeFiles;
    private bool _isCanceled;
    private CancellationToken _token;
    private int _autoRetries;

    public override SyncFile AndroidPath => FilePath;

    public DateTime TransferStart { get; private set; }

    /// <summary>The items a move deleted at the source, once every file made it to the target.</summary>
    public IReadOnlyList<SyncFile> RemovedSources { get; private set; } = [];

    /// <summary>Whether every file made it to the target.</summary>
    public bool IsFullyTransferred { get; private set; }

    /// <summary>Target device folder holding the files while an archive there is updated; the caller then removes a move's source.</summary>
    public string? TargetStagingRoot { get; private set; }

    public FileTransferOperation(
        SyncFile sourcePath,
        SyncFile targetPath,
        LogicalDeviceViewModel sourceDevice,
        LogicalDeviceViewModel targetDevice,
        bool isMove,
        Dispatcher dispatcher) : base(sourcePath, sourceDevice, dispatcher)
    {
        OperationName = isMove ? OperationType.Move : OperationType.Copy;
        TargetPath = targetPath;
        TargetDevice = targetDevice;
    }

    // The archive is unpacked into a staging folder that is gone by the time the operation completes
    public override bool ValidationAllowed => TargetStagingRoot is null && base.ValidationAllowed;

    public void SetArchiveTarget(string archiveDisplayPath, string stagingRoot)
    {
        TargetStagingRoot = stagingRoot;
        AltTarget = new(archiveDisplayPath);
    }

    /// <summary>One op for <paramref name="items"/> sharing a parent folder, transferred into <paramref name="targetFolder"/>.</summary>
    public static FileTransferOperation TransferBatch(
        IReadOnlyList<SyncFile> items,
        SyncFile targetFolder,
        LogicalDeviceViewModel sourceDevice,
        LogicalDeviceViewModel targetDevice,
        bool isMove,
        Dispatcher dispatcher)
    {
        var op = new FileTransferOperation(CreateBatchRoot(items), targetFolder, sourceDevice, targetDevice, isMove, dispatcher);
        op.SetBatchItems(items);

        return op;
    }

    public void RemoveSource()
    {
        // A batch's root is the parent folder, which holds more than what was transferred.
        List<SyncFile> gone = [.. TransferredItems.Select(item => item.Source)
            .Where(item => FolderTrees.IsAllTransferred(Device.ID, item, SourceFiles))];

        if (gone.Count > 0)
            ShellFileOperation.SilentDelete(Device, [.. gone.Select(item => item.FullPath)]);

        RemovedSources = gone;
    }

    public override void Start()
    {
        if (Status == OperationStatus.InProgress)
            throw new Exception("Cannot start an already active operation!");

        Status = OperationStatus.InProgress;
        StatusInfo = new InProgSyncProgressViewModel();

        _isCanceled = false;
        _autoRetries = Data.Settings.AutoRetryFailedItems;
        _activeFiles = 0;
        _progress.Clear();
        Interlocked.Exchange(ref _lastUiUpdateTicks, 0);

        var token = CancelTokenSource!.Token;
        _token = token;
        token.Register(() => _isCanceled = true);

        Task.Run(() => RunTransfer(token));
    }

    private bool _restrictedTarget;

    protected override string TargetPathOf(string sourcePath) => FilePath.IsDirectory
        ? FileHelper.ConcatPaths(TargetPath, TargetRelativePath(FileHelper.ExtractRelativePath(sourcePath, FilePath.FullPath)))
        : TargetPath.FullPath;

    private string TargetRelativePath(string relativePath) => FileHelper.DeviceTargetRelativePath(relativePath, _restrictedTarget);

    private void RunTransfer(CancellationToken token)
    {
        try
        {
            TransferStart = DateTime.Now;

            // Names the target refuses get lookalikes there, when names are substituted
            _restrictedTarget = DriveHelper.GetRestrictions(TargetPath.FullPath, TargetDevice).RestrictedNaming;

            string TargetFolder(FilePath folder)
                => FileHelper.ConcatPaths(TargetPath.FullPath, TargetRelativePath(FileHelper.ExtractRelativePath(folder.FullPath, FilePath.FullPath, false)));

            if (Displaced.Count > 0)
            {
                HashSet<string> targetFolders = [.. Files.Where(f => f.IsDirectory).Select(TargetFolder)];
                if (FilePath.IsDirectory)
                    targetFolders.Add(TargetPath.FullPath);

                if (!DeviceFileCommands.ClearOtherKinds(TargetDevice!.ID, Displaced, targetFolders.Contains, out var error))
                    throw new IOException(error.Trim());
            }

            var folders = FolderHelper.GetBottomMostFolders(Files).Select(TargetFolder);

            if (folders.Any())
                ShellFileOperation.MakeDirs(TargetDevice!, folders).GetAwaiter().GetResult();

            ParallelOptions options = new()
            {
                MaxDegreeOfParallelism = MaxThreads ?? Data.Settings.MaxSimultaneousOps,
                CancellationToken = token,
            };

            Parallel.ForEach(Files.Where(f => !f.IsDirectory).ToList(), options, TransferFile);
            token.ThrowIfCancellationRequested();

            Transferred = [.. TransferredBefore().Concat(Files.Where(f => !f.IsDirectory && IsTransferred(f)).Select(PairOf))];
            if (ValidatesWhenDone)
                ValidateTransfer(token);

            SetResult();
        }
        catch (OperationCanceledException)
        {
            Status = OperationStatus.Canceled;
            StatusInfo = new CanceledOpProgressViewModel();
        }
        catch (Exception e)
        {
            Status = OperationStatus.Failed;
            StatusInfo = new FailedOpProgressViewModel(FileOpStatusFormatter.StatusString(typeof(SyncErrorInfo), message: e.Message, total: true));
        }
        finally
        {
            ReleaseResources();
        }
    }

    private TransferredFile PairOf(SyncFile item) => new(OriginOf(item), TargetPathOf(item.FullPath), item.FullPath);

    private void ValidateTransfer(CancellationToken token)
    {
        var items = Files.Where(f => !f.IsDirectory && IsTransferred(f)).ToDictionary(PairOf);

        ValidateBeforeCompletion(token, _autoRetries, file =>
        {
            if (!items.TryGetValue(file, out var item))
                return false;

            TransferFile(item);
            token.ThrowIfCancellationRequested();
            SetValidating(true);

            return IsTransferred(item);
        });

        foreach (var file in Validation!.Failed)
        {
            if (items.TryGetValue(file.File, out var item) && IsTransferred(item))
                item.AddUpdates(file.UpdateFor(item.FullPath));
        }
    }

    private void TransferFile(SyncFile item)
    {
        for (var retriesLeft = _autoRetries; ; retriesLeft--)
        {
            var error = TryTransferFile(item);
            if (error is null)
                return;

            // A device that dropped won't take the file on a retry either
            var failedAt = Stopwatch.GetTimestamp();
            if (_isCanceled
                || retriesLeft <= 0
                || !AdbService.IsTransportOnline(Device.DeviceData, failedAt)
                || !AdbService.IsTransportOnline(TargetDevice!.DeviceData, failedAt))
            {
                item.AddUpdates(new SyncErrorInfo(item.FullPath, error.Message));
                return;
            }
        }
    }

    /// <returns>Why the file failed, or null once it made it to the target.</returns>
    private Exception? TryTransferFile(SyncFile item)
    {
        // A retry starts the file over
        var progress = new FileProgress();
        _progress[item.FullPath] = progress;

        var targetPath = TargetPathOf(item.FullPath);

        Interlocked.Increment(ref _activeFiles);
        Log($"pull {item.FullPath} ({Device.Name}) -> push {targetPath} ({TargetDevice!.Name})");

        var error = DevicePipe.CopyFile(Device, item.FullPath, TargetDevice, targetPath, item.Size, item.DateModified,
            (isPull, args) => ReportProgress(item, progress, isPull, args), _token);

        Interlocked.Decrement(ref _activeFiles);
        if (error is null)
            item.AddUpdates(new AdbSyncProgressInfo(item.FullPath, null, 100, item.Size));

        return error;
    }

    private void ReportProgress(SyncFile item, FileProgress progress, bool isPull, SyncProgressChangedEventArgs args)
    {
        var counter = isPull ? progress.Pull : progress.Push;
        var previous = counter.Current;
        var delta = counter.Update(args.ReceivedBytesSize) - previous;

        if (delta > 0)
        {
            if (isPull)
                SyncTransferTracker.AddPullBytes(delta);
            else
                SyncTransferTracker.AddPushBytes(delta);
        }

        if (isPull && item.Size is null && args.TotalBytesToReceive > 0)
            item.Size = (long)args.TotalBytesToReceive;

        // The last chunk of a phase is always shown, or the progress stops short of where the phase ended.
        var isPhaseDone = args.TotalBytesToReceive > 0 && args.ReceivedBytesSize >= args.TotalBytesToReceive;
        var nowTicks = DateTime.UtcNow.Ticks;
        if (!isPhaseDone && nowTicks - Interlocked.Read(ref _lastUiUpdateTicks) < UiUpdateThrottleTicks)
            return;

        Interlocked.Exchange(ref _lastUiUpdateTicks, nowTicks);

        // The pull and the push of a file report at the same time, and its updates list isn't thread safe
        lock (progress)
            UpdateProgress(item);
    }

    // Both phases count toward progress, so the byte total is twice the size of the files.
    private void UpdateProgress(SyncFile current)
    {
        var totalBytes = Files.Sum(f => f.Size ?? 0) * 2;
        var transferred = _progress.Values.Sum(p => p.Pull.Current + p.Push.Current);

        double? totalPercentage = null;
        if (totalBytes > 0)
            totalPercentage = Math.Min(100, transferred * 100.0 / totalBytes);

        if (_progress.TryGetValue(current.FullPath, out var fileProgress) && current.Size is > 0)
        {
            var filePercentage = Math.Min(100, (fileProgress.Pull.Current + fileProgress.Push.Current) * 100.0 / (current.Size.Value * 2));
            current.AddUpdates(new AdbSyncProgressInfo(current.FullPath, null, filePercentage, fileProgress.Pull.Current + fileProgress.Push.Current));
        }

        var currentName = current.FullPath;
        if (_activeFiles > 1)
            currentName = Strings.Plurals.Files(_activeFiles);

        AdbSyncProgressInfo info = new(currentName, totalPercentage, null, transferred);
        StatusInfo = new InProgSyncProgressViewModel(info, TransferStart, totalBytes, transferred);
    }

    private void SetResult()
    {
        var files = Files.Where(f => !f.IsDirectory).ToList();
        var filesCount = files.Count;
        var completed = files.Count(IsTransferred);

        // Nothing but (empty) folders, which were already created on the target.
        if (filesCount == 0)
        {
            filesCount = 1;
            completed = 1;
        }

        // A retry whose files all failed again still has what the runs before it completed
        if (completed == 0 && !HasCompletedBefore)
        {
            var message = files.Select(f => f.LastUpdate).OfType<SyncErrorInfo>().LastOrDefault()?.Message ?? "";

            Status = OperationStatus.Failed;
            StatusInfo = new FailedOpProgressViewModel(FileOpStatusFormatter.StatusString(typeof(SyncErrorInfo), message: message, total: true));

            return;
        }

        // The source is only removed when every file made it across, and matched when transfers are validated.
        var skipped = filesCount - completed;
        IsFullyTransferred = skipped == 0;
        if (OperationName is OperationType.Move && IsFullyTransferred && MayRemoveSource && TargetStagingRoot is null)
            RemoveSource();

        var totalSeconds = Math.Max(0, (DateTime.Now - TransferStart).TotalSeconds);
        var (completedTotal, bytesTotal) = RecordRunResult(completed, Files.Sum(f => f.Size ?? 0));
        AdbSyncStatsInfo stats = new(FilePath.FullPath, bytesTotal, totalSeconds, completedTotal, skipped);

        Status = OperationStatus.Completed;
        StatusInfo = CompletedStatus(new CompletedSyncProgressViewModel(stats), IsFullyTransferred);
    }

    private void ReleaseResources()
    {
        KeepFailedFiles();


        // Only the files that failed are kept, so the details view can show why.
        var faulty = Files.Where(f => !f.IsDirectory && f.LastUpdate is SyncErrorInfo)
                          .Take(20)
                          .Select(f => (File: f, Update: f.LastUpdate))
                          .ToList();

        FilePath.ClearAll();

        foreach (var (file, update) in faulty)
        {
            file.ProgressUpdates.Add(update);
        }

        if (FilePath.IsDirectory)
            FilePath.Children.AddRange(faulty.Select(f => f.File));

        ListFailedValidation();
        CleanupArchiveStaging();
    }

    private static void Log(string message)
    {
        if (Data.Settings.EnableLog && !Data.IsLogPaused)
            Data.CommandLog.Add(new($"@AdvancedSharpAdbClient: {message}"));
    }

    public override void ClearChildren()
        => FilePath.ClearAll();

    public override void AddUpdates(IEnumerable<FileOpProgressInfo> newUpdates)
        => FilePath.AddUpdates(newUpdates);

    public override void AddUpdates(params FileOpProgressInfo[] newUpdates)
        => FilePath.AddUpdates(newUpdates);
}

using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

public enum SyncDirection
{
    Push,
    Pull,
}

/// <summary>What a <see cref="SyncTransfer"/> ended with.</summary>
public readonly record struct SyncTransferResult(int Completed, int Failed, long Bytes, TimeSpan Duration, bool Canceled, string? FirstError);

/// <summary>
/// Moves a <see cref="SyncFile"/> tree between this computer and a device over the adb sync protocol:
/// a connection per file, several at a time on each lane (USB and Wi-Fi at once when both are up),
/// smallest files on one lane and largest on the other. A file whose lane drops moves to the other one.
/// </summary>
public sealed class SyncTransfer
{
    private static readonly long ProgressThrottleTicks = TimeSpan.FromMilliseconds(150).Ticks;

    private static readonly TimeSpan LaneRetryDelay = TimeSpan.FromMilliseconds(200);

    public SyncDirection Direction { get; }

    public LogicalDeviceViewModel Device { get; }

    public SyncFile Source { get; }

    /// <summary>Where <see cref="Source"/> itself lands: a local path for a pull, a device path for a push.</summary>
    public string TargetPath { get; }

    public int MaxThreads { get; init; } = CoreData.Settings.MaxSimultaneousOps;

    public int AutoRetries { get; init; } = CoreData.Settings.AutoRetryFailedItems;

    public bool UseSyncV2 { get; init; }

    #region Hooks

    /// <summary>The lanes to sync over; by default <see cref="SyncLane.ForDevice"/>. Each is released when the transfer ends.</summary>
    public Func<List<SyncLane>>? Lanes { get; init; }

    /// <summary>Maps a pulled item's path under the source to its path under the target (e.g. for names a local file system refuses).</summary>
    public Func<string, string>? MapPulledRelativePath { get; init; }

    /// <summary>Creates the device folders a push lands in; by default a <c>mkdir -p</c>.</summary>
    public Func<IEnumerable<string>, Task>? MakeDeviceFolders { get; init; }

    /// <summary>Finds a device file's size before pulling it, without sync v2 (which reports it); returns the size found.</summary>
    public Func<SyncFile, long?>? ResolvePullSize { get; init; }

    /// <summary>
    /// Takes over a file's progress (its own updates and counters) from the transfer, returning the bytes done since
    /// its last report. Without it, the transfer updates the file and its own counters.
    /// </summary>
    public Func<SyncFile, SyncProgressChangedEventArgs, long>? FileProgress { get; init; }

    /// <summary>A file failed and starts over (a retry, or its last attempt failed); what <see cref="FileProgress"/> counted for it is void.</summary>
    public Action<SyncFile>? FileReset { get; init; }

    #endregion

    public long TotalBytes => Interlocked.Read(ref _totalBytes);

    public long BytesTransferred => Interlocked.Read(ref _bytesTransferred);

    public int FilesTotal { get; private set; }

    public int FilesCompleted => _completed;

    public int FilesFailed => _failed;

    /// <summary>The file whose progress came last.</summary>
    public string? CurrentFile { get; private set; }

    /// <summary>Raised on a worker thread, at most every 150 ms, and once at the end.</summary>
    public event EventHandler? ProgressChanged;

    private long _totalBytes;
    private long _bytesTransferred;
    private long _lastProgressTicks;
    private int _completed;
    private int _failed;
    private bool _isCanceled;

    public SyncTransfer(SyncDirection direction, LogicalDeviceViewModel device, SyncFile source, string targetPath)
    {
        Direction = direction;
        Device = device;
        Source = source;
        TargetPath = targetPath;
        UseSyncV2 = device.SupportsSyncV2;
    }

    /// <summary>Runs the transfer. A failed file is reported on it and counted; anything else that fails throws.</summary>
    public async Task<SyncTransferResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var started = DateTime.UtcNow;
        List<SyncFile> all = [Source, .. Source.AllChildren()];
        var files = all.Where(f => !f.IsDirectory).ToList();

        FilesTotal = files.Count;
        Interlocked.Exchange(ref _totalBytes, files.Sum(f => f.Size ?? 0));

        using var registration = cancellationToken.Register(() => _isCanceled = true);
        string? firstError = null;

        await CreateFolders(all);

        var threads = Math.Max(1, MaxThreads);
        var lanes = Lanes?.Invoke() ?? SyncLane.ForDevice(Device, Direction, threads);
        var queue = new SyncLaneQueue(files);
        ParallelOptions options = new() { MaxDegreeOfParallelism = threads };

        // A retired lane leaves its share to the other, unless none is left to take it.
        bool IsDraining(SyncLane lane) => !lane.IsRetired || lanes.All(l => l.IsRetired);

        SyncLane? OtherLane(SyncLane lane) => lanes.FirstOrDefault(l => l != lane && !l.IsRetired);

        // Workers still on each lane
        var workers = new int[lanes.Count];

        void DrainLane(SyncLane lane)
        {
            var index = lanes.IndexOf(lane);
            var left = false;
            Interlocked.Increment(ref workers[index]);

            try
            {
                while (!_isCanceled && IsDraining(lane))
                {
                    var take = queue.TryTake(lane, OtherLane(lane), out var item);
                    if (take is SyncLaneQueue.TakeResult.Empty)
                        return;

                    // Not this lane's turn yet - the rates and in-flight bytes it was judged by keep changing.
                    // The lane's last worker stays to poll; the rest leave rather than hold pool threads.
                    if (take is SyncLaneQueue.TakeResult.Wait)
                    {
                        if (Interlocked.Decrement(ref workers[index]) > 0)
                        {
                            left = true;
                            return;
                        }

                        Interlocked.Increment(ref workers[index]);
                        Thread.Sleep(LaneRetryDelay);
                        continue;
                    }

                    if (TransferFile(item!, lane, OtherLane(lane)) is { } error)
                        Interlocked.CompareExchange(ref firstError, error, null);
                }
            }
            finally
            {
                if (!left)
                    Interlocked.Decrement(ref workers[index]);
            }
        }

        // With two lanes, a thread each, so one lane's workers can't starve the other's start.
        // Each worker opens its own connection per file, so transfers run in parallel on every lane.
        var creation = lanes.Count > 1 ? TaskCreationOptions.LongRunning : TaskCreationOptions.None;
        try
        {
            await Task.WhenAll(lanes.Select(lane => Task.Factory.StartNew(
                () => Parallel.For(0, threads, options, _ => DrainLane(lane)),
                CancellationToken.None,
                creation,
                TaskScheduler.Default)));
        }
        finally
        {
            lanes.ForEach(lane => lane.Release());
        }

        RaiseProgress(force: true);

        return new(_completed, _failed, BytesTransferred, DateTime.UtcNow - started, _isCanceled, firstError);
    }

    /// <summary>The folders first, so each file has somewhere to land; only the deepest need creating.</summary>
    private async Task CreateFolders(List<SyncFile> all)
    {
        var deepest = all.Where(f => f.IsDirectory && !f.Children.Any(c => c.IsDirectory)).Select(TargetOf).ToList();
        if (deepest.Count == 0)
            return;

        if (Direction is SyncDirection.Push)
        {
            await (MakeDeviceFolders?.Invoke(deepest) ?? DeviceFileCommands.MakeDirs(Device.ID, deepest));
            return;
        }

        var label = OperatingSystem.IsWindows() ? "@Windows" : "@Local";
        foreach (var folder in deepest)
        {
            Directory.CreateDirectory(folder);
            Log($"{label}: mkdir {folder}");
        }
    }

    private string TargetOf(SyncFile item)
    {
        if (ReferenceEquals(item, Source) || !Source.IsDirectory)
            return TargetPath;

        var relative = item.FullPath[Source.FullPath.TrimEnd('/', '\\').Length..].TrimStart('/', '\\');
        if (Direction is SyncDirection.Pull && MapPulledRelativePath is not null)
            relative = MapPulledRelativePath(relative);

        var separator = '/';
        if (Direction is SyncDirection.Pull)
            separator = Path.DirectorySeparatorChar;

        relative = relative.Replace('\\', '/');
        if (separator != '/')
            relative = relative.Replace('/', separator);

        return PathHelper.ConcatPaths(TargetPath, relative, separator);
    }

    /// <returns>The error the file ended with, or null once it synced.</returns>
    private string? TransferFile(SyncFile item, SyncLane lane, SyncLane? other)
    {
        for (var retriesLeft = AutoRetries; ; retriesLeft--)
        {
            var (error, failedLane, failedAt) = TryTransferFile(item, lane, other);
            if (error is null)
            {
                Interlocked.Increment(ref _completed);
                return null;
            }

            // A lane that dropped already left the file to the other one; only a live lane's failure is retried
            if (_isCanceled || retriesLeft <= 0 || !AdbService.IsTransportOnline(failedLane.DeviceData, failedAt))
            {
                if (!_isCanceled)
                {
                    item.AddUpdates(new SyncErrorInfo(item.FullPath, error.Message));
                    Interlocked.Increment(ref _failed);
                }

                return error.Message;
            }

            if (failedLane != lane)
            {
                other = lane;
                lane = failedLane;
            }

            lane.Claim(item.Size ?? 0);
        }
    }

    /// <returns>The error, the lane and the <see cref="Stopwatch"/> timestamp it happened on - or a null error once the file synced.</returns>
    private (Exception? Error, SyncLane Lane, long FailedAt) TryTransferFile(SyncFile item, SyncLane lane, SyncLane? other)
    {
        try
        {
            SyncOver(lane, item);
            Interlocked.Exchange(ref lane.Strikes, 0);

            return (null, lane, 0);
        }
        catch (Exception e) when (!_isCanceled && other is not null)
        {
            var failedAt = Stopwatch.GetTimestamp();

            // While the lane is still there, the fault is the file's - left to the auto retries
            if (AdbService.IsTransportOnline(lane.DeviceData, failedAt))
                return (e, lane, failedAt);

            other.Claim(item.Size ?? 0);

            // The lane was lost, so the file moves to the other one
            try
            {
                SyncOver(other, item);
                Interlocked.Increment(ref lane.Strikes);

                return (null, other, 0);
            }
            catch (Exception otherError)
            {
                return (otherError, other, Stopwatch.GetTimestamp());
            }
        }
        catch (Exception e)
        {
            return (e, lane, Stopwatch.GetTimestamp());
        }
    }

    /// <summary>Syncs one file over <paramref name="lane"/>, settling its claim on the lane to what synced.</summary>
    private void SyncOver(SyncLane lane, SyncFile item)
    {
        var claimed = item.Size ?? 0;
        long synced = 0;

        try
        {
            SyncFileOver(lane, item, delta =>
            {
                synced += delta;
                lane.Done(delta);
            });
        }
        catch
        {
            // A failed file's partial bytes leave the total, and a retry starts it over
            Interlocked.Add(ref _bytesTransferred, -synced);
            FileReset?.Invoke(item);
            throw;
        }
        finally
        {
            // A shared lane outlives this transfer, so settle the claim to what synced: a file of unknown size
            // was claimed as 0, and a failed one won't sync the rest.
            lane.Claim(synced - claimed);
        }
    }

    private void SyncFileOver(SyncLane lane, SyncFile item, Action<long> onBytes)
    {
        var targetPath = TargetOf(item);
        var via = lane.Name is null ? "" : $" ({lane.Name})";
        long lastBytes = 0;
        ulong lastRaw = 0;
        long carry = 0;

        void Progress(SyncProgressChangedEventArgs args)
        {
            long delta;
            if (FileProgress is not null)
                delta = FileProgress(item, args);
            else
                delta = OwnProgress(item, args, ref lastBytes, ref lastRaw, ref carry);

            delta = Math.Max(delta, 0);
            Interlocked.Add(ref _bytesTransferred, FileProgress is null ? 0 : delta);
            onBytes(delta);

            CurrentFile = item.FullPath;
            RaiseProgress(force: false);
        }

        // A new connection per file; its ctor / Open can throw (e.g. device offline), which the caller reports.
        using SyncService service = new(lane.DeviceData);

        if (Direction is SyncDirection.Push)
        {
            Log($"@AdvancedSharpAdbClient: push {item.FullPath} -> {targetPath}{via}");

            // target = [device parent folder]/[relative path from the local parent folder to the current item]
            using var stream = item.OpenRead();
            service.Push(stream, targetPath, UnixFileStatus.AllPermissions | UnixFileStatus.Regular, item.DateModified ?? DateTime.Now, Progress, UseSyncV2, in _isCanceled);
        }
        else
        {
            Log($"@AdvancedSharpAdbClient: pull {item.FullPath} -> {targetPath}{via}");

            if (!UseSyncV2 && ResolvePullSize is not null)
            {
                var knownSize = item.Size ?? 0;
                if (ResolvePullSize(item) is { } size)
                    Interlocked.Add(ref _totalBytes, size - knownSize);
            }

            // target = [local parent folder]/[relative path from the device parent folder to the current item]
            using var stream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            service.Pull(item.FullPath, stream, Progress, UseSyncV2, in _isCanceled);

            // On the handle already held, rather than opening the file again for it
            if (item.DateModified is { } modified)
            {
                stream.Flush();
                File.SetLastWriteTime(stream.SafeFileHandle, modified);
            }
        }

        if (_isCanceled)
            throw new OperationCanceledException();

        // An empty file reports no progress, and is complete once it exists
        if (FileProgress is null && lastBytes == 0)
            item.AddUpdates(new AdbSyncProgressInfo(item.FullPath, null, 100, 0));
    }

    /// <summary>The transfer's own per-file progress, when <see cref="FileProgress"/> isn't set.</summary>
    private long OwnProgress(SyncFile item, SyncProgressChangedEventArgs args, ref long lastBytes, ref ulong lastRaw, ref long carry)
    {
        if (item.Size is null && args.TotalBytesToReceive > 0)
        {
            item.Size = (long)args.TotalBytesToReceive;
            Interlocked.Add(ref _totalBytes, item.Size.Value);
        }

        // The protocol counts in 32 bits, so a file past 4 GB wraps around
        if (args.ReceivedBytesSize < lastRaw)
            carry += 1L << 32;

        lastRaw = args.ReceivedBytesSize;
        var current = carry + (long)args.ReceivedBytesSize;
        var delta = current - lastBytes;
        lastBytes = current;

        Interlocked.Add(ref _bytesTransferred, delta);

        double? percentage = item.Size switch
        {
            > 0 => Math.Min(100, current * 100.0 / item.Size.Value),
            0 => 100,
            _ => null,
        };

        item.AddUpdates(new AdbSyncProgressInfo(item.FullPath, null, percentage, current));

        return delta;
    }

    private void RaiseProgress(bool force)
    {
        var now = DateTime.UtcNow.Ticks;
        if (!force && now - Interlocked.Read(ref _lastProgressTicks) < ProgressThrottleTicks)
            return;

        Interlocked.Exchange(ref _lastProgressTicks, now);
        ProgressChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void Log(string line)
    {
        if (CoreData.Settings.EnableLog && !CoreData.IsLogPaused)
            CoreData.CommandLog.Add(new(line));
    }

    /// <summary>A device file or folder with the whole tree under a folder, listed over the sync protocol.</summary>
    public static SyncFile DeviceTree(string deviceId, FileClassBase item, CancellationToken cancellationToken)
    {
        SyncFile root = new(item);
        if (item.IsDirectory)
            AddDeviceChildren(deviceId, root, cancellationToken);

        return root;
    }

    private static void AddDeviceChildren(string deviceId, SyncFile folder, CancellationToken cancellationToken)
    {
        foreach (var stat in AdbService.SyncListDirectory(deviceId, folder.FullPath, cancellationToken))
        {
            // A link is copied as what it points to only when it's a file; a linked folder could loop
            if (stat.Type is not (FileType.File or FileType.Folder) || (stat.IsLink && stat.Type is FileType.Folder))
                continue;

            var isFolder = stat.Type is FileType.Folder;
            SyncFile child = new(stat.FullPath, isFolder ? FileType.Folder : FileType.File)
            {
                Size = isFolder ? null : stat.Size,
                UnixTime = stat.ModifiedTime.ToUnixTime(),
            };

            if (isFolder)
                AddDeviceChildren(deviceId, child, cancellationToken);

            folder.Children.Add(child);
        }
    }
}

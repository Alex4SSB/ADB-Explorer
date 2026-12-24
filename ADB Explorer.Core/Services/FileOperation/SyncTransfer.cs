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
public readonly record struct SyncTransferResult(int Completed, int Failed, long Bytes, TimeSpan Duration, bool Canceled, string? FirstError)
{
    /// <summary>What comparing the files with their sources gave, when it was asked for.</summary>
    public ValidationResult? Validation { get; init; }
}

/// <summary>
/// Moves a <see cref="SyncFile"/> tree between this computer and a device over the adb sync protocol:
/// a connection per file, several at a time on each lane. <see cref="LanePlanner"/> picks the lanes: USB, Wi-Fi beside it
/// on the largest files, and MTP's turn on the USB link first, when each is worth it. A file whose lane drops moves to the other one.
/// </summary>
public sealed class SyncTransfer
{
    private static readonly long ProgressThrottleTicks = TimeSpan.FromMilliseconds(150).Ticks;

    public SyncDirection Direction { get; }

    public LogicalDeviceViewModel Device { get; }

    public SyncFile Source { get; }

    /// <summary>Where <see cref="Source"/> itself lands: a local path for a pull, a device path for a push.</summary>
    public string TargetPath { get; }

    public int MaxThreads { get; init; } = CoreData.Settings.MaxSimultaneousOps;

    public int AutoRetries { get; init; } = CoreData.Settings.AutoRetryFailedItems;

    public bool UseSyncV2 { get; init; }

    /// <summary>For a push whose source is on <see cref="Device"/> itself: the other device it lands on, with each file piped between them.</summary>
    public LogicalDeviceViewModel? TargetDevice { get; init; }

    /// <summary>Each file's and folder's path under the target, for a source whose items aren't in one folder; see <see cref="BatchTargets"/>.</summary>
    public IReadOnlyDictionary<SyncFile, string>? RelativeTargets { get; init; }

    /// <summary>What's in the target where something of another kind lands, by full path: it's deleted before the transfer.</summary>
    public IReadOnlyList<string> Displaced { get; init; } = [];

    /// <summary>Compares the files with their sources once they're on the target, and sends those that differ again, up to <see cref="AutoRetries"/> times.</summary>
    public bool Validates { get; init; }

    #region Hooks

    /// <summary>Where a file is really from, when the transfer reads a copy of it (an extracted archive member).</summary>
    public Func<SyncFile, FileSpot>? OriginOf { get; init; }

    /// <summary>Called as validation begins, and as it ends or files are sent again.</summary>
    public Action<bool>? OnValidating { get; init; }

    /// <summary>More files to compare: those of a move that the target already had, as their sources are deleted too.</summary>
    public Func<IReadOnlyList<TransferredFile>>? AlsoValidated { get; init; }

    /// <summary>The phone's MTP connection when it can transfer now, read only for a transfer in shared storage; none by default.</summary>
    public Func<IMtpTransport?>? Mtp { get; init; }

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
    private string? _firstError;

    // The files that made it, by the item itself
    private readonly ConcurrentDictionary<SyncFile, byte> _sent = new(ReferenceEqualityComparer.Instance);

    /// <summary>The files that are on the target now, less virtual ones, which have no path to compare.</summary>
    public IReadOnlyList<TransferredFile> Transferred => [.. _sent.Keys.Where(item => !item.IsVirtual).Select(PairOf)];

    private TransferredFile PairOf(SyncFile item)
        => new(OriginOf?.Invoke(item) ?? item.FullPath, TargetOf(item), item.FullPath);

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

        ClearDisplaced(all);
        await CreateFolders(all);
        await SendFiles(files, cancellationToken);

        ValidationResult? validation = null;
        if (Validates && !_isCanceled)
            validation = await ValidateFiles(cancellationToken);

        RaiseProgress(force: true);

        return new(_completed, _failed, BytesTransferred, DateTime.UtcNow - started, _isCanceled, _firstError) { Validation = validation };
    }

    /// <summary>Compares what was sent, and sends what differs again. Files that failed to transfer are left out.</summary>
    private async Task<ValidationResult?> ValidateFiles(CancellationToken cancellationToken)
    {
        if (_sent.Keys.Any(item => item.IsVirtual))
            return ValidationResult.NotPossible;

        Dictionary<TransferredFile, SyncFile> items = [];
        foreach (var item in _sent.Keys)
        {
            items[PairOf(item)] = item;
        }

        async Task<IReadOnlyList<TransferredFile>> Resend(IReadOnlyList<TransferredFile> failed)
        {
            OnValidating?.Invoke(false);

            List<SyncFile> again = [.. failed.Select(file => items.GetValueOrDefault(file)).OfType<SyncFile>()];
            foreach (var item in again)
            {
                _sent.TryRemove(item, out _);
                Interlocked.Decrement(ref _completed);
                Interlocked.Add(ref _bytesTransferred, -(item.Size ?? 0));
                FileReset?.Invoke(item);
            }

            await SendFiles(again, cancellationToken);
            OnValidating?.Invoke(true);

            return [.. again.Where(_sent.ContainsKey).Select(PairOf)];
        }

        try
        {
            OnValidating?.Invoke(true);
            List<TransferredFile> files = [.. items.Keys, .. AlsoValidated?.Invoke() ?? []];
            var sourceDevice = Direction is SyncDirection.Push && TargetDevice is null ? null : Device.ID;
            var targetDevice = Direction is SyncDirection.Pull ? null : (TargetDevice ?? Device).ID;
            var result = await TransferValidation.ValidateAndResend(files, sourceDevice, targetDevice, AutoRetries, Resend, cancellationToken);

            // A file that failed as it was sent again already says why
            foreach (var file in result.Failed)
            {
                if (items.TryGetValue(file.File, out var item) && item.LastUpdate is not SyncErrorInfo)
                    item.AddUpdates(file.UpdateFor(item.FullPath));
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception) when (!_isCanceled)
        {
            return ValidationResult.NotPossible;
        }
        finally
        {
            OnValidating?.Invoke(false);
        }
    }

    private async Task SendFiles(List<SyncFile> files, CancellationToken cancellationToken)
    {
        if (files.Count == 0)
            return;

        var threads = Math.Max(1, MaxThreads);
        var failedBefore = _failed;
        if (TargetDevice is { } targetDevice)
        {
            await Task.Run(() => Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = threads }, item =>
            {
                if (!_isCanceled && TransferBetweenDevices(item, targetDevice, cancellationToken) is { } error)
                    Interlocked.CompareExchange(ref _firstError, error, null);
            }), CancellationToken.None);

            return;
        }

        var devicePath = Direction is SyncDirection.Push ? TargetPath : Source.FullPath;
        var sizes = files.Select(f => f.Size ?? 0).ToList();
        var lanes = SyncLane.ForDevice(Device, Direction, sizes, devicePath, threads, Mtp, out var mtpPlan);
        var queue = new SyncLaneQueue(files);

        // The USB lane is always first; MTP takes its turn on the same link
        MtpTurn? mtp = null;
        if (mtpPlan is var (count, transport))
            mtp = new(count, lanes[0], item => TransferOverMtp(item, lanes[0], transport));

        var running = Stopwatch.StartNew();
        try
        {
            await SyncLanes.Run(lanes, queue, threads, () => _isCanceled, (item, lane, other) =>
            {
                if (TransferFile(item, lane, other) is { } error)
                    Interlocked.CompareExchange(ref _firstError, error, null);
            }, mtp);
        }
        finally
        {
            lanes.ForEach(lane => lane.Release());
        }

        // A clean push into shared storage tells the phone's file rate there, for the next plan
        if (Direction is SyncDirection.Push && !_isCanceled && _failed == failedBefore && mtp is null
            && SharedStorage.RelativePath(devicePath.TrimEnd('/') + '/') is not null)
        {
            SharedStorageRates.Learn(Device, lanes, threads, files.Count, sizes.Sum(), running.Elapsed);
        }
    }

    private void OnSent(SyncFile item)
    {
        _sent[item] = 0;
        Interlocked.Increment(ref _completed);
    }

    private void ClearDisplaced(List<SyncFile> all)
    {
        if (Displaced.Count == 0 || _isCanceled)
            return;

        var folders = all.Where(f => f.IsDirectory).Select(TargetOf).ToHashSet(StringComparer.Ordinal);
        if (Direction is SyncDirection.Push)
        {
            if (!DeviceFileCommands.ClearOtherKinds((TargetDevice ?? Device).ID, Displaced, folders.Contains, out var error))
                throw new IOException(error.Trim());

            return;
        }

        foreach (var path in Displaced)
        {
            if (folders.Contains(path))
                File.Delete(path);
            else if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>The folders first, so each file has somewhere to land; only the deepest need creating.</summary>
    private async Task CreateFolders(List<SyncFile> all)
    {
        var deepest = all.Where(f => f.IsDirectory && !f.Children.Any(c => c.IsDirectory)).Select(TargetOf).ToList();
        if (deepest.Count == 0)
            return;

        if (Direction is SyncDirection.Push)
        {
            await (MakeDeviceFolders?.Invoke(deepest) ?? DeviceFileCommands.MakeDirs((TargetDevice ?? Device).ID, deepest));
            return;
        }

        var label = OperatingSystem.IsWindows() ? "@Windows" : "@Local";
        foreach (var folder in deepest)
        {
            Directory.CreateDirectory(folder);
            Log($"{label}: mkdir {folder}");
        }
    }

    /// <summary>
    /// The path under the target of everything in <paramref name="batch"/>: each of its direct children lands under the
    /// name <paramref name="nameOf"/> gives, wherever it is, with what's in it below that.
    /// </summary>
    public static IReadOnlyDictionary<SyncFile, string> BatchTargets(SyncFile batch, Func<SyncFile, string> nameOf)
    {
        Dictionary<SyncFile, string> targets = new(ReferenceEqualityComparer.Instance);
        foreach (var top in batch.Children)
        {
            var name = nameOf(top);
            targets[top] = name;
            foreach (var item in top.AllChildren())
            {
                targets[item] = $"{name}/{RelativeTo(top, item).Replace('\\', '/')}";
            }
        }

        return targets;
    }

    /// <summary>An item's path under <paramref name="folder"/>; it throws for an item that's elsewhere, which would get a wrong name.</summary>
    private static string RelativeTo(SyncFile folder, SyncFile item)
    {
        var root = folder.FullPath.TrimEnd('/', '\\');
        var path = item.FullPath;
        if (path.Length <= root.Length || path[root.Length] is not ('/' or '\\') || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{path} is not in {folder.FullPath}");

        return path[root.Length..].TrimStart('/', '\\');
    }

    private string TargetOf(SyncFile item)
    {
        if (ReferenceEquals(item, Source) || !Source.IsDirectory)
            return TargetPath;

        var relative = RelativeTargets is null ? RelativeTo(Source, item) : RelativeTargets[item];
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

    /// <returns>The error the file ended with, or null once it's on the other device.</returns>
    private string? TransferBetweenDevices(SyncFile item, LogicalDeviceViewModel targetDevice, CancellationToken cancellationToken)
    {
        var targetPath = TargetOf(item);
        for (var retriesLeft = AutoRetries; ; retriesLeft--)
        {
            long lastBytes = 0;
            ulong lastRaw = 0;
            long carry = 0;

            // The push follows the pull closely, so it alone is the file's progress
            void Progress(bool isPull, SyncProgressChangedEventArgs args)
            {
                if (isPull)
                    return;

                OwnProgress(item, args, ref lastBytes, ref lastRaw, ref carry);
                CurrentFile = item.FullPath;
                RaiseProgress(force: false);
            }

            Log($"@AdvancedSharpAdbClient: pull {item.FullPath} ({Device.Name}) -> push {targetPath} ({targetDevice.Name})");
            if (DevicePipe.CopyFile(Device, item.FullPath, targetDevice, targetPath, item.Size, item.DateModified, Progress, cancellationToken) is not { } error)
            {
                item.AddUpdates(new AdbSyncProgressInfo(item.FullPath, null, 100, item.Size));
                OnSent(item);

                return null;
            }

            Interlocked.Add(ref _bytesTransferred, -lastBytes);
            if (_isCanceled)
                return error.Message;

            // A device that dropped won't take the file on a retry either
            var failedAt = Stopwatch.GetTimestamp();
            if (retriesLeft > 0 && AdbService.IsTransportOnline(Device.DeviceData, failedAt) && AdbService.IsTransportOnline(targetDevice.DeviceData, failedAt))
                continue;

            item.AddUpdates(new SyncErrorInfo(item.FullPath, error.Message));
            Interlocked.Increment(ref _failed);

            return error.Message;
        }
    }

    /// <summary>
    /// Syncs a file over MTP during its turn on <paramref name="usbLane"/>'s link, counting its bytes on that lane.
    /// False when it failed (e.g. the phone locked), with its progress undone, so adb takes it.
    /// </summary>
    private bool TransferOverMtp(SyncFile item, SyncLane usbLane, IMtpTransport mtp)
    {
        var claimed = item.Size ?? 0;
        var targetPath = TargetOf(item);
        long reported = 0;
        long lastBytes = 0;
        ulong lastRaw = 0;
        long carry = 0;

        void Progress(long bytes)
        {
            var args = new SyncProgressChangedEventArgs((ulong)bytes, (ulong)claimed);
            long delta;
            if (FileProgress is not null)
                delta = FileProgress(item, args);
            else
                delta = OwnProgress(item, args, ref lastBytes, ref lastRaw, ref carry);

            delta = Math.Max(delta, 0);
            Interlocked.Add(ref _bytesTransferred, FileProgress is null ? 0 : delta);
            reported += delta;
            usbLane.Done(delta);

            CurrentFile = item.FullPath;
            RaiseProgress(force: false);
        }

        try
        {
            Log($"@MTP: {Direction.ToString().ToLowerInvariant()} {item.FullPath} -> {targetPath}");

            if (Direction is SyncDirection.Push)
            {
                using var stream = item.OpenRead();
                mtp.Push(stream, targetPath, claimed, Progress, in _isCanceled);
            }
            else
            {
                using var stream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                mtp.Pull(item.FullPath, stream, Progress, in _isCanceled);

                if (item.DateModified is { } modified)
                {
                    stream.Flush();
                    File.SetLastWriteTime(stream.SafeFileHandle, modified);
                }
            }

            if (_isCanceled)
                throw new OperationCanceledException();

            // Settles the claim to what synced, as an adb transfer does
            usbLane.Claim(reported - claimed);
            OnSent(item);

            return true;
        }
        catch (Exception)
        {
            Interlocked.Add(ref _bytesTransferred, -reported);
            FileReset?.Invoke(item);
            usbLane.Done(-reported);

            return false;
        }
    }

    /// <returns>The error the file ended with, or null once it synced.</returns>
    private string? TransferFile(SyncFile item, SyncLane lane, SyncLane? other)
    {
        for (var retriesLeft = AutoRetries; ; retriesLeft--)
        {
            var (error, failedLane, failedAt) = TryTransferFile(item, lane, other);
            if (error is null)
            {
                OnSent(item);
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

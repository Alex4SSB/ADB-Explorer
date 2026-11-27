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
/// Moves a <see cref="SyncFile"/> tree between this computer and a device over the adb sync protocol,
/// a connection per file, several files at a time. Each file's progress goes to its own <see cref="SyncFile"/>.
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

    /// <summary>Maps a pulled item's path under the source to its path under the target (e.g. for names a local file system refuses).</summary>
    public Func<string, string>? MapPulledRelativePath { get; init; }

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
    }

    public async Task<SyncTransferResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var started = DateTime.UtcNow;
        List<SyncFile> all = [Source, .. Source.AllChildren()];
        var files = all.Where(f => !f.IsDirectory).ToList();

        FilesTotal = files.Count;
        Interlocked.Exchange(ref _totalBytes, files.Sum(f => f.Size ?? 0));

        using var registration = cancellationToken.Register(() => _isCanceled = true);
        string? firstError = null;

        try
        {
            await CreateFolders(all);

            ParallelOptions options = new()
            {
                MaxDegreeOfParallelism = Math.Max(1, MaxThreads),
                CancellationToken = cancellationToken,
            };

            await Parallel.ForEachAsync(files, options, (file, _) =>
            {
                if (TransferFile(file) is { } error)
                    Interlocked.CompareExchange(ref firstError, error, null);

                return ValueTask.CompletedTask;
            });
        }
        catch (OperationCanceledException)
        { }
        catch (Exception e)
        {
            firstError ??= e.Message;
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
            await DeviceFileCommands.MakeDirs(Device.ID, deepest);
            return;
        }

        foreach (var folder in deepest)
        {
            Directory.CreateDirectory(folder);
            Log($"@Local: mkdir {folder}");
        }
    }

    private string TargetOf(SyncFile item)
    {
        if (ReferenceEquals(item, Source))
            return TargetPath;

        var relative = item.FullPath[Source.FullPath.TrimEnd('/', '\\').Length..].TrimStart('/', '\\');
        if (Direction is SyncDirection.Pull && MapPulledRelativePath is not null)
            relative = MapPulledRelativePath(relative);

        var separator = Direction is SyncDirection.Pull ? Path.DirectorySeparatorChar : '/';
        relative = relative.Replace('\\', '/');
        if (separator != '/')
            relative = relative.Replace('/', separator);

        return PathHelper.ConcatPaths(TargetPath, relative, separator);
    }

    /// <returns>The error the file ended with, or null once it synced.</returns>
    private string? TransferFile(SyncFile item)
    {
        for (var retriesLeft = AutoRetries; ; retriesLeft--)
        {
            long reported = 0;
            try
            {
                SyncFileOver(item, delta => reported += delta);
                Interlocked.Increment(ref _completed);

                return null;
            }
            catch (Exception e)
            {
                // A failed file's partial bytes leave the total, and a retry starts it over
                Interlocked.Add(ref _bytesTransferred, -reported);

                if (_isCanceled || retriesLeft <= 0)
                {
                    if (!_isCanceled)
                    {
                        item.AddUpdates(new SyncErrorInfo(item.FullPath, e.Message));
                        Interlocked.Increment(ref _failed);
                    }

                    return e.Message;
                }
            }
        }
    }

    private void SyncFileOver(SyncFile item, Action<long> onBytes)
    {
        var targetPath = TargetOf(item);
        var useV2 = Device.SupportsSyncV2;
        long lastBytes = 0;
        ulong lastRaw = 0;
        long carry = 0;

        void Progress(SyncProgressChangedEventArgs args)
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
            onBytes(delta);

            double? percentage = item.Size switch
            {
                > 0 => Math.Min(100, current * 100.0 / item.Size.Value),
                0 => 100,
                _ => null,
            };

            item.AddUpdates(new AdbSyncProgressInfo(item.FullPath, null, percentage, current));
            CurrentFile = item.FullPath;
            RaiseProgress(force: false);
        }

        using SyncService service = new(AdbService.SyncDevice(Device.ID));

        if (Direction is SyncDirection.Push)
        {
            Log($"@AdvancedSharpAdbClient: push {item.FullPath} -> {targetPath}");

            using var stream = item.OpenRead();
            service.Push(stream, targetPath, UnixFileStatus.AllPermissions | UnixFileStatus.Regular, item.DateModified ?? DateTime.Now, Progress, useV2, in _isCanceled);
        }
        else
        {
            Log($"@AdvancedSharpAdbClient: pull {item.FullPath} -> {targetPath}");

            using (var stream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                service.Pull(item.FullPath, stream, Progress, useV2, in _isCanceled);
            }

            if (item.DateModified is { } modified)
                File.SetLastWriteTime(targetPath, modified);
        }

        if (_isCanceled)
            throw new OperationCanceledException();

        // An empty file reports no progress
        if (item.Size is 0 || lastBytes == 0)
            item.AddUpdates(new AdbSyncProgressInfo(item.FullPath, null, 100, lastBytes));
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

using AdvancedSharpAdbClient;

namespace ADB_Explorer.Services;

/// <summary>
/// What <see cref="ThumbnailStore"/> needs from the app: where to keep the cache, how to read an image's
/// size, and how to pull files. The defaults pull over the sync protocol directly; the Windows app pulls
/// through its own silent operations.
/// </summary>
public class ThumbnailPlatform
{
    /// <summary>The folder holding a subfolder of cached thumbnails per device.</summary>
    public virtual string AppDataPath => SettingsStore.DefaultFolder;

    /// <summary>The pixel size of the image at <paramref name="path"/>, or null when it can't be read.</summary>
    public virtual MediaResolution? ReadImageSize(string path) => null;

    /// <summary>
    /// Whether this app decodes images with <paramref name="extension"/>, beyond the common photo types,
    /// so a custom thumbnail pull of one isn't wasted.
    /// </summary>
    public virtual bool CanDecodeImage(string extension) => false;

    private const int MaxSinglePulls = 4;

    /// <summary>Scrolling asks for hundreds of single files at once, and each pull blocks a pool thread.</summary>
    private static readonly TaskScheduler SinglePulls
        = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, MaxSinglePulls).ConcurrentScheduler;

    /// <summary>Pulls one file; <paramref name="finished"/> gets whether it arrived.</summary>
    public virtual void PullFile(LogicalDeviceViewModel device, string androidPath, string localPath, Action<bool> finished)
    {
        Task.Factory.StartNew(() => finished(PullOne(device, androidPath, localPath, CancellationToken.None)),
                              CancellationToken.None,
                              TaskCreationOptions.DenyChildAttach,
                              SinglePulls);
    }

    /// <summary>
    /// Pulls what's missing locally from the device thumbnail <paramref name="folders"/> into folders of the
    /// same names under <paramref name="localDeviceDir"/>: files modified after <paramref name="modifiedAfter"/>
    /// (all when null) that aren't there yet, and those in <paramref name="filesToReplace"/>.
    /// </summary>
    /// <remarks>
    /// When there's something to pull, <paramref name="started"/> gets the file count before any pull ends,
    /// <paramref name="fileDone"/> each pulled device path, and <paramref name="finished"/> whether all arrived.
    /// </remarks>
    /// <returns>The number of files being pulled (0 for none, and then nothing is called), or -1 when the listing was cut short.</returns>
    public virtual int PullFolders(LogicalDeviceViewModel device,
                                   string localDeviceDir,
                                   IReadOnlyCollection<string> filesToReplace,
                                   long? modifiedAfter,
                                   IReadOnlyList<string> folders,
                                   Action<int> started,
                                   Action<string> fileDone,
                                   Action<bool> finished)
    {
        var token = CoreData.GetDeviceToken();

        // Overdue thumbnails, by file name
        var replace = filesToReplace.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<(string Android, string Local)> pulls = [];

        try
        {
            foreach (var folder in folders)
            {
                var localDir = Path.Combine(localDeviceDir, PathHelper.GetFullName(folder));
                foreach (var stat in AdbService.SyncListDirectory(device.ID, folder, token))
                {
                    if (stat.Type is not AbstractFile.FileType.File)
                        continue;

                    var localPath = Path.Combine(localDir, stat.FullName);
                    if (!replace.Contains(stat.FullName))
                    {
                        if (modifiedAfter is long after && stat.ModifiedTime is DateTime time
                            && new DateTimeOffset(time).ToUnixTimeSeconds() <= after)
                            continue;

                        if (File.Exists(localPath))
                            continue;
                    }

                    pulls.Add((stat.FullPath, localPath));
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or AdvancedSharpAdbClient.Exceptions.AdbException)
        {
            return -1;
        }

        if (token.IsCancellationRequested)
            return -1;

        if (pulls.Count == 0)
            return 0;

        started(pulls.Count);

        Task.Run(async () =>
        {
            var failed = 0;
            var options = new ParallelOptions { MaxDegreeOfParallelism = CoreData.Settings.ThumbAndIconConcurrency };

            await Parallel.ForEachAsync(pulls, options, (pull, _) =>
            {
                if (PullOne(device, pull.Android, pull.Local, token))
                    fileDone(pull.Android);
                else
                    Interlocked.Increment(ref failed);

                return ValueTask.CompletedTask;
            });

            finished(failed == 0);
        });

        return pulls.Count;
    }

    /// <summary>
    /// Copies an archive member to <paramref name="localFile"/>; false when it couldn't, or when the app
    /// can't reach into archives.
    /// </summary>
    public virtual bool PullArchiveMember(LogicalDeviceViewModel device, string archivePath, string internalPath, string localFile) => false;

    /// <summary>
    /// Pulls one file over its own sync connection, into a temporary name first so a cut pull leaves nothing behind.
    /// The name is its own, so the folder pull and a lookup's pull of the same file don't break each other.
    /// </summary>
    protected static bool PullOne(LogicalDeviceViewModel device, string androidPath, string localPath, CancellationToken token)
    {
        var partial = $"{localPath}.{Guid.NewGuid():N}.part";

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);

            using (var service = new SyncService(AdbService.SyncDevice(device.ID)))
            using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                service.Pull(androidPath, stream, null, false, token.IsCancellationRequested);
                SyncTransferTracker.AddPullBytes(stream.Length);
            }

            File.Move(partial, localPath, overwrite: true);

            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
#if !DEPLOY
            DebugLog.PrintLine($"Thumbnail pull of {androidPath} failed: {e.Message}");
#endif
            try { File.Delete(partial); } catch { }

            return false;
        }
    }
}

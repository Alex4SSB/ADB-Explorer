namespace ADB_Explorer.Services;

/// <summary>The Windows app's thumbnail hooks: its app data folder, WIC for image sizes, and its silent sync operations for pulls.</summary>
public sealed class WpfThumbnailPlatform : ThumbnailPlatform
{
    public override string AppDataPath => Data.AppDataPath;

    public override MediaResolution? ReadImageSize(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);

        return new(frame.PixelWidth, frame.PixelHeight);
    }

    public override void PullFile(LogicalDeviceViewModel device, string androidPath, string localPath, Action<bool> finished)
    {
        var source = new SyncFile(androidPath, AbstractFile.FileType.File);
        var target = SyncFile.MergeToWindowsPath(source, Path.GetDirectoryName(localPath) ?? localPath);
        target.UpdatePath(localPath);

        var op = FileSyncOperation.PullFile(source, target, device, App.AppDispatcher);
        op.MaxThreads = 1;
        op.WhenFinished(status => finished(status is FileOperation.OperationStatus.Completed));
        op.Start();
    }

    public override int PullFolders(LogicalDeviceViewModel device,
                                    string localDeviceDir,
                                    IReadOnlyCollection<string> filesToReplace,
                                    long? modifiedAfter,
                                    IReadOnlyList<string> folders,
                                    Action<int> started,
                                    Action<string> fileDone,
                                    Action<bool> finished)
    {
        var token = Data.DeviceCts.Token;
        var items = folders.Select(dir => new FileClass("", dir, AbstractFile.FileType.Folder));
        var opsList = FileActionLogic.SilentPullFiles(device, localDeviceDir, Data.Settings.ThumbAndIconConcurrency, filesToReplace, modifiedAfter, items).ToList();

        if (token.IsCancellationRequested)
            return -1;

        if (opsList.Count == 0)
            return 0;

        int totalFiles = opsList.Sum(op => op.FilePath.Children.Count);
        int completedOps = 0;
        int failedOps = 0;
        int totalOps = opsList.Count;

        started(totalFiles);

        foreach (var operation in opsList)
        {
            NotifyCollectionChangedEventHandler collectionChangedHandler = (sender, e) =>
            {
                e.NewItems?.OfType<AdbSyncProgressInfo>().Where(u => u.CurrentFilePercentage == 100).ForEach(update => fileDone(update.AndroidPath));
            };

            operation.ProgressUpdates.CollectionChanged += collectionChangedHandler;

            operation.WhenFinished(status =>
            {
                operation.ProgressUpdates.CollectionChanged -= collectionChangedHandler;

                if (status is not FileOperation.OperationStatus.Completed)
                    Interlocked.Increment(ref failedOps);

                if (Interlocked.Increment(ref completedOps) != totalOps)
                    return;

                finished(Volatile.Read(ref failedOps) == 0);
            });
        }

        return totalFiles;
    }

    public override bool PullArchiveMember(LogicalDeviceViewModel device, string archivePath, string internalPath, string localFile)
    {
        string? stagingRoot = null;
        try
        {
            var (root, extractedPath, _) = ArchiveExtract.ExtractSelectionForPull(
                device.ID,
                archivePath,
                internalPath,
                isDirectory: false,
                CancellationToken.None);
            stagingRoot = root;

            using var service = new AdvancedSharpAdbClient.SyncService(device.DeviceData);
            using var fs = new FileStream(localFile, FileMode.Create, FileAccess.Write, FileShare.Read);
            service.Pull(extractedPath, fs);
            SyncTransferTracker.AddPullBytes(fs.Length);

            return true;
        }
        finally
        {
            if (stagingRoot is not null)
                ArchiveExtract.CleanupStaging(device.ID, stagingRoot, CancellationToken.None);
        }
    }
}

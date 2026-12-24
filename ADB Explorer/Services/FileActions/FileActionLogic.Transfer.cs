using Vanara.Windows.Shell;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

internal static partial class FileActionLogic
{
    public static void PushItems(bool isFolderPicker, bool isContextMenu)
    {
        Data.RaiseFocusNavigationBox(false);

        string targetPath;
        var deviceId = ActionDevice?.ID ?? "";
        if (isContextMenu && Data.SelectedFiles.Count() == 1)
        {
            var selected = Data.SelectedFiles.First();
            var path = selected.IsLink ? selected.LinkTarget : selected.FullPath;
            targetPath = ArchiveHelper.ResolvePasteTargetPath(path, deviceId);
        }
        else
            targetPath = GetUiPasteTargetPath();

        var title = string.Format(Strings.Resources.S_PUSH_TO, DisplayNames.Of(targetPath, deviceId));

        var dialog = new CommonOpenFileDialog()
        {
            IsFolderPicker = isFolderPicker,
            Multiselect = true,
            DefaultDirectory = Data.Settings.DefaultFolder,
            Title = title,
        };

        if (dialog.ShowDialog() != CommonFileDialogResult.Ok)
            return;

        var shItems = dialog.FileNames.Select(ShellItem.Open);
        
        CopyPasteService.VerifyAndPush(targetPath, shItems);
    }

    public static FileSyncOperation PushShellObject(
        ShellItem item,
        string targetPath,
        DragDropEffects dropEffects = DragDropEffects.Copy,
        LogicalDeviceViewModel? device = null,
        string? targetName = null)
    {
        if (item is null)
            return null;

        device ??= Data.ActiveDevice;
        if (device is null)
            return null;

        HashSet<string> sourceFiles = new(StringComparer.OrdinalIgnoreCase);
        var source = GetPushSource(item, targetPath, device.ID, null, sourceFiles, targetName);
        if (source is null)
            return null;

        var pushDevice = device;
        return QueuePush(() =>
        {
            var op = FileSyncOperation.PushFile(source, DestinationOf(source, targetPath, targetName: targetName), pushDevice, App.AppDispatcher);
            op.SourceFiles = sourceFiles;

            return op;
        }, dropEffects);
    }

    /// <summary><paramref name="item"/>'s tree, less what needn't be pushed; null when nothing is left.</summary>
    /// <param name="sourceFiles">Gets the files the target will have: all in the tree but what's skipped.</param>
    /// <param name="targetName">Its name on the device, when that isn't its name here.</param>
    private static SyncFile? GetPushSource(
        ShellItem item,
        string targetPath,
        string deviceId,
        MergeConflicts.MergeAnswers? answers,
        HashSet<string> sourceFiles,
        string? targetName = null)
    {
        SyncFile source;
        try
        {
            source = SyncFile.FromShell(item, true);
        }
        catch
        {
            return null;
        }

        if (string.IsNullOrEmpty(source.FullName))
            return null;

        sourceFiles.UnionWith(KeptFiles(source, answers, source.FullPath, source.FullName, '\\'));

        if (!FilterPushTree(source, FileHelper.ConcatPaths(targetPath, targetName ?? source.FullName), deviceId, answers, source.FullPath))
            return null;

        return source;
    }

    /// <summary>Drops what needn't be sent from <paramref name="source"/>'s tree to a device; false when nothing is left.</summary>
    /// <param name="itemPath">The path of the item the answers know it by.</param>
    private static bool FilterPushTree(SyncFile source, string androidDest, string deviceId, MergeConflicts.MergeAnswers? answers, string itemPath)
    {
        if (answers?.SetsOf(itemPath).Conflicts.Count > 0)
            return answers.Filter(itemPath, source, '/');

        return FileMergeHelper.FilterIdenticalPushTree(source, androidDest, deviceId);
    }

    /// <summary><see cref="FilterPushTree"/>, adding to <paramref name="sourceFiles"/> what the target will have: all but what's skipped.</summary>
    private static bool FilterTransferTree(SyncFile source, string androidDest, LogicalDeviceViewModel targetDevice, MergeConflicts.MergeAnswers? answers, FileClass item, HashSet<string> sourceFiles)
    {
        sourceFiles.UnionWith(KeptFiles(source, answers, item.FullPath, item.FullName, '/'));

        return FilterPushTree(source, androidDest, targetDevice.ID, answers, item.FullPath);
    }

    /// <summary>The files in <paramref name="source"/>'s tree but those the user chose to skip.</summary>
    private static IEnumerable<string> KeptFiles(SyncFile source, MergeConflicts.MergeAnswers? answers, string itemPath, string itemName, char separator)
    {
        var skipped = (answers?.SkippedInside(itemPath, itemName) ?? [])
            .Select(path => FileHelper.ConcatPaths(source.FullPath, path, separator))
            .ToHashSet(StringComparer.Ordinal);

        return FolderTrees.FilePaths(source).Where(path => !skipped.Contains(path));
    }

    /// <summary>
    /// Where <paramref name="source"/> lands on the device, inside <paramref name="targetPath"/>: from another device,
    /// under its name there (<see cref="FileHelper.DeviceTargetName"/>). Under <paramref name="targetName"/> where given.
    /// </summary>
    private static SyncFile DestinationOf(SyncFile source, string targetPath, LogicalDeviceViewModel? targetDevice = null, string? targetName = null)
    {
        var name = targetName ?? source.FullName;
        if (targetDevice is not null)
            name = FileHelper.DeviceTargetName(name, DriveHelper.GetRestrictions(targetPath, targetDevice).RestrictedNaming);

        return new(FileHelper.ConcatPaths(targetPath, name), source.IsDirectory ? FileType.Folder : FileType.File) { Size = source.Size };
    }

    /// <summary>Items sharing a parent folder go in one op; an item alone in its folder gets its own.</summary>
    private static IEnumerable<IReadOnlyList<SyncFile>> GroupByParent(IEnumerable<SyncFile> items)
        => items.GroupBy(item => item.ParentPath).Select(group => (IReadOnlyList<SyncFile>)[.. group]);

    /// <summary>What <paramref name="items"/> need deleted in the target before they're transferred.</summary>
    private static IReadOnlyList<string> DisplacedBy(IEnumerable<SyncFile> items, string targetPath, MergeConflicts.MergeAnswers? answers)
        => answers is null ? [] : [.. items.SelectMany(item => answers.DisplacedBy(item.FullPath, targetPath))];

    private static FileSyncOperation QueuePush(Func<FileSyncOperation> createOperation, DragDropEffects dropEffects)
    {
        FileSyncOperation pushOperation = null!;
        App.SafeInvoke(() =>
        {
            pushOperation = createOperation();
            pushOperation.DropEffects = dropEffects;
            pushOperation.WhenFinished(status => OnPushFinished(pushOperation, status));
            Data.FileOpQ.AddOperation(pushOperation);
        });

        return pushOperation;
    }

    public static void TransferItems(
        IEnumerable<FileClass> items,
        string targetPath,
        bool isMove,
        LogicalDeviceViewModel sourceDevice,
        LogicalDeviceViewModel targetDevice,
        MergeConflicts.MergeAnswers? answers = null)
    {
        var intoArchive = ArchiveHelper.CanPasteIntoArchive(targetPath, targetDevice.ID);
        List<FileTransferOperation> operations = [];
        List<SyncFile> plainSources = [];
        HashSet<string> sourceFiles = new(StringComparer.Ordinal);

        foreach (var item in items)
        {
            // Archive members and an archive target each need their own staging, so they aren't batched
            if (!intoArchive && !IsArchiveMember(item.FullPath, sourceDevice.ID))
            {
                var source = item.GetSyncFile(sourceDevice.ID);
                if (FilterTransferTree(source, DestinationOf(source, targetPath, targetDevice).FullPath, targetDevice, answers, item, sourceFiles))
                    plainSources.Add(source);

                continue;
            }

            var operation = CreateTransferOp(item, targetPath, isMove, sourceDevice, targetDevice, intoArchive, answers, sourceFiles);
            if (operation is null)
                continue;

            var archiveTarget = intoArchive ? targetPath : null;
            operation.SourceFiles = sourceFiles;
            operation.WhenFinished(status => OnTransferFinished(operation, status, archiveTarget));
            operations.Add(operation);
        }

        foreach (var group in GroupByParent(plainSources))
        {
            FileTransferOperation operation = null!;
            App.SafeInvoke(() =>
            {
                if (group.Count == 1)
                    operation = new(group[0], DestinationOf(group[0], targetPath, targetDevice), sourceDevice, targetDevice, isMove, App.AppDispatcher);
                else
                    operation = FileTransferOperation.TransferBatch(group, new(targetPath, FileType.Folder), sourceDevice, targetDevice, isMove, App.AppDispatcher);

                operation.Displaced = DisplacedBy(group, targetPath, answers);
            });

            operation.SourceFiles = sourceFiles;
            operation.WhenFinished(status => OnTransferFinished(operation, status, null));
            operations.Add(operation);
        }

        if (operations.Count > 0)
            App.SafeInvoke(() => Data.FileOpQ.AddOperations(operations));
    }

    private static bool IsArchiveMember(string path, string deviceId)
        => ArchivePath.TryParse(path, out _, out var internalPath, deviceId) && !string.IsNullOrEmpty(internalPath);

    // Archive members are unpacked first; an archive target is filled through a staging folder on the device.
    private static FileTransferOperation? CreateTransferOp(
        FileClass item,
        string targetPath,
        bool isMove,
        LogicalDeviceViewModel sourceDevice,
        LogicalDeviceViewModel targetDevice,
        bool intoArchive,
        MergeConflicts.MergeAnswers? answers,
        HashSet<string> sourceFiles)
    {
        SyncFile source;
        string? sourceStaging = null;

        if (ArchivePath.TryParse(item.FullPath, out var archivePath, out var internalPath, sourceDevice.ID)
            && !string.IsNullOrEmpty(internalPath))
        {
            (sourceStaging, source) = ArchiveExtract.ExtractSelectionAsSyncFile(sourceDevice.ID, archivePath, internalPath, item, CancellationToken.None);
        }
        else
        {
            source = item.GetSyncFile(sourceDevice.ID);
        }

        string? targetStaging = null;
        var destFolder = targetPath;
        if (intoArchive)
        {
            targetStaging = ArchiveExtract.CreateStagingRoot(targetDevice.ID);
            destFolder = targetStaging;
        }

        var target = DestinationOf(source, destFolder, targetDevice);

        if (!FilterTransferTree(source, target.FullPath, targetDevice, answers, item, sourceFiles))
        {
            CleanupStaging(sourceDevice, sourceStaging);
            CleanupStaging(targetDevice, targetStaging);

            return null;
        }

        if (targetStaging is not null)
            ShellFileOperation.MakeDirs(targetDevice.ID, [targetStaging]).GetAwaiter().GetResult();

        FileTransferOperation? operation = null;
        App.SafeInvoke(() => operation = new(source, target, sourceDevice, targetDevice, isMove, App.AppDispatcher));

        // Keep UI navigation pointing at the archive member, not the temp extract path.
        if (sourceStaging is not null)
            operation!.SetArchivePullSource(archivePath!, internalPath!, sourceStaging, item.FullPath);

        if (targetStaging is not null)
            operation!.SetArchiveTarget(targetPath, targetStaging);
        else
            operation!.Displaced = [.. answers?.DisplacedBy(item.FullPath, targetPath) ?? []];

        return operation;
    }

    private static void CleanupStaging(LogicalDeviceViewModel device, string? stagingRoot)
    {
        if (stagingRoot is not null)
            Task.Run(() => ArchiveExtract.CleanupStaging(device.ID, stagingRoot));
    }

    private static void OnTransferFinished(FileTransferOperation op, FileOperation.OperationStatus status, string? archiveTarget)
    {
        if (status is not FileOperation.OperationStatus.Completed)
        {
            CleanupStaging(op.TargetDevice!, op.TargetStagingRoot);
            return;
        }

        if (archiveTarget is not null)
        {
            // The files wait in staging on the target; a device side paste adds them to the archive.
            var stagedType = op.FilePath.IsDirectory ? FileType.Folder : FileType.File;
            FileClass staged = new(op.FilePath.FullName, op.TargetPath.FullPath, stagedType, size: op.FilePath.Size, modifiedTime: op.FilePath.DateModified);
            var archiveOp = ShellFileOperation.PasteItemsToTar(op.TargetDevice!, [staged], archiveTarget, App.AppDispatcher);
            archiveOp?.WhenFinished(archiveStatus => OnArchiveTransferFinished(op, archiveOp, archiveStatus));

            return;
        }

        var targetDeviceId = op.TargetDevice!.ID;

        foreach (var (source, target) in op.TransferredItems)
        {
            // Every pane listing the target folder gets the item, if not shown yet.
            Data.ForEachListingAt(target.ParentPath, targetDeviceId, (instance, _) =>
            {
                if (instance.FileList.DirList?.FileList is { } listing && listing.All(f => f.FullName != target.FullName))
                    listing.Add(new(target) { ModifiedTime = source.DateModified });
            });

            if (source.IsDirectory)
                ExplorerTree?.AddCreatedFolder(targetDeviceId, target.FullPath);
        }

        RemoveTransferSourceFromListings(op);
    }

    private static void OnArchiveTransferFinished(FileTransferOperation op, FileOperation archiveOp, FileOperation.OperationStatus status)
    {
        CleanupStaging(op.TargetDevice!, op.TargetStagingRoot);

        if (status is not FileOperation.OperationStatus.Completed
            || op.OperationName is not FileOperation.OperationType.Move
            || !op.IsFullyTransferred
            || !op.MayRemoveSource
            || !archiveOp.MayRemoveSource)
            return;

        Task.Run(() =>
        {
            op.RemoveSource();
            App.SafeBeginInvoke(() => RemoveTransferSourceFromListings(op));
        });
    }

    private static void RemoveTransferSourceFromListings(FileTransferOperation op)
    {
        foreach (var source in op.RemovedSources)
        {
            var sourcePath = source.FullPath;
            Data.ForEachListingHolding(source.ParentPath, op.Device.ID, (instance, _) =>
            {
                if (instance.FileList.DirList?.FileList is not { } listing)
                    return;

                listing.RemoveAll(f => f.FullPath == sourcePath
                    || (source.IsDirectory && FileHelper.RelationFrom(sourcePath, f.FullPath) is RelationType.Descendant));
            });

            if (source.IsDirectory)
                ExplorerTree?.RemoveDeletedFolder(op.Device.ID, sourcePath);
        }
    }

    public static void PushShellObjects(
        IEnumerable<ShellItem> items,
        string targetPath,
        DragDropEffects dropEffects = DragDropEffects.Copy,
        MergeConflicts.MergeAnswers? answers = null,
        LogicalDeviceViewModel? device = null)
    {
        device ??= Data.ActiveDevice;
        if (device is null)
            return;

        var pushDevice = device;
        HashSet<string> sourceFiles = new(StringComparer.OrdinalIgnoreCase);
        var sources = items.Select(item => GetPushSource(item, targetPath, pushDevice.ID, answers, sourceFiles))
                           .OfType<SyncFile>();

        QueuePushes(sources, targetPath, dropEffects, pushDevice, answers, sourceFiles);
    }

    /// <summary>Pushes trees of virtual files with no shell item behind them, each file read from its own content.</summary>
    public static void PushVirtualItems(
        IReadOnlyList<SyncFile> roots,
        string targetPath,
        MergeConflicts.MergeAnswers answers,
        LogicalDeviceViewModel device)
    {
        var sources = roots.Where(root => FilterPushTree(root, FileHelper.ConcatPaths(targetPath, root.FullName), device.ID, answers, root.FullPath));

        // The source has nothing to remove
        QueuePushes(sources, targetPath, DragDropEffects.Copy, device, answers);
    }

    private static void QueuePushes(IEnumerable<SyncFile> sources, string targetPath, DragDropEffects dropEffects, LogicalDeviceViewModel device, MergeConflicts.MergeAnswers? answers, IReadOnlySet<string>? sourceFiles = null)
    {
        foreach (var group in GroupByParent(sources))
        {
            QueuePush(() =>
            {
                FileSyncOperation op;
                if (group.Count == 1)
                    op = FileSyncOperation.PushFile(group[0], DestinationOf(group[0], targetPath), device, App.AppDispatcher);
                else
                    op = FileSyncOperation.SyncBatch(FileOperation.OperationType.Push, group, new(targetPath, FileType.Folder), device, App.AppDispatcher);

                op.Displaced = DisplacedBy(group, targetPath, answers);
                op.SourceFiles = sourceFiles ?? op.SourceFiles;

                return op;
            }, dropEffects);
        }
    }

    private static void OnPushFinished(FileSyncOperation op, FileOperation.OperationStatus status)
    {
        // If operation was cancelled or had failed - don't delete the source, but still perform cleanup
        if (status is FileOperation.OperationStatus.Completed)
        {
            foreach (var (source, target) in op.TransferredItems)
                OnItemPushed(op, source, target);
        }

        // Release the COM reference; op.FilePath is not read again after this cleanup.
        op.FilePath.ShellItem = null!;
    }

    private static void OnItemPushed(FileSyncOperation op, SyncFile source, SyncFile target)
    {
        // An image that came with the file (the new Outlook's thumbnail of it), seeded before the listing would pull one
        ThumbnailService.SeedPushThumbnail(op.Device, source, target);

        // Its image or video data, which the device's media database may lack (or not have yet)
        ThumbnailService.RecordPushedMediaInfo(op.Device, source, target);

        // Every pane listing the folder (and device) the file was pushed to gets it, if not shown yet
        Data.ForEachListingAt(target.ParentPath, op.Device.ID, (instance, _) =>
        {
            if (instance.FileList.DirList?.FileList is { } listing && listing.All(f => f.FullName != target.FullName))
                listing.Add(new(target) { ModifiedTime = source.DateModified });
        });

        if (source.IsDirectory)
            ExplorerTree?.AddCreatedFolder(op.Device.ID, target.FullPath);

        // The status reaches here through the UI thread, by when the op may have released the source's shell item:
        // a folder on disk is opened again by its path
        using var reopened = source.IsDirectory && !source.IsVirtual && Directory.Exists(source.FullPath)
            ? ShellItem.Open(source.FullPath) as ShellFolder
            : null;

        if (source.IsDirectory
            && (reopened ?? source.ShellItem) is ShellFolder shellFolder)
        {
            var empty = FolderHelper.GetEmptySubfoldersRecursively(shellFolder);
            var parentPath = source.FullPath;
            foreach (var folder in empty)
            {
                // A folder in a zip or on a phone has no file system path
                var folderPath = string.IsNullOrEmpty(folder.FileSystemPath) ? folder.ParsingName : folder.FileSystemPath;
                if (string.IsNullOrEmpty(folderPath) || string.IsNullOrEmpty(parentPath))
                    continue;

                string relative = FileHelper.ExtractRelativePath(folderPath, parentPath).Replace('\\', '/');
                _ = ShellFileOperation.TryMakeDir(op.Device, FileHelper.ConcatPaths(target.FullPath, relative));
            }
        }

        // In push we can delete the source once the operation has completed
        if (op.DropEffects is DragDropEffects.Move && op.MayRemovePushed(source))
        {
            try
            {
                if (source.IsDirectory)
                    Directory.Delete(source.FullPath, true);
                else
                    File.Delete(source.FullPath);
            }
            catch
            { }
        }
    }

    // Pull where we know the actual target path
    public static void PullFiles(string targetPath = "")
    {
        Data.RaiseFocusNavigationBox(false);

        if (ActionFlags.IsAppDrive)
        {
            PullPackages(targetPath);
            return;
        }

        // Snapshot before the folder picker — SelectedFiles is a live Where(IsSelected).
        var pullItems = Data.SelectedFiles.ToList();
        if (pullItems.Count == 0)
            return;

        if (string.IsNullOrEmpty(targetPath))
        {
            var picked = PickDestinationFolder(pullItems.Count, pullItems[0].FullName);
            if (picked is null)
                return;

            targetPath = picked;
        }

        PullFiles(targetPath, pullItems, true);
    }

    /// <summary>Asks for a folder to put <paramref name="count"/> items in; null when canceled.</summary>
    private static string? PickDestinationFolder(int count, string firstName)
    {
        var dialog = new CommonOpenFileDialog()
        {
            IsFolderPicker = true,
            Multiselect = false,
            DefaultDirectory = Data.Settings.DefaultFolder,
            Title = count > 1
                ? Strings.Resources.S_ITEM_DESTINATION_PLURAL
                : string.Format(Strings.Resources.S_ITEM_DESTINATION, firstName),
        };

        if (dialog.ShowDialog() != CommonFileDialogResult.Ok)
            return null;

        var targetPath = dialog.FileName;
        if (!Directory.Exists(targetPath) && FileHelper.GetFullName(targetPath) == firstName)
            targetPath = FileHelper.GetParentPath(targetPath);

        return targetPath;
    }

    public static async void PullFiles(string targetPath, IEnumerable<FileClass> pullItems, bool notify = false)
    {
        if (pullItems is null)
            return;

        // Materialize once — callers may pass a live selection query.
        var items = pullItems as IList<FileClass> ?? pullItems.ToList();
        if (items.Count == 0)
            return;

        var match = AdbRegEx.RE_WINDOWS_DRIVE_ROOT().Match(targetPath);
        var invalidFiles = items.Where(f => AdbExplorerConst.INVALID_WINDOWS_ROOT_PATHS.Contains(f.FullName)).ToList();

        if (match.Success && invalidFiles.Count > 0)
        {
            var result = await DialogService.ShowConfirmation(Strings.Plurals.FilesInvalidAtDriveRoot(invalidFiles.Count),
                                                 Strings.Resources.S_WIN_ROOT_ILLEGAL_TITLE,
                                                 primaryText: Strings.Resources.S_SKIP,
                                                 icon: DialogService.DialogIcon.Exclamation,
                                                 error: DialogError.WinRootIllegalPath);

            if (result.Item1 is not Wpf.Ui.Controls.ContentDialogResult.Primary)
                return;

            items = items.Except(invalidFiles).ToList();
            if (items.Count == 0)
                return;
        }

        if (!Directory.Exists(targetPath))
        {
            try
            {
                Directory.CreateDirectory(targetPath);
            }
            catch (Exception e)
            {
                DialogService.ShowMessage(e.Message,
                                          Strings.Resources.S_DEST_ERR,
                                          DialogService.DialogIcon.Critical,
                                          copyToClipboard: true,
                                          error: DialogError.DestinationPathFailed);
                return;
            }
        }

        var outcome = await CopyPasteService.MergeFiles(targetPath, items);
        items = [.. outcome.Items];
        if (items.Count == 0)
            return;

        try
        {
            var ops = await Task.Run(() => GeneratePullOps(
                targetPath,
                items,
                notify,
                outcome.Answers).ToList());
            Data.FileOpQ.AddOperations(ops);
        }
        catch (Exception e)
        {
            DialogService.ShowMessage(e.Message,
                                      Strings.Resources.S_DEST_ERR,
                                      DialogService.DialogIcon.Critical,
                                      copyToClipboard: true,
                                      error: DialogError.DestinationPathFailed);
        }
    }

    /// <param name="modifiedAfter">Pulls only files modified after this device Unix time, or <see langword="null"/> to check every file.</param>
    public static IEnumerable<FileSyncOperation> SilentPullFiles(LogicalDeviceViewModel device, string target, int maxThreads, IEnumerable<string> filesToReplace, long? modifiedAfter, params IEnumerable<FileClass> pullItems)
    {
        maxThreads = Math.Max(1, maxThreads);
        foreach (var item in pullItems)
        {
            if (item.Type is not FileType.Folder)
                continue;

            var syncFile = CopyPasteService.MergeFolderTree(item, target, filesToReplace, device.ID, modifiedAfter);
            if (syncFile.Children.Count == 0)
                continue;

            if (!FilterPullTree(target, syncFile))
                continue;

            var op = FileSyncOperation.PullFile(syncFile, SyncFile.MergeToWindowsPath(syncFile, target), device, App.AppDispatcher);
            op.MaxThreads = maxThreads;

            op.Start();
            yield return op;
        }
    }

    private static IEnumerable<FileSyncOperation> GeneratePullOps(
        string targetPath,
        IEnumerable<FileClass> pullItems,
        bool notify,
        MergeConflicts.MergeAnswers answers)
    {
        var device = Data.ActiveDevice;
        var deviceId = device.ID;
        List<SyncFile> plainSources = [];

        foreach (var item in pullItems)
        {
            // Archive members are each extracted to their own staging, so they aren't batched
            if (ArchivePath.TryParse(item.FullPath, out var archivePath, out var internalPath, deviceId)
                && !string.IsNullOrEmpty(internalPath))
            {
                if (GenerateArchivePullOp(targetPath, item, archivePath, internalPath, notify, device, answers) is { } archiveOp)
                    yield return archiveOp;

                continue;
            }

            var source = item.GetSyncFile(deviceId);
            if (FilterPullTree(targetPath, source, answers, item.FullPath))
                plainSources.Add(source);
        }

        foreach (var group in GroupByParent(plainSources))
        {
            FileSyncOperation op;
            if (group.Count == 1)
                op = FileSyncOperation.PullFile(group[0], SyncFile.MergeToWindowsPath(group[0], targetPath), device, App.AppDispatcher);
            else
                op = FileSyncOperation.SyncBatch(FileOperation.OperationType.Pull, group, new(targetPath, FileType.Folder) { PathType = FilePathType.Windows }, device, App.AppDispatcher);

            op.Displaced = DisplacedBy(group, targetPath, answers);

            if (notify)
                op.WhenCompleted(() => OnPullCompleted(op));

            yield return op;
        }
    }

    private static FileSyncOperation? GenerateArchivePullOp(
        string targetPath,
        FileClass item,
        string archivePath,
        string internalPath,
        bool notify,
        LogicalDeviceViewModel device,
        MergeConflicts.MergeAnswers answers)
    {
        string stagingRoot;
        SyncFile pullSource;
        try
        {
            (stagingRoot, pullSource) = ArchiveExtract.ExtractSelectionAsSyncFile(
                device.ID,
                archivePath,
                internalPath,
                item,
                CancellationToken.None);
        }
        catch (Exception e)
        {
#if !DEPLOY
            DebugLog.PrintLine($"Archive extract for pull failed: {e.Message}");
#endif
            throw;
        }

        var target = SyncFile.MergeToWindowsPath(pullSource, targetPath);

        if (!FilterPullTree(targetPath, pullSource, answers, item.FullPath))
        {
            ArchiveExtract.CleanupStaging(device.ID, stagingRoot);
            return null;
        }

        var fileOp = FileSyncOperation.PullFile(pullSource, target, device, App.AppDispatcher);
        fileOp.Displaced = [.. answers.DisplacedBy(item.FullPath, targetPath)];

        // Keep UI navigation pointing at the archive member, not the temp extract path.
        fileOp.SetArchivePullSource(archivePath, internalPath, stagingRoot, item.FullPath);

        if (notify)
            fileOp.WhenCompleted(() => OnPullCompleted(fileOp));

        return fileOp;
    }

    /// <summary>Drops what needn't be pulled from <paramref name="item"/>'s tree; false when nothing is left.</summary>
    /// <param name="itemPath">The path of the item the answers know it by.</param>
    private static bool FilterPullTree(string targetPath, SyncFile item, MergeConflicts.MergeAnswers? answers = null, string? itemPath = null)
    {
        itemPath ??= item.FullPath;
        if (answers?.SetsOf(itemPath).Conflicts.Count > 0)
            return answers.Filter(itemPath, item, '\\');

        return FileMergeHelper.FilterIdenticalPullTree(item, FileHelper.ConcatPaths(targetPath, FileHelper.WindowsTargetName(item.FullName), '\\'));
    }

    private static void OnPullCompleted(FileSyncOperation op)
        => NativeMethods.RefreshExplorerDirectory(op.TargetFolderPath);
}

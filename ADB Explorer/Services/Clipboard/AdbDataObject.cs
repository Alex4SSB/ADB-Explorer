namespace ADB_Explorer.Services;

/// <summary>
/// A <see cref="VirtualFileDataObject"/> holding files from a device: it prepares their descriptors and the pulls
/// that stream them to the shell, and reports the drag's state to <see cref="CopyPasteService"/>.
/// </summary>
public class AdbDataObject : VirtualFileDataObject
{
    public AdbDataObject(DragDropEffects preferredDropEffect = DragDropEffects.Copy | DragDropEffects.Move)
        : base(preferredDropEffect)
    {
        // Files streamed live from a device don't belong in clipboard history or on the user's other devices
        ExcludeFromClipboardHistory = true;

        // The drag window shows the effect
        UseDefaultDragCursors = false;
    }

    /// <summary>Whether these files were placed on the clipboard, rather than dragged.</summary>
    public bool IsForClipboard { get; private set; }

    /// <summary>Places the files on the clipboard; false when another app holds it.</summary>
    public bool TrySetClipboard(DragDropEffects effect)
    {
        // Before the shell can ask for them
        IsForClipboard = true;
        try
        {
            SetClipboard(effect);
            return true;
        }
        catch (COMException e)
        {
            Log($"SetClipboard failed: {e.Message}");
            return false;
        }
    }

    /// <summary>Drags the files until the drop or a cancel; None when OLE couldn't start the drag.</summary>
    public DragDropEffects TryDoDragDrop(DragDropEffects allowedEffects)
    {
        Data.CopyPaste.BeginOwnDrag();
        try
        {
            return DoDragDrop(allowedEffects);
        }
        catch (COMException e)
        {
            Log($"DoDragDrop failed: {e.Message}");
            return DragDropEffects.None;
        }
        finally
        {
            Data.CopyPaste.EndOwnDrag();
        }
    }

    public IReadOnlyList<FileClass> Files { get; private set; } = [];

    /// <summary>The device <see cref="Files"/> are on.</summary>
    public LogicalDeviceViewModel? Device { get; private set; }

    public List<FileSyncOperation> Operations { get; private set; } = [];

    public void SetAdbDrag(IEnumerable<FileClass> files, LogicalDeviceViewModel device)
    {
        Files = [.. files];
        Device = device;
        var adbDrag = NativeMethods.AdbDragList.Create(device, Files);
        SetData(AdbExplorerConst.ADB_DRAG_FORMAT, adbDrag.Bytes);
    }

    protected override void OnDropDescriptionSet(DropDescription? description)
        => Data.CopyPaste.PostShellDropDescription(description);

    protected override void Log(string message)
    {
#if !DEPLOY
        DebugLog.PrintLine($"{message} (isUIThread={Application.Current?.Dispatcher.CheckAccess()})");
#endif
    }

    protected override void OnCurrentEffectChanged(DragDropEffects effect)
        => Data.CopyPaste.CurrentDropEffect = effect;

    protected override void OnQueryContinueDrag(HRESULT result)
    {
        if (result != HRESULT.S_OK)
        {
            Data.CopyPaste.DragBitmap = null;
            Data.CopyPaste.DragStatus = CopyPasteService.DragState.None;
        }

        Data.CopyPaste.DragResult = result;
    }

    protected override DragDropEffects AdjustFeedbackEffect(DragDropEffects effect)
    {
        // When content is illegal for Windows, or user attempts to create a link - display 🚫
        if (!Data.CopyPaste.MouseWithinApp
            && (DragModifiers.HasFlag(DragDropKeyStates.AltKey) || !IsContentIncluded))
            return DragDropEffects.None;

        return effect;
    }

    public static AdbDataObject? PrepareTransfer(IEnumerable<Package> packages)
    {
        Data.FileActions.IsSelectionIllegalOnWindows =
        Data.FileActions.IsSelectionConflictingNames = false;

        CopyPasteService.ClearTempFolder();

        var source = Data.Active;
        var device = source.Device ?? Data.ActiveDevice;
        if (device is null)
            return null;

        AdbDataObject vfdo = new(DragDropEffects.Copy);

        var packageList = packages.ToList();
        var files = FileHelper.GetFilesFromTree(FileHelper.GetFolderTree(packageList.Select(p => p.Path), false, Data.DeviceCts.Token, device.ID)).ToList();

        // Stamp parsed launcher icons onto the transfer files so any DragImage path prefers them
        // over the generic APK shell placeholder.
        foreach (var package in packageList)
        {
            if (package.Icon is null)
                continue;

            foreach (var file in files)
            {
                if (string.Equals(file.FullPath, package.Path, StringComparison.Ordinal)
                    || string.Equals(file.FullName, FileHelper.GetFullName(package.Path), StringComparison.Ordinal))
                {
                    file.ApplyApkIcon(package.Icon);
                }
            }

            // Single-APK packages: also stamp the sole top-level file when paths differ (apex, splits).
            if (files.Count == 1 && packageList.Count == 1)
                files[0].ApplyApkIcon(package.Icon);
        }

        vfdo.Operations = CreateShellPulls(vfdo, [.. files.Select(f => f.PrepareDescriptors(vfdo, true, device, source))], device, App.AppDispatcher);
        vfdo.SetFileDescriptors(files.SelectMany(f => f.Descriptors ?? []));
        vfdo.SetAdbDrag(files, device);
        Data.CopyPaste.SelfTransfer = vfdo;

        return vfdo;
    }

    public static AdbDataObject? PrepareTransfer(IEnumerable<FileClass> files,
                                                 DragDropEffects preferredEffect = DragDropEffects.Copy)
    {
        // A refresh can clear the selection between opening a menu and choosing Cut or Copy
        var fileList = files.ToList();
        if (fileList.Count == 0)
            return null;

        CopyPasteService.ClearTempFolder();

        var source = Data.Active;
        var device = source.Device ?? Data.ActiveDevice;
        if (device is null)
            return null;

        var actions = source.Actions;
        var selectedFiles = source.SelectedFiles;
        // With names substituted, these only rename the copies, and the content is included
        var illegalOnWindows = !FileHelper.FileNameLegal(selectedFiles, RenameTarget.Windows);
        var illegalNaming = !actions.IsRecycleBin
            && !actions.IsAppDrive
            && !FileHelper.FileNameLegal(selectedFiles, RenameTarget.RestrictedNaming);
        FileActionLogic.SetSelectionNaming(actions, selectedFiles, illegalOnWindows, illegalNaming);

        // Search results keep their folders in Windows, below the one that holds them all
        actions.IsSelectionConflictingNames = selectedFiles.Select(f => actions.IsSearchMode ? f.FullPath : f.FullName)
            .Distinct(StringComparer.InvariantCultureIgnoreCase)
            .Count() != selectedFiles.Count();

        AdbDataObject vfdo = new(preferredEffect);

        Data.SearchTransferParent = actions.IsSearchMode
            ? FileHelper.GetSearchTransferParent(fileList)
            : null;

        var includeContent =
            preferredEffect is not DragDropEffects.Link
            && !actions.IsSelectionIllegalOnWindows
            && !actions.IsSelectionIllegalNaming
            && !actions.IsSelectionConflictingNames
            && !actions.IsRecycleBin;

        if (includeContent)
        {
            Data.RuntimeSettings.MainCursor = Cursors.AppStarting;
            var fileSnapshot = fileList;
            Task.Run(() =>
            {
                // Prepare file ops recursively for folders
                return CreateShellPulls(vfdo, [.. fileSnapshot.Select(f => f.PrepareDescriptors(vfdo, true, device, source))], device, App.AppDispatcher);
            }).ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
#if !DEPLOY
                    DebugLog.PrintLine($"PrepareDescriptors failed: {t.Exception?.GetBaseException().Message}");
#endif
                    App.SafeInvoke(() => Data.RuntimeSettings.MainCursor = Cursors.Arrow);
                    return;
                }

                App.SafeInvoke(() =>
                {
                    var descriptors = fileSnapshot
                        .Where(f => f.Descriptors is not null)
                        .SelectMany(f => f.Descriptors!)
                        .ToList();

                    vfdo.SetFileDescriptors(descriptors);
                    // Refresh self clipboard/drag UI now that real descriptors exist.
                    if (Data.CopyPaste.IsAndroid)
                        Data.CopyPaste.UpdateSelfVFDO(Data.CopyPaste.IsDrag);

                    Data.RuntimeSettings.MainCursor = Cursors.Arrow;
                });

                vfdo.Operations = t.Result;
            });

            // Announced, but refused until the descriptors are ready, even when every file is known now:
            // File Explorer reads a clipboard's contents to memory as soon as they're readable
            vfdo.SetFileDescriptorsPending();
        }
        else // When the selection is illegal for Windows
        {
            // Next we provide the real file descriptors and file contents.
            // File Explorer isn't supposed to use them, but since it's already implemented,
            // might as well leave it for any other app to use.
            fileList.ForEach(f => f.PrepareDescriptors(vfdo, false, device, source));
            vfdo.SetFileDescriptors(fileList.SelectMany(f => f.Descriptors ?? []), false);
        }

        // Finally we provide the ADB drag data, which only we recongize
        vfdo.SetAdbDrag(fileList, device);
        Data.CopyPaste.SelfTransfer = vfdo;

        return vfdo;
    }

    /// <summary>
    /// The ops the shell's streams are pulled through: one per group of items sharing a parent, as with a regular pull.
    /// An item staged out of an archive has a staging of its own to clean up, so an op of its own.
    /// </summary>
    internal static List<FileSyncOperation> CreateShellPulls(VirtualFileDataObject vfdo, IReadOnlyList<FileClass.ShellPullItem> items, LogicalDeviceViewModel device, Dispatcher dispatcher)
    {
        // Unused, as the files go to the shell; the op shows its destination as Windows
        SyncFile target = new(Data.RuntimeSettings.TempDragPath, AbstractFile.FileType.Folder) { PathType = AbstractFile.FilePathType.Windows };
        List<(FileSyncOperation Op, List<FileClass.ShellPullItem> Items)> groups = [];

        foreach (var item in items.Where(i => i.StagingRoot is not null))
        {
            var op = FileSyncOperation.PullFile(item.Source, target, device, dispatcher);
            op.SetArchivePullSource(item.ArchivePath!, item.InternalPath!, item.StagingRoot!, item.File.FullPath);
            groups.Add((op, [item]));
        }

        foreach (var group in items.Where(i => i.StagingRoot is null).GroupBy(i => i.Source.ParentPath))
        {
            List<FileClass.ShellPullItem> members = [.. group];

            FileSyncOperation op;
            if (members.Count == 1)
                op = FileSyncOperation.PullFile(members[0].Source, target, device, dispatcher);
            else
                op = FileSyncOperation.SyncBatch(FileOperation.OperationType.Pull, [.. members.Select(m => m.Source)], target, device, dispatcher);

            groups.Add((op, members));
        }

        foreach (var (op, members) in groups)
        {
            op.StreamToShell(members.SelectMany(m => m.StreamOrder));
            vfdo.OperationCompleted += (_, hResult) => op.EndShellStream(hResult == HRESULT.S_OK);

            foreach (var member in members)
                member.File.AttachShellPull(op);
        }

        return [.. groups.Select(g => g.Op)];
    }
}

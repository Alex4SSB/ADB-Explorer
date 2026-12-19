using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

internal static partial class FileActionLogic
{
    public static void ClearExplorer(bool clearDevice = true)
    {
        App.SafeInvoke(() =>
        {
            Data.DirList?.FileList?.Clear();
            Data.Packages.Clear();
            Data.SelectedFiles = [];
            Data.SelectedPackages = [];

            Data.FileActions.PushFilesFoldersEnabled =
            Data.FileActions.PullEnabled =
            Data.FileActions.DeleteEnabled =
            Data.FileActions.BackupPackageEnabled =
            Data.FileActions.RenameEnabled =
            Data.FileActions.HomeEnabled =
            Data.FileActions.NewEnabled =
            Data.FileActions.PasteEnabled =
            Data.FileActions.IsUninstallVisible.Value =
            Data.FileActions.CutEnabled =
            Data.FileActions.CopyEnabled =
            Data.FileActions.IsExplorerVisible =
            Data.FileActions.IsSearchMode =
            Data.FileActions.PackageActionsEnabled =
            Data.FileActions.IsCopyItemPathEnabled =
            Data.FileActions.UpdateModifiedEnabled =
            Data.FileActions.IsFollowLinkEnabled =
            Data.RuntimeSettings.IsExplorerLoaded =
            Data.FileActions.ParentEnabled = false;

            Data.FileActions.IsCutPasteDeleteVisible.Value = true;
            Data.FileActions.IsPullCopyVisible.Value = true;
            Data.FileActions.IsPasteVisible.Value = true;

            Data.FileActions.IsAppDrive = false;
            Data.FileActions.IsRecycleBin = false;
            Data.FileActions.IsArchive = false;
            Data.FileActions.IsTemp = false;

            Data.FileActions.ExplorerFilter = "";

            if (clearDevice)
            {
                // Only this device's names - the cache is shared by every tab's device.
                var deviceId = Data.ActiveDevice?.ID;
                foreach (var key in Data.CurrentDisplayNames.Keys.Where(key => key.DeviceId == deviceId).ToList())
                    Data.CurrentDisplayNames.Remove(key);

                Data.CurrentPath = "";
                Data.DirList?.ClearCurrentLocation();
                Data.RaiseClearNavigationBox();

                // Nothing else ever nulls this out, so UpdateFileActions() below would otherwise
                // keep resolving the stale, disconnected device instead of falling back to
                // DevicesObject.Current (correctly null here) - e.g. leaving PushPackageEnabled on.
                Data.Files.Device = null;

                UpdateFileActions();
            }
        });

        Data.RequestExplorer(ExplorerRequest.FilterActions);
    }

    public static void UpdateFileActions() => UpdateFileActions(Data.Files);

    public static void UpdateFileActions(FileList list)
    {
        // First, so the explorer's own update leaves the shared context-menu state as its own.
        if (ReferenceEquals(list, Data.Files))
            UpdateSelectedDriveActions();

        using (Data.Use(list))
            UpdateFileActionsCore(list);
    }

    /// <summary>The drive selected in the drive view, as its tree node's list; key gestures act on it.</summary>
    internal static FileList? SelectedDriveList { get; private set; }

    /// <summary>The tree node a drive card's context menu, drop and key gestures act through, following the tree's rules.</summary>
    internal static NavigationTreeNode? DriveTreeNode(DriveViewModel drive)
        => ExplorerTree?.FindDriveNode(drive);

    /// <summary>The tree's context target, which tree-only actions (new folder, open in new tab, saved locations) act on.</summary>
    internal static void SetTreeContextTarget(NavigationTreeNode? node)
        => ExplorerTree?.SetContextTarget(node);

    private static void UpdateSelectedDriveActions()
    {
        SelectedDriveList = null;

        // The trash card keeps its own delete handling (SelectedTrashDrive).
        if (!Data.FileActions.IsDriveViewVisible
            || Data.RuntimeSettings.SelectedDrive is not { Type: not AbstractDrive.DriveType.Trash } drive
            || DriveTreeNode(drive) is not { } node
            || FileList.FromTreeNode(node) is not { } list)
            return;

        using (Data.Use(list))
            UpdateFileActionsCore(list);

        SelectedDriveList = list;
    }

    /// <summary>The shared <see cref="FileActionContext"/>, filled from a Windows app file list.</summary>
    private sealed class ActionContext : FileActionContext
    {
        public FileList List { get; }
        public FileActionsEnable Actions { get; }
        public IEnumerable<FileClass> SelectedFiles { get; }
        public FileClass? SelectedFile { get; }

        public ActionContext(FileList list)
        {
            List = list;
            Actions = list.Actions;
            SelectedFiles = list.SelectedFiles ?? [];
            SelectedFile = SelectedFiles.Count() == 1 ? SelectedFiles.First() : null;
            var selectedPackages = list.SelectedPackages ?? [];
            var device = list.Device ?? Data.DevicesObject?.Current;
            var deviceId = device?.ID ?? "";

            Selection = [.. SelectedFiles];
            HasPackageSelection = selectedPackages.Any();
            SinglePackageSelected = selectedPackages.Count() == 1;

            IsAppDrive = Actions.IsAppDrive;
            IsRecycleBin = Actions.IsRecycleBin;
            IsFolderFilter = Actions.IsFolderFilter;
            IsSearchMode = Actions.IsSearchMode || IsFolderFilter;
            IsExplorerVisible = Actions.IsExplorerVisible;
            IsDriveViewVisible = Actions.IsDriveViewVisible;
            IsTreeList = !ReferenceEquals(list, Data.Files);
            EnableApk = Data.Settings.EnableApk;
            Device = device;
            HasRoot = HasRootShell;
            FuseProtectedRoot = SelectionIsFuseProtectedAndroidRoot;

            ListingPath = list.DirList?.CurrentPath ?? list.Path;
            IsArchiveFallback = Actions.IsArchive;
            CanWriteOverride = list.CanWrite;
            SearchOriginCanWrite = Data.SearchOriginCanWrite;
            LocationCanWrite = list.DirList?.CurrentLocation?.CanWriteLocation == true;
            CanPasteIntoTar = device is not null && ArchiveHelper.CanPasteIntoArchive(list.Path ?? "", deviceId);

            IsSelectedPasteTarget = SelectedFile is not null && ArchiveHelper.IsPasteTargetContainer(SelectedFile, deviceId);
            IsSelectedTargetModifiable = IsSelectedPasteTarget && IsModifiable(SelectedFile!, device);

            var allSelectedAreCut = Data.CopyPaste.IsExactly(Selection,list.Device ?? ActionDevice);

            CutIsMove = allSelectedAreCut && Data.CopyPaste.PasteState is DragDropEffects.Move;
            CutIsCopy = allSelectedAreCut && Data.CopyPaste.PasteState is DragDropEffects.Copy;
            CutIsLink = allSelectedAreCut && Data.CopyPaste.PasteState is DragDropEffects.Link;

            ForbidNew = list.ForbidNew;
            ForbidDestructive = list.ForbidDestructive;
            HasDirList = list.DirList is not null;

            Derive();
        }

        private static bool IsModifiable(FileClass selected, LogicalDeviceViewModel? device)
        {
            if (device is null)
                return false;

            var path = selected.IsLink ? selected.LinkTarget : selected.FullPath;
            path = ArchiveHelper.ResolvePasteTargetPath(path, device.ID);

            return DriveHelper.IsModificationAllowedAt(path, device.ID);
        }
    }

    private static void UpdateFileActionsCore(FileList list)
    {
        var context = new ActionContext(list);

        UpdateSelectionState(context);
        UpdatePackageActions(context);
        UpdateNavigationActions(context);
        FileActionRules.ApplyCreate(context, context.Actions);
        UpdateDeleteActions(context);
        UpdateTransferActions(context);
        UpdateArchiveActions(context);
        ApplyListRestrictions(context);

        if (!Data.CopyPaste.IsDrag && !context.IsTreeList)
            Data.RequestExplorer(ExplorerRequest.FilterActions);
    }

    private static void UpdateSelectionState(ActionContext c)
    {
        var actions = c.Actions;
        var selectedFiles = c.SelectedFiles;

        FileActionRules.ApplySelection(c, actions);
        actions.IsSingleFolder = !c.IsRecycleBin && c.SelectedFile is not null && CanEnterSelection(c.SelectedFile);

        var illegalOnWindows = c.HasFileSelection
            && !FileHelper.FileNameLegal(selectedFiles, RenameTarget.Windows);

        var illegalNaming = !c.IsRecycleBin
            && !c.IsAppDrive
            && !c.IsArchive
            && c.HasFileSelection
            && !FileHelper.FileNameLegal(selectedFiles, RenameTarget.RestrictedNaming);

        SetSelectionNaming(actions, selectedFiles, illegalOnWindows, illegalNaming);
    }

    /// <summary>
    /// With names substituted, names Windows or a restricted drive refuses only rename the copies, so they don't block;
    /// a Windows drive root still refuses its own reserved names, which nothing stands in for.
    /// </summary>
    internal static void SetSelectionNaming(FileActionsEnable actions, IEnumerable<FileClass> selectedFiles, bool illegalOnWindows, bool illegalNaming)
    {
        var substitute = FileHelper.SubstitutesIllegalNames;
        actions.IsSelectionIllegalOnWindows = illegalOnWindows && !substitute;
        actions.IsSelectionIllegalNaming = illegalNaming && !substitute;
        actions.IsSelectionRenamedOnTarget = substitute && (illegalOnWindows || illegalNaming);

        if (substitute)
            actions.IsSelectionIllegalOnWinRoot = selectedFiles.Any(f => AdbExplorerConst.INVALID_WINDOWS_ROOT_PATHS.Contains(f.FullName));
        else
            actions.IsSelectionIllegalOnWinRoot = selectedFiles.Any() && !FileHelper.FileNameLegal(selectedFiles, RenameTarget.WinRoot);
    }

    private static void UpdatePackageActions(ActionContext c)
    {
        var actions = c.Actions;

        FileActionRules.ApplyPackages(c, actions);
        actions.IsApkWebSearchEnabled = actions.IsOpenApkLocationEnabled
            && !string.IsNullOrEmpty(Data.RuntimeSettings.DefaultBrowserPath);
    }

    private static void UpdateNavigationActions(ActionContext c)
    {
        var actions = c.Actions;

        FileActionRules.ApplyNavigation(c, actions);
        UpdateNavRefreshActionState();

        NavigationTreeNode? treeNode = c.IsTreeList ? ExplorerTree?.ContextTarget : null;

        if (treeNode is not null)
            actions.IsOpenInNewTabEnabled = c.Device is not null && !treeNode.IsTemp && !treeNode.IsInEditMode;
        else if (c.Device is not null && !c.IsRecycleBin)
            actions.IsOpenInNewTabEnabled = GetNewTabPath(GetNewTabItem(c.List), c.Device, c.IsAppDrive, c.IsArchive, c.IsSearchMode) is not null;
        else
            actions.IsOpenInNewTabEnabled = false;

        // A tree node's list (drives included) has the node as its one selected folder
        actions.IsOpenInWindowsExplorerEnabled = GetWindowsExplorerPath(c.List, c.Device, c.IsExplorerFolder) is not null;
    }

    private static void UpdateDeleteActions(ActionContext c)
    {
        var actions = c.Actions;

        if (c.IsRecycleBin)
        {
            if (c.HasFileSelection)
                TrashHelper.EnableRecycleButtons(c.SelectedFiles);
            else if (c.List.DirList?.FileList is { } recycleFiles)
                TrashHelper.EnableRecycleButtons(recycleFiles);
            else
            {
                var count = TrashHelper.EnsureRecycleCount(c.Device, c.List.CurrentDrive as VirtualDriveViewModel);
                actions.DeleteEnabled = count > 0;
                actions.RestoreEnabled = false;
            }
        }
        else if (SelectedTrashDrive() is { ItemsCount: > 0 })
        {
            actions.DeleteEnabled = true;
            actions.RestoreEnabled = false;
        }
        else
            FileActionRules.ApplyDelete(c, actions);

        if (c.IsRecycleBin)
        {
            var recycleDelete = c.HasFileSelection
                ? Strings.Resources.S_PERM_DEL
                : Strings.Resources.S_EMPTY_TRASH;
            actions.DeleteDescription.Value = recycleDelete;
            actions.ContextDeleteDescription.Value = recycleDelete;
        }
        else if (IsTrashDriveSelectedInDriveView())
        {
            actions.DeleteDescription.Value = Strings.Resources.S_EMPTY_TRASH;
            actions.ContextDeleteDescription.Value = Strings.Resources.S_EMPTY_TRASH;
        }
        else
        {
            actions.DeleteDescription.Value = Strings.Resources.S_DELETE_ACTION;
            actions.ContextDeleteDescription.Value =
                c.IsArchive || Keyboard.Modifiers is ModifierKeys.Shift
                    ? Strings.Resources.S_PERM_DEL
                    : Strings.Resources.S_DELETE_ACTION;
        }

        actions.RestoreDescription.Value = c.IsRecycleBin && !c.HasFileSelection
            ? Strings.Resources.S_RESTORE_ALL
            : Strings.Resources.S_RESTORE_ACTION;
    }

    private static void UpdateTransferActions(ActionContext c)
    {
        var actions = c.Actions;
        var selectedFile = c.SelectedFile;

        FileActionRules.ApplyTransfers(c, actions);
        IsPasteEnabled();

        // The context menu names what it acts on, so a tree node's or drive's menu shows its own text.
        if (ReferenceEquals(c.List, Data.Active))
        {
            Data.FileActions.ContextPullDescription.Value = actions.PullDescription.Value;
            Data.FileActions.ContextPushDescription.Value = actions.PushDescription.Value;
        }

        // Search results have no folder of their own to link into.
        string? pasteLinkTarget;
        if (!c.HasFileSelection)
            pasteLinkTarget = c.IsSearchMode ? null : c.List.Path;
        else if (selectedFile is { IsDirectory: true })
            pasteLinkTarget = selectedFile.IsLink ? selectedFile.LinkTarget : selectedFile.FullPath;
        else
            pasteLinkTarget = null;

        actions.IsPasteLinkEnabled = !c.IsAppDrive
            && !c.IsRecycleBin
            && !c.List.ForbidPaste
            && pasteLinkTarget is not null
            && Data.CopyPaste.Files.Length == 1
            && Data.CopyPaste.IsSelf
            && Data.CopyPaste.PasteState is DragDropEffects.Copy or DragDropEffects.Link
            && IsSymlinkPasteAllowed(pasteLinkTarget);
    }

    private static void UpdateArchiveActions(ActionContext c)
    {
        var actions = c.Actions;

        var clipboardIsSelectedArchiveContents = IsClipboardContentsOfSelectedArchive();
        actions.IsCopyContentsEnabled =
            TryGetSelectedNavigableArchive(out _)
            && !clipboardIsSelectedArchiveContents;

        actions.IsExtractHereEnabled =
            (CanExtractSelectedArchiveHere() && !clipboardIsSelectedArchiveContents)
            || CanExtractClipboardArchiveHere();

        var tarAvailable = c.Device is not null
            && ShellCommands.TarExists(c.Device.ID);

        actions.IsCompressToEnabled.Value = actions.NewEnabled
            && !c.IsArchive
            && tarAvailable;
        actions.IsCompressToContextEnabled = actions.IsCompressToEnabled
            && c.HasFileSelection;

        // Compress-to commands act on Data.Active, so its device decides the shared format flags.
        if (c.Device is not null && ReferenceEquals(c.List, Data.Active))
        {
            FileActionsEnable.IsTarGzSupported.Value = ShellCommands.CanCreateTar(c.Device.ID, TarCompression.Gzip);
            FileActionsEnable.IsTarBz2Supported.Value = ShellCommands.CanCreateTar(c.Device.ID, TarCompression.Bzip2);
            FileActionsEnable.IsTarXzSupported.Value = ShellCommands.CanCreateTar(c.Device.ID, TarCompression.Xz);
            FileActionsEnable.IsTarZstSupported.Value = ShellCommands.CanCreateTar(c.Device.ID, TarCompression.Zstd);
        }

        actions.BackupPackageEnabled = c.IsAppDrive
            && c.HasPackageSelection
            && tarAvailable
            && c.IsNotRecovery;
    }

    private static void ApplyListRestrictions(ActionContext c)
    {
        FileActionRules.ApplyListRestrictions(c, c.Actions);

        Data.FileActions.IsContextNewFileVisible.Value = !c.IsTreeList;
        Data.FileActions.IsContextNewArchiveVisible.Value = !c.IsTreeList && Data.FileActions.IsCompressToEnabled;

        if (c.IsTreeList)
            Data.FileActions.ContextDeleteDescription.Value = c.Actions.ContextDeleteDescription.Value;
    }

    private static void UpdateNavRefreshActionState()
    {
        if (Data.FileActions.IsSearchMode && Data.FileActions.ListingInProgress)
        {
            Data.FileActions.NavRefreshDescription.Value = string.Format(
                Strings.Resources.S_MENU_STOP_LOADING,
                SearchStopPathLabel());
            Data.FileActions.NavRefreshIcon.Value = new BaseIcon(AppIcon.Dismiss, 16);
        }
        else
        {
            Data.FileActions.NavRefreshDescription.Value = Strings.Resources.S_MENU_REFRESH;
            Data.FileActions.NavRefreshIcon.Value = new BaseIcon(AppIcon.Refresh, 16);
        }
    }

    private static string SearchStopPathLabel()
    {
        var root = Data.SearchOriginPath;
        if (string.IsNullOrEmpty(root))
            return Data.FileActions.ExplorerFilter ?? "";

        return Data.CurrentDisplayNames.TryGetValue((Data.ActiveDevice?.ID, root), out var displayName)
            ? displayName
            : FileHelper.GetFullName(root);
    }
}

using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Helpers;
using ADB_Explorer.Platform;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class ExplorerPaneViewModel
{
    /// <inheritdoc cref="MainViewModel.Prompts"/>
    public IUserPrompts? Prompts => _host.Prompts;

    /// <inheritdoc cref="MainViewModel.CopyPaste"/>
    public CopyPasteServiceBase CopyPaste => _host.CopyPaste;

    /// <inheritdoc cref="MainViewModel.ClipboardItems"/>
    public IReadOnlyList<FileItem> ClipboardItems => _host.ClipboardItems;

    /// <summary>How many items wait for a paste, shown next to Paste as in the Windows app; empty without any.</summary>
    public string CutItemsCount => CopyPaste.HasClipboardFiles ? $"{CopyPaste.Files.Length}" : "";

    private void SetClipboard(IReadOnlyList<FileItem> items, ClipboardEffect effect) => _host.SetClipboard(SelectedDevice, items, effect);

    /// <summary>The window's clipboard changed: what Paste and Cut show follows it in every pane.</summary>
    internal void OnClipboardChanged()
    {
        OnPropertyChanged(nameof(CutItemsCount));
        UpdateFileActions();
    }

    private bool IsFolderOpen => !IsDrivesView && SelectedDevice is not null && !IsBusy;

    /// <summary>Which file actions apply, by the rules the Windows app uses.</summary>
    public FileActionsEnableBase Actions { get; } = new();

    /// <summary>Fills <see cref="Actions"/> from the selection, location and clipboard, then refreshes the commands.</summary>
    private void UpdateFileActions()
    {
        var scope = _scope;
        var device = ActionDevice;
        var folderOpen = scope is not null || IsFolderOpen;
        // Apps aren't files to the shared rules: they read the package selection instead
        var appDrive = scope is null && IsAppDrive;
        var packageCount = appDrive ? ActionItems.Count(i => i.Package is not null) : 0;
        List<FileClassBase> selection = appDrive ? [] : [.. ActionItems.Select(i => i.File).OfType<FileClassBase>()];
        var single = selection is [{ IsDirectory: true } folder] ? folder : null;

        var clipboardIsSelection = CopyPaste.IsExactly(selection, device);

        // Search results act as the Windows app's: no new items or pasting into the results, Open file location instead
        var searching = scope is null && IsSearchLike;
        var listingCanWrite = folderOpen && _lister?.CurrentPath == CurrentPath && _lister.CurrentLocation?.CanWriteLocation == true;

        // A tar is changed by extracting and repacking it, where the device has the tools
        var listingPath = folderOpen ? _scope?.ParentPath ?? CurrentPath : null;
        var editableArchive = listingPath is not null && device is not null && ArchiveEditing.CanEditInside(listingPath, device.ID);
        if (editableArchive)
            listingCanWrite = !DrivePaths.GetRestrictions(ArchivePath.GetArchivePath(listingPath!, device!.ID), device).ReadOnly;

        var context = new FileActionContext
        {
            Selection = selection,
            IsExplorerVisible = folderOpen,
            IsDriveViewVisible = IsDrivesView && device is not null,
            EnableApk = CoreData.Settings.EnableApk,
            Device = device,
            HasRoot = device?.Root is RootStatus.Enabled,
            ListingPath = listingPath,
            LocationCanWrite = scope?.CanWrite ?? listingCanWrite,
            CanPasteIntoTar = editableArchive,
            IsSelectedPasteTarget = single is not null,
            IsSelectedTargetModifiable = single is not null && !DrivePaths.GetRestrictions(single.FullPath, device).ReadOnly,
            CutIsMove = clipboardIsSelection && CopyPaste.PasteEffect is ClipboardEffect.Move,
            CutIsCopy = clipboardIsSelection && CopyPaste.PasteEffect is ClipboardEffect.Copy,
            HasDirList = folderOpen,
            IsRecycleBin = scope?.IsRecycleBin ?? IsRecycleBin,
            IsAppDrive = appDrive,
            HasPackageSelection = packageCount > 0,
            SinglePackageSelected = packageCount == 1,
            IsSearchMode = searching,
            IsFolderFilter = scope is null && IsFolderFilter,
            SearchOriginCanWrite = searching && Files.SearchOriginCanWrite,
        }.Derive();

        FileActionRules.ApplyAll(context, Actions);

        // The shared rules leave the recycle bin's own to the app
        Actions.IsRecycleBin = context.IsRecycleBin;
        Actions.RestoreEnabled = context.IsRecycleBin && RestoreSource().Any(IsRestorable);

        // As in the Windows app, Delete with nothing selected in the bin empties it; so does the bin's own menu
        if (context.IsRecycleBin && scope is null)
            Actions.DeleteEnabled = RestoreSource().Count > 0;
        else if (scope is { IsRecycleBin: true, Items.Count: 0 })
            Actions.DeleteEnabled = TrashDrive(scope.Device) is { ItemsCount: > 0 };
        else if (IsBinCardSelected && SelectedDevice is { } binDevice)
            Actions.DeleteEnabled = TrashDrive(binDevice) is { ItemsCount: > 0 };

        // Items of this device into a writable folder, not into themselves or back where they were cut from
        Actions.PasteEnabled = folderOpen
            && context.IsWritable
            && context.ArchiveAllowsModify
            && CopyPaste.HasClipboardFiles
            && CopyPaste.IsFromDevice(device)
            && !CopyPaste.IsPasteIntoSource(ActionFolder, device)
            && (!searching || single is not null);

        // Files copied in another app are pushed: from this computer to any device
        if (_host.SystemClipboardFiles.Count > 0)
            Actions.PasteEnabled = folderOpen && context.IsWritable && context.ArchiveAllowsModify && !appDrive && (!searching || single is not null);

        // Drives and saved locations in the tree aren't deleted, renamed or moved from their menu, as in the Windows app
        if (scope is not null)
        {
            if (scope.ForbidDestructive)
            {
                Actions.RenameEnabled = Actions.CutEnabled = false;

                // The bin's own menu keeps Delete, which empties it
                if (scope is not { IsRecycleBin: true, Items.Count: 0 })
                    Actions.DeleteEnabled = false;
            }

            if (scope.ForbidPaste)
                Actions.PasteEnabled = false;

            if (scope.ForbidNew)
                Actions.ContextNewEnabled = Actions.NewEnabled = false;
        }

        // Busy means a listing or an operation is running; nothing acts on the old rows meanwhile
        if (IsBusy)
        {
            Actions.CutEnabled = Actions.CopyEnabled = Actions.RenameEnabled = Actions.DeleteEnabled = Actions.RestoreEnabled = false;
            Actions.IsCopyItemPathEnabled = false;
        }

        Actions.NotifyAllChanged();
        NewFolderCommand.NotifyCanExecuteChanged();
        NewFileCommand.NotifyCanExecuteChanged();
        CopyItemPathCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        CutCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged();
        PullCommand.NotifyCanExecuteChanged();
        PushFoldersCommand.NotifyCanExecuteChanged();
        PushFilesCommand.NotifyCanExecuteChanged();
        PushPackagesCommand.NotifyCanExecuteChanged();
        InstallPackagesCommand.NotifyCanExecuteChanged();
        UninstallPackagesCommand.NotifyCanExecuteChanged();
        BackupPackagesCommand.NotifyCanExecuteChanged();
        OpenApkLocationCommand.NotifyCanExecuteChanged();
        SearchApkOnWebCommand.NotifyCanExecuteChanged();
        CopyLinkCommand.NotifyCanExecuteChanged();
        PasteLinkCommand.NotifyCanExecuteChanged();
        FollowLinkCommand.NotifyCanExecuteChanged();
        UpdateModifiedCommand.NotifyCanExecuteChanged();
        CopyAsImageCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value) => UpdateFileActions();

    private bool CanCreate() => Actions.NewEnabled;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task NewFolder() => NewItem(isFolder: true);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task NewFile() => NewItem(isFolder: false);

    /// <summary>
    /// In the open folder, as the Windows app: a placeholder row on top, named inline, created on commit.
    /// From the tree's menu (another folder), the name is asked for.
    /// </summary>
    private async Task NewItem(bool isFolder)
    {
        if (ActionDevice is not { } device)
            return;

        var defaultName = isFolder ? Strings.Resources.S_NEW_FOLDER : Strings.Resources.S_NEW_ITEM;

        if (_scope is null)
        {
            var name = UniqueName(defaultName);
            var type = isFolder ? AbstractFile.FileType.Folder : AbstractFile.FileType.File;
            var kind = isFolder ? FileKind.Folder : FileKind.File;
            var item = new FileItem(name, ChildPath(CurrentPath, name), kind, type, null, null) { IsTemp = true };

            _listing.Insert(0, item);
            Items.Insert(0, item);
            Prompts?.SelectOnly(item);
            StartRename(item);

            return;
        }

        if (Prompts is null)
            return;

        // Read before the prompt, which the menu's scope may not outlast
        var folder = ActionFolder;
        var asked = await Prompts.AskTextAsync(defaultName, defaultName, isFolder ? Strings.Resources.S_NEW_FOLDER : Strings.Resources.S_MENU_NEW);
        if (asked is null)
            return;

        // The tree node's folder isn't listed; an existing name would be taken over silently (mkdir -p, touch)
        var existing = await FolderNames(device, folder, null);
        if (ValidateNewName(asked, null, existing) is not { } valid)
            return;

        var target = ChildPath(folder, valid);
        await RunAsync(() => isFolder ? DeviceFileCommands.MakeDirs(device.ID, [target]) : DeviceFileCommands.MakeFile(device.ID, target));
    }

    /// <summary>The selected items' paths, one per line, or the open folder's without a selection.</summary>
    [RelayCommand(CanExecute = nameof(CanCopyItemPath))]
    private async Task CopyItemPath()
    {
        if (Prompts is null)
            return;

        var paths = ActionItems.Count > 0 ? ActionItems.Select(i => i.FullPath) : [ActionFolder];
        await Prompts.CopyTextAsync(string.Join(Environment.NewLine, paths));
    }

    [RelayCommand]
    private void SelectAll() => Prompts?.ChangeSelection(SelectionChange.All);

    [RelayCommand]
    private void SelectNone() => Prompts?.ChangeSelection(SelectionChange.None);

    [RelayCommand]
    private void InvertSelection() => Prompts?.ChangeSelection(SelectionChange.Invert);

    /// <summary>Renames inline in the list; from the tree's menu, asks for the name.</summary>
    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task Rename()
    {
        if (ActionDevice is not { } device || ActionItems is not [var item])
            return;

        if (_scope is null)
        {
            // F2 again leaves the edit, keeping the name as typed, as in the Windows app
            if (item.Rename.IsActive)
                RenameRequested?.Invoke(item, RenameEnd.Commit);
            else
                StartRename(item);

            return;
        }

        if (Prompts is null)
            return;

        var name = await Prompts.AskTextAsync(Strings.Resources.S_MENU_RENAME, item.Name, Strings.Resources.S_MENU_RENAME);
        if (name is null || name == item.Name)
            return;

        // The tree node's parent isn't listed, and mv would replace a taken name (or move a folder into it)
        var siblings = await FolderNames(device, ParentPath(item.FullPath) ?? CurrentPath, null);
        if (ValidateNewName(name, item, siblings) is not { } valid)
            return;

        await RenameOnDevice(device, item, valid);
    }

    private Task RenameOnDevice(LogicalDeviceViewModel device, FileItem item, string name)
    {
        var target = ChildPath(ParentPath(item.FullPath) ?? CurrentPath, name);
        if (ArchivePath.TryParse(item.FullPath, out var archive, out var inside, device.ID) && inside.Length > 0)
            return RunDeviceOperation(device, FileOperationBase.OperationType.Rename, Strings.Resources.S_MENU_RENAME, [item], archive,
                token => ArchiveEditing.RenameTarMember(device.ID, archive, inside, ArchivePath.NormalizeInternal(target[archive.Length..]), token));

        return RunDeviceOperation(device, FileOperationBase.OperationType.Rename, Strings.Resources.S_MENU_RENAME, [item], ParentPath(item.FullPath) ?? CurrentPath,
            _ => Ensure(DeviceFileCommands.Move(device.ID, item.FullPath, target, out var error), error));
    }

    public enum RenameEnd { Commit, Cancel }

    /// <summary>Asks the view to end an inline edit, reading the text it holds.</summary>
    public event Action<FileItem, RenameEnd>? RenameRequested;

    /// <summary>Raised when an inline edit begins, so the view can scroll to it and focus its box.</summary>
    public event Action<FileItem>? RenameStarted;

    private FileItem? _renaming;

    public void StartRename(FileItem item)
    {
        if (_renaming is { } other && other != item)
            RenameRequested?.Invoke(other, RenameEnd.Commit);

        _renaming = item;
        item.Rename.IsActive = true;
        Actions.IsExplorerEditing = true;
        RenameStarted?.Invoke(item);
    }

    /// <summary>
    /// Ends the edit with the typed name. An unusable name keeps the edit open with the reason in the status bar,
    /// as the Windows app does; an unchanged one just ends it.
    /// </summary>
    /// <returns>Whether the edit ended.</returns>
    public bool CommitRename(FileItem item, string text)
    {
        if (!item.Rename.IsActive || ActionDevice is not { } device)
            return true;

        var trimmed = text.Trim();
        if (item.IsTemp && trimmed.Length == 0)
        {
            CancelRename(item);
            return true;
        }

        // A hidden extension is kept, as the Windows app's RenameFile and CreateNewItem do
        if (trimmed.Length > 0)
            trimmed += item.HiddenExtension;

        if (!item.IsTemp && trimmed == item.Name)
        {
            EndRename(item);
            return true;
        }

        if (ValidateNewName(trimmed, item) is not { } valid)
            return false;

        EndRename(item);

        if (!item.IsTemp)
        {
            _ = RenameOnDevice(device, item, valid);
            return true;
        }

        var target = ChildPath(CurrentPath, valid);
        var isFolder = item.Type is AbstractFile.FileType.Folder;
        if (TakePendingCompress(item) is { } sources)
            _ = RunDeviceOperation(device, FileOperationBase.OperationType.Compress, Strings.Resources.S_ACTION_COMPRESS, [item with { Name = valid }], CurrentPath,
                token => ArchiveEditing.CreateTarArchive(device.ID, target, sources, token));
        else if (ArchivePath.TryParse(target, out var archive, out var inside, device.ID))
            _ = RunDeviceOperation(device, FileOperationBase.OperationType.Update, Strings.Resources.S_MENU_NEW, [item with { Name = valid }], archive,
                token => ArchiveEditing.CreateTarMember(device.ID, archive, inside, isFolder, token));
        else
            _ = RunAsync(() => isFolder ? DeviceFileCommands.MakeDirs(device.ID, [target]) : DeviceFileCommands.MakeFile(device.ID, target));

        return true;
    }

    /// <summary>Ends the edit; a new item that wasn't named yet is dropped.</summary>
    public void CancelRename(FileItem item)
    {
        EndRename(item);

        if (!item.IsTemp)
            return;

        TakePendingCompress(item);
        _listing.Remove(item);
        Items.Remove(item);
    }

    private void EndRename(FileItem item)
    {
        item.Rename.IsActive = false;
        if (_renaming == item)
            _renaming = null;

        Actions.IsExplorerEditing = false;
    }

    private bool CanRename() => Actions.RenameEnabled;

    private bool CanCopyItemPath() => Actions.IsCopyItemPathEnabled || (ActionItems.Count == 0 && Actions.IsCopyCurrentPathEnabled);

    /// <summary>
    /// Moves the selection to the recycle bin when it's enabled, as the Windows app does, without asking.
    /// Otherwise, and in the bin itself, deletes permanently after asking.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task Delete()
    {
        if (Prompts is null || ActionDevice is not { } device)
            return;

        // The bin's own menu (its node or drive card) empties it without a listing
        if (_scope is { IsRecycleBin: true, Items.Count: 0 } || IsBinCardSelected)
        {
            await EmptyRecycleBin(device);
            return;
        }

        var inBin = _scope is null && IsRecycleBin;
        var emptying = inBin && ActionItems.Count == 0;
        var items = emptying ? Items.ToList() : ActionItems.ToList();
        var inArchive = ArchivePath.IsArchivePath(ActionFolder, device.ID);

        if (CoreData.Settings.EnableRecycle && !inBin && !inArchive)
        {
            await RunDeviceOperation(device, FileOperationBase.OperationType.Recycle, Strings.Resources.S_ACTION_RECYCLE, items, AdbExplorerConst.RECYCLE_PATH,
                token => RecycleItems(device, items, token));
            return;
        }

        // The Windows app's wording: the names (or how many), then Delete
        var what = items is [var single] ? single.Name : Strings.Plurals.Items(items.Count);
        var verb = emptying ? Strings.Resources.S_EMPTY_TRASH : Strings.Resources.S_DELETE_ACTION;
        if (!await Prompts.ConfirmAsync(Strings.Resources.S_DEL_CONF_TITLE, string.Format(Strings.Resources.S_DELETE_PERMANENT, what), verb))
            return;

        var paths = items.Select(i => i.FullPath);
        if (inArchive)
        {
            var archive = ArchivePath.GetArchivePath(ActionFolder, device.ID);
            var members = items.Select(i => i.FullPath[archive.Length..]).ToList();
            await RunDeviceOperation(device, FileOperationBase.OperationType.Delete, Strings.Resources.S_DELETE_ACTION, items, archive,
                token => ArchiveEditing.DeleteTarMembers(device.ID, archive, members, token));
        }
        else if (inBin)
        {
            var indexers = items.Select(i => i.TrashIndex).OfType<TrashIndexer>();
            await RunDeviceOperation(device, FileOperationBase.OperationType.Delete, Strings.Resources.S_DELETE_ACTION, items, ActionFolder, _ =>
            {
                var deleted = RecycleBin.Delete(device.ID, paths, indexers, out var error);
                UpdateTrashCount(device);

                Ensure(deleted, error);
            });
        }
        else
        {
            await RunDeviceOperation(device, FileOperationBase.OperationType.Delete, Strings.Resources.S_DELETE_ACTION, items, ActionFolder,
                _ => Ensure(DeviceFileCommands.Delete(device.ID, paths, out var error), error));
        }
    }

    /// <summary>As the Windows app's Empty recycle bin from the drive view: the bin's items, then its index files.</summary>
    private async Task EmptyRecycleBin(LogicalDeviceViewModel device)
    {
        if (Prompts is null)
            return;

        var paths = await Task.Run(() => AdbService.FindFilesInPath(device.ID, AdbExplorerConst.RECYCLE_PATH,
            excludeNames: ["*" + AdbExplorerConst.RECYCLE_INDEX_SUFFIX]));
        if (paths.Length == 0)
            return;

        var what = Strings.Plurals.Items(paths.Length);
        if (!await Prompts.ConfirmAsync(Strings.Resources.S_DEL_CONF_TITLE, string.Format(Strings.Resources.S_DELETE_PERMANENT, what), Strings.Resources.S_EMPTY_TRASH))
            return;

        await RunDeviceOperation(device, FileOperationBase.OperationType.Delete, Strings.Resources.S_EMPTY_TRASH, [], AdbExplorerConst.RECYCLE_PATH, _ =>
        {
            var emptied = DeviceFileCommands.Delete(device.ID, paths, out var error);
            if (emptied && RecycleBin.IndexFiles(device.ID) is { Length: > 0 } indexes)
                emptied = DeviceFileCommands.Delete(device.ID, indexes, out error);

            UpdateTrashCount(device);

            Ensure(emptied, error);
        });
    }

    private static VirtualDriveViewModel? TrashDrive(LogicalDeviceViewModel device)
        => device.Drives.OfType<VirtualDriveViewModel>().FirstOrDefault(d => d.Type is AbstractDrive.DriveType.Trash);

    private static void RecycleItems(LogicalDeviceViewModel device, List<FileItem> items, CancellationToken token)
    {
        List<string> errors = [];
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();

            if (RecycleBin.Recycle(device.ID, item.FullPath, out var error) is null)
                errors.Add($"{item.Name}: {error.Trim()}");
        }

        UpdateTrashCount(device);

        if (errors.Count > 0)
            throw new Exception(string.Join("; ", errors));
    }

    /// <summary>Moves the selected items in the recycle bin (all of them when none is selected) back where they were deleted from.</summary>
    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task Restore()
    {
        if (ActionDevice is not { } device)
            return;

        var source = RestoreSource();
        var items = source.Where(IsRestorable).ToList();
        var restoringAll = ReferenceEquals(source, Items);
        var (conflicting, merge) = await Task.Run(() => RecycleBin.FindRestoreConflicts(device.ID, items, i => i.TrashIndex!, i => i.IsFolderLike));

        // The Windows app's choice: replace (or merge), skip the conflicting ones, or cancel
        if (conflicting.Count > 0)
        {
            var skip = conflicting.Count == items.Count ? null : Strings.Resources.S_SKIP;
            var choice = await Prompts!.ChooseAsync(Strings.Resources.S_RESTORE_CONF_TITLE,
                                                    Strings.Plurals.ConflictingItems(conflicting.Count),
                                                    merge ? Strings.Resources.S_MERGE_OR_REPLACE : Strings.Resources.S_REPLACE,
                                                    skip);
            if (choice is PromptChoice.Cancel)
                return;

            if (choice is PromptChoice.Secondary)
                items = [.. items.Except(conflicting)];
        }

        // Items left with no index entry can never be restored; restoring everything clears them too
        var orphans = restoringAll ? Items.Where(i => i.TrashIndex is null).Select(i => i.FullPath).ToList() : [];

        await RunDeviceOperation(device, FileOperationBase.OperationType.Restore, Strings.Resources.S_RESTORE_ACTION, items, AdbExplorerConst.RECYCLE_PATH, token =>
        {
            List<string> errors = [];
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();

                if (!RecycleBin.Restore(device.ID, item.TrashIndex!, out var error))
                    errors.Add($"{item.Name}: {error.Trim()}");
            }

            if (orphans.Count > 0)
                DeviceFileCommands.Delete(device.ID, orphans, out _);

            UpdateTrashCount(device);

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));
        });
    }

    private IReadOnlyList<FileItem> RestoreSource() => _scope is null && ActionItems.Count == 0 ? Items : ActionItems;

    private static bool IsRestorable(FileItem item) => !string.IsNullOrEmpty(item.TrashIndex?.OriginalPath);

    private bool CanRestore() => Actions.RestoreEnabled;

    /// <summary>Recounts the bin for its drive card and tree icon; safe off the UI thread.</summary>
    internal static void UpdateTrashCount(LogicalDeviceViewModel device)
    {
        var count = RecycleBin.Count(device.ID);
        PlatformServices.Dispatcher.Post(() =>
            device.Drives.OfType<VirtualDriveViewModel>().FirstOrDefault(d => d.Type is AbstractDrive.DriveType.Trash)?.SetItemsCount(count));
    }

    private bool CanDelete() => Actions.DeleteEnabled;

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void Copy() => SetClipboard([.. ActionItems], ClipboardEffect.Copy);

    private bool CanCopy() => Actions.CopyEnabled;

    private bool CanCut() => Actions.CutEnabled;

    [RelayCommand(CanExecute = nameof(CanCut))]
    private void Cut() => SetClipboard([.. ActionItems], ClipboardEffect.Move);

    /// <summary>Sets each file's modified time to the date in its name, when that is earlier, as the Windows app's Update modified.</summary>
    [RelayCommand(CanExecute = nameof(CanUpdateModified))]
    private async Task UpdateModified()
    {
        if (ActionDevice is not { } device)
            return;

        List<(FileItem Item, DateTime Date)> changes = [];
        foreach (var item in ActionItems)
        {
            if (FileNameDate.EarlierThanModified(item.Name, item.Modified) is DateTime date)
                changes.Add((item, date));
        }

        if (changes.Count == 0)
            return;

        await RunDeviceOperation(device, FileOperationBase.OperationType.Update, Strings.Resources.S_MENU_UPDATE_MODIFIED,
            [.. changes.Select(c => c.Item)], ActionFolder, token =>
        {
            List<string> errors = [];
            foreach (var (item, date) in changes)
            {
                token.ThrowIfCancellationRequested();

                if (!DeviceFileCommands.SetModified(device.ID, item.FullPath, date, out var error))
                    errors.Add($"{item.Name}: {error.Trim()}");
            }

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));
        });
    }

    private bool CanUpdateModified() => Actions.UpdateModifiedEnabled;

    /// <summary>Puts the selected picture on the clipboard as an image, as the Windows app's Copy as image.</summary>
    [RelayCommand(CanExecute = nameof(CanCopyAsImage))]
    private async Task CopyAsImage()
    {
        if (ActionDevice is not { } device || ActionItems is not [var item] || Prompts is not { } prompts)
            return;

        using var stream = await Task.Run(() => DeviceFileContent.ReadAsync(device, item.FullPath));
        if (stream is null || !await prompts.CopyImageAsync(stream))
            await prompts.ShowMessageAsync(Strings.Resources.S_READ_FILE_ERROR_TITLE, item.FullPath);
    }

    private bool CanCopyAsImage() => Actions.IsCopyAsImageEnabled;

    /// <summary>Copies the item so that Paste creates a symbolic link to it, as the Windows app's Copy link.</summary>
    [RelayCommand(CanExecute = nameof(CanCopyLink))]
    private void CopyLink() => SetClipboard([.. ActionItems], ClipboardEffect.Link);

    private bool CanCopyLink() => Actions.IsCopyLinkEnabled;

    /// <summary>Links the one copied item into the open folder, as the Windows app's Paste link.</summary>
    [RelayCommand(CanExecute = nameof(CanPasteLink))]
    private async Task PasteLink()
    {
        if (ActionDevice is { } device && CanPasteLink())
            await TransferOnDevice(device, ClipboardItems, ActionFolder, isCut: false, ActionListing, asLink: true);
    }

    /// <summary>One item copied in this app, pasted with root into a folder that allows symbolic links.</summary>
    internal bool CanPasteLink()
        => Actions.PasteEnabled
            && !CopyPaste.IsCut
            && CopyPaste.HasClipboardFiles
            && ClipboardItems.Count == 1
            && ActionDevice?.Root is RootStatus.Enabled
            && !ArchivePath.IsArchivePath(ActionFolder, ActionDevice.ID)
            && !DrivePaths.GetRestrictions(ActionFolder, ActionDevice).NoSymbolicLinks;

    /// <summary>Pastes into the open folder; copies get a new name when theirs is taken.</summary>
    [RelayCommand(CanExecute = nameof(CanPaste))]
    private async Task Paste()
    {
        if (ActionDevice is not { } device)
            return;

        if (_host.SystemClipboardFiles is { Count: > 0 } localFiles)
        {
            await PushPaths(device, localFiles, ActionFolder, ActionListing);
            return;
        }

        if (!CopyPaste.HasClipboardFiles)
            return;

        var isCut = CopyPaste.IsCut;
        var asLink = CopyPaste.PasteEffect is ClipboardEffect.Link;
        var succeeded = await TransferOnDevice(device, ClipboardItems, ActionFolder, isCut, ActionListing, asLink);

        // A failed or declined move keeps the items cut, to try again
        if (isCut && succeeded)
            SetClipboard([], ClipboardEffect.None);
    }

    /// <summary>
    /// Copies or moves items into a folder of the same device. Copies get a new name when theirs is taken;
    /// a move onto a taken name asks first, then replaces it.
    /// </summary>
    /// <param name="listing">The folder's items, or null to read its names from the device.</param>
    /// <param name="asLink">Creates symbolic links to the items instead of copies.</param>
    /// <returns>Whether every item was placed.</returns>
    private async Task<bool> TransferOnDevice(LogicalDeviceViewModel device, IReadOnlyList<FileItem> items, string folder, bool isCut, IEnumerable<FileItem>? listing, bool asLink = false)
    {
        var existing = await FolderEntries(device, folder, listing);
        var taken = existing.Keys.ToHashSet(StringComparer.Ordinal);
        if (ArchivePath.TryParse(folder, out var targetArchive, out var targetInside, device.ID))
        {
            // Archives hold no symbolic links, as in the Windows app
            if (asLink)
                return false;

            return await TransferIntoArchive(device, items, targetArchive, targetInside, isCut, existing);
        }

        if (await ResolveMoveConflicts(items, folder, isCut, existing) is not { } resolved)
            return false;

        items = resolved.Kept;
        var replaced = resolved.Replaced;

        void Place(CancellationToken token)
        {
            List<string> errors = [];
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();

                if (IsUnder(folder, item.FullPath))
                {
                    errors.Add(string.Format(Strings.Resources.S_PASTE_ANCESTOR, item.Name));
                    continue;
                }

                // Cutting into the folder it came from leaves it in place
                if (isCut && ParentPath(item.FullPath) == folder.TrimEnd('/'))
                    continue;

                // As the Windows app's: a copy onto a taken name becomes "name - Copy", "name - Copy 2"…
                var name = isCut || !taken.Contains(item.Name) ? item.Name : PathHelper.DuplicateFile(taken, item.Name, asCopy: true);
                taken.Add(name);
                var target = ChildPath(folder, name);

                // mv would put a folder inside the one it replaces, so what the user agreed to replace goes first
                if (replaced.Contains(name) && !DeviceFileCommands.Delete(device.ID, [target], out var deleteError))
                {
                    errors.Add($"{item.Name}: {deleteError.Trim()}");
                    continue;
                }

                string error;
                bool done;
                if (asLink)
                    done = DeviceFileCommands.Link(device.ID, item.FullPath, target, out error);
                else if (TryExtract(device, item, target, out error) is { } extracted)
                    done = extracted;
                else if (isCut)
                    done = DeviceFileCommands.Move(device.ID, item.FullPath, target, out error);
                else
                    done = DeviceFileCommands.Copy(device.ID, item.FullPath, target, item.IsFolderLike, out error);

                if (!done)
                    errors.Add($"{item.Name}: {error.Trim()}");
            }

            if (isCut)
                DeleteExtracted(device, items, errors);

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));
        }

        // Each is an Operations entry, as the Windows app's
        if (items.Any(i => IsArchiveMember(device, i)))
            return await RunDeviceOperation(device, FileOperationBase.OperationType.Extract, Strings.Resources.S_ACTION_EXTRACT, items, folder, Place);

        if (isCut)
            return await RunDeviceOperation(device, FileOperationBase.OperationType.Move, Strings.Resources.S_ACTION_MOVE, items, folder, Place);

        return await RunDeviceOperation(device, FileOperationBase.OperationType.Copy, Strings.Resources.S_MENU_COPY, items, folder, Place);
    }

    private bool CanPaste() => Actions.PasteEnabled;

    /// <summary>Extracts an archive member to <paramref name="target"/>; null when the item isn't in an archive.</summary>
    private static bool? TryExtract(LogicalDeviceViewModel device, FileItem item, string target, out string error)
    {
        error = "";
        if (!ArchivePath.TryParse(item.FullPath, out var archive, out var inside, device.ID) || string.IsNullOrEmpty(inside))
            return null;

        try
        {
            ArchiveExtraction.ExtractSelection(device.ID, archive, inside, item.IsFolderLike, target);
            return true;
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }
    }

    /// <summary>The names in a folder: from its listing when known, else read from the device off the UI thread.</summary>
    private static async Task<HashSet<string>> FolderNames(LogicalDeviceViewModel device, string folder, IEnumerable<FileItem>? listing)
        => (await FolderEntries(device, folder, listing)).Keys.ToHashSet(StringComparer.Ordinal);

    /// <summary>An item of a folder, as the conflict dialogs compare it.</summary>
    private readonly record struct FolderEntry(bool IsDirectory, long? Size, DateTime? Modified);

    /// <summary>The items in a folder by name: from its listing when known, else read from the device off the UI thread.</summary>
    private static async Task<Dictionary<string, FolderEntry>> FolderEntries(LogicalDeviceViewModel device, string folder, IEnumerable<FileItem>? listing)
    {
        if (listing is not null)
            return listing.DistinctBy(i => i.Name).ToDictionary(i => i.Name, i => new FolderEntry(i.IsFolderLike, i.Size, i.Modified), StringComparer.Ordinal);

        return await Task.Run(() =>
        {
            try
            {
                IEnumerable<FileStat> stats;
                if (ArchivePath.TryParse(folder, out var archive, out var inside, device.ID))
                    stats = ArchiveListing.ListEntries(device.ID, archive, inside, CancellationToken.None);
                else
                    stats = AdbService.SyncListDirectory(device.ID, folder, CancellationToken.None);

                return stats.DistinctBy(s => s.FullName)
                    .ToDictionary(s => s.FullName, s => new FolderEntry(s.Type is AbstractFile.FileType.Folder, s.Size, s.ModifiedTime), StringComparer.Ordinal);
            }
            catch (Exception)
            {
                // An unreadable folder has nothing known to collide with
                return new Dictionary<string, FolderEntry>(StringComparer.Ordinal);
            }
        });
    }

    /// <summary>For a move onto taken names, the conflict dialogs; copies get new names instead.</summary>
    /// <returns>The items left to move and the names they replace, or null when cancelled.</returns>
    private async Task<(IReadOnlyList<FileItem> Kept, HashSet<string> Replaced)?> ResolveMoveConflicts(IReadOnlyList<FileItem> items, string folder, bool isCut, Dictionary<string, FolderEntry> existing)
    {
        HashSet<string> none = new(StringComparer.Ordinal);
        if (!isCut)
            return (items, none);

        var moving = items.Where(i => ParentPath(i.FullPath) != folder.TrimEnd('/') && existing.ContainsKey(i.Name)).ToList();
        if (moving.Count == 0)
            return (items, none);

        if (Prompts is null || await Prompts.ResolveConflictsAsync(ParentPath(moving[0].FullPath) ?? "", folder, DeviceConflicts(moving, existing)) is not { } replace)
            return null;

        var skipped = moving.Where(i => !replace.Contains(i.Name)).ToHashSet();

        return (items.Except(skipped).ToList(), replace.ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>Runs a device command off the UI thread, then reloads the folder; failures go to the status bar.</summary>
    /// <returns>Whether the command succeeded.</returns>
    private async Task<bool> RunAsync(Func<Task> operation)
    {
        var path = CurrentPath;
        IsBusy = true;
        string? error = null;
        try
        {
            await Task.Run(operation);
        }
        catch (Exception e)
        {
            error = e.Message.Trim();
        }
        finally
        {
            IsBusy = false;
        }

        if (CurrentPath == path)
            ShowLocation(path);

        if (error is not null)
            _pendingError = error;

        return error is null;
    }

    /// <summary>A failure shown once the reload that follows it has finished.</summary>
    private string? _pendingError;

    /// <summary>Fails the operation with the shell's error.</summary>
    private static void Ensure(bool succeeded, string error)
    {
        if (!succeeded)
            throw new Exception(error);
    }

    private static Task Check(bool succeeded, string error)
    {
        if (!succeeded)
            throw new Exception(error);

        return Task.CompletedTask;
    }

    /// <param name="taken">The folder's names read from the device, for a folder that isn't listed; otherwise <see cref="ActionListing"/> is checked.</param>
    /// <returns>The trimmed name, or null (with the reason in the status bar) when it can't be used.</returns>
    private string? ValidateNewName(string? name, FileItem? renaming, IReadOnlySet<string>? taken = null)
    {
        if (name is null)
            return null;

        var trimmed = name.Trim();
        IEnumerable<string> siblings;
        if (taken is not null)
            siblings = taken.Where(n => n != renaming?.Name);
        else
            siblings = (ActionListing ?? []).Where(i => i != renaming).Select(i => i.Name);

        // The Windows app's rules: legal on the device, under the drive's naming rules, and unique there
        var folder = renaming is null ? ActionFolder : ParentPath(renaming.FullPath) ?? ActionFolder;
        var restrictions = DrivePaths.GetRestrictions(folder, ActionDevice);
        var check = RenameCheck.Of(trimmed, siblings, restrictions);
        if (check.Allows(restrictions))
            return trimmed;

        // The rule it misses, as the Windows app's rename tooltip words it
        string rule;
        if (!check.UnixLegal)
            rule = Strings.Resources.S_POPUP_UNIX_NAMING;
        else if (!check.Unique)
            rule = Strings.Resources.S_POPUP_UNIQUE_NAME;
        else
            rule = Strings.Resources.S_POPUP_RESTRICTED_NAMING;

        Status = $"✗ {rule}";

        return null;
    }

    /// <summary>A new item's name not taken in the folder, as the Windows app's: "New folder", "New folder 1"…</summary>
    private string UniqueName(string name) => PathHelper.DuplicateFile((ActionListing ?? []).Select(i => i.Name), name);

    private static string ChildPath(string folder, string name) => $"{folder.TrimEnd('/')}/{name}";
}

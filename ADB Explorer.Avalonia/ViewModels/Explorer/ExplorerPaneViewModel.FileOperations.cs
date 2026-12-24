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

    private void SetClipboard(IReadOnlyList<FileItem> items, ClipboardEffect effect) => _host.SetClipboard(ActionDevice, items, effect);

    /// <summary>Pulling, pushing or changing items ends the app's own cut or copy, as in the Windows app; files of other apps stay.</summary>
    private void DropOwnClipboard()
    {
        if (CopyPaste.HasClipboardFiles)
            SetClipboard([], ClipboardEffect.None);
    }

    /// <summary>The window's clipboard changed: what Paste and Cut show follows it in every pane.</summary>
    internal void OnClipboardChanged()
    {
        OnPropertyChanged(nameof(CutItemsCount));
        UpdateCutStates(_listing);
        UpdateFileActions();
    }

    /// <summary>Fades the items waiting to be moved and accents the copied ones, as the Windows app's CutState.</summary>
    private void UpdateCutStates(IEnumerable<FileItem> items)
    {
        foreach (var item in items)
        {
            item.Clipboard.State = item.Package is null ? CopyPaste.CutStateOf(SelectedDevice, item.FullPath) : NodeCutState.None;
        }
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

        // Which buttons show follows the pane's own location, not the menu open over a tree node
        Actions.IsExplorerVisible = !IsDrivesView && SelectedDevice is not null;
        Actions.IsAppDrive = IsAppDrive;
        Actions.IsRecycleBin = IsRecycleBin;

        // Apps aren't files to the shared rules: they read the package selection instead
        var appDrive = IsActionAppDrive;
        var packageCount = appDrive ? ActionItems.Count(i => i.Package is not null) : 0;
        IReadOnlyList<FileClassBase> selection = appDrive ? [] : ActionFiles;

        var clipboardIsSelection = CopyPaste.IsExactly(selection, device);

        // Search results act as the Windows app's: no new items or pasting into the results, Open file location instead
        var searching = scope is null && IsSearchLike;
        var listingCanWrite = folderOpen && _lister?.CurrentPath == CurrentPath && _lister.CurrentLocation?.CanWriteLocation == true;

        // A tar is changed by extracting and repacking it, where the device has the tools
        var listingPath = folderOpen ? ActionFolder : null;
        var editableArchive = listingPath is not null && device is not null && ArchiveEditing.CanEditInside(listingPath, device.ID);
        if (editableArchive)
            listingCanWrite = !DrivePaths.GetRestrictions(ArchivePath.GetArchivePath(listingPath!, device!.ID), device).ReadOnly;
        else if (listingPath is not null && device is not null && ArchivePath.IsArchivePath(listingPath, device.ID))
            listingCanWrite = false;

        var context = new FileActionContext
        {
            Selection = selection,
            IsExplorerVisible = folderOpen,
            IsDriveViewVisible = IsDrivesView && device is not null,
            EnableApk = CoreData.Settings.EnableApk,
            Device = device,
            HasRoot = device?.HasRootShell is true,
            ListingPath = listingPath,
            CanWriteOverride = scope?.CanWrite,
            LocationCanWrite = listingCanWrite,
            CutIsMove = clipboardIsSelection && CopyPaste.PasteEffect is ClipboardEffect.Move,
            CutIsCopy = clipboardIsSelection && CopyPaste.PasteEffect is ClipboardEffect.Copy,
            CutIsLink = clipboardIsSelection && CopyPaste.PasteEffect is ClipboardEffect.Link,
            IsTreeList = scope is not null,
            ForbidNew = scope is { ForbidNew: true },
            ForbidDestructive = scope is { ForbidDestructive: true },
            HasDirList = scope is null && folderOpen,
            IsRecycleBin = scope?.IsRecycleBin ?? IsRecycleBin,
            IsAppDrive = appDrive,
            HasPackageSelection = packageCount > 0,
            SinglePackageSelected = packageCount == 1,
            IsSearchMode = searching,
            IsFolderFilter = scope is null && IsFolderFilter,
            SearchOriginCanWrite = searching && Files.SearchOriginCanWrite,
        }.Derive();

        _actionContext = context;
        FileActionRules.ApplyAll(context, Actions);
        ApplyClipboardActions(context, folderOpen);
        FileActionRules.ApplyArchives(context, Actions, ActionFolder, CopyPaste);
        ApplyOpenActions(context);
        FileActionRules.ApplyListRestrictions(context, Actions);
        ApplyMenuVisibility();
        RefreshDeleteDescriptions();

        // The shared rules leave the recycle bin's own to the app
        Actions.RestoreEnabled = context.IsRecycleBin && RestoreSource().Any(IsRestorable);

        // As in the Windows app, Delete with nothing selected in the bin empties it; so does the bin's own menu
        if (context.IsRecycleBin && scope is null)
            Actions.DeleteEnabled = RestoreSource().Count > 0;
        else if (scope is { IsRecycleBin: true, Items.Count: 0 })
            Actions.DeleteEnabled = TrashDrive(scope.Device) is { ItemsCount: > 0 };
        else if (IsBinCardSelected && SelectedDevice is { } binDevice)
            Actions.DeleteEnabled = TrashDrive(binDevice) is { ItemsCount: > 0 };

        // Busy means a listing or an operation is running; nothing acts on the old rows meanwhile
        if (IsBusy)
        {
            Actions.CutEnabled = Actions.CopyEnabled = Actions.RenameEnabled = Actions.DeleteEnabled = Actions.RestoreEnabled = false;
            Actions.IsCopyItemPathEnabled = Actions.IsCopyContentsEnabled = Actions.IsExtractHereEnabled = false;
        }

        // A tree node's menu borrows the actions; the status bar is the listing's
        if (scope is null)
            UpdateActionNotes();

        Actions.NotifyAllChanged();
        NewFolderCommand.NotifyCanExecuteChanged();
        NewFileCommand.NotifyCanExecuteChanged();
        CopyItemPathCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        DeletePermanentlyCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        CutCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged();
        PasteByKeyboardCommand.NotifyCanExecuteChanged();
        CopyArchiveContentsCommand.NotifyCanExecuteChanged();
        ExtractArchiveHereCommand.NotifyCanExecuteChanged();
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

    private FileActionContext? _actionContext;

    /// <summary>The status bar's warnings on pulling the selection and pasting here, as the Windows app's PasteAndPullTooltip.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<FileActionNote> ActionNotes { get; set; } = [];

    private void UpdateActionNotes()
    {
        IReadOnlyList<FileActionNote> notes = [];
        if (Actions.IsExplorerVisible && !IsRecycleBin && !IsAppDrive && !IsBusy)
            notes = FileActionNote.Of(Actions, hasSelection: SelectedItems.Count > 0);

        if (!notes.SequenceEqual(ActionNotes))
            ActionNotes = notes;
    }

    /// <summary>Paste and Paste link: the app's own copied items, or files copied in another app, which are pushed.</summary>
    private void ApplyClipboardActions(FileActionContext context, bool folderOpen)
    {
        Actions.PasteEnabled = Actions.IsKeyboardPasteEnabled = Actions.IsPasteLinkEnabled = false;
        Actions.IsPastingIllegalNaming = Actions.IsPastingRenamed = false;

        var clipboard = PasteSource;
        Actions.PasteDescription.Value = clipboard.HasClipboardFiles
            ? FileActionRules.PasteDescription(clipboard, context.IsAppDrive)
            : Strings.Resources.S_STRING_PASTE;
        OnPropertyChanged(nameof(PasteIcon));

        if (IsPastingImage)
        {
            var isAllowed = _scope is not { ForbidPaste: true };
            Actions.PasteDescription.Value = Strings.Resources.S_MENU_PASTE_IMAGE;
            Actions.PasteEnabled = isAllowed && ClipboardImage.CanPasteAt(context.Selection, context.Device?.ID, isKeyboard: false);
            Actions.IsKeyboardPasteEnabled = isAllowed && ClipboardImage.CanPasteAt(context.Selection, context.Device?.ID, isKeyboard: true);
            return;
        }

        if (!folderOpen || !clipboard.HasClipboardFiles)
            return;

        // Items of the recycle bin are only moved out of it, on their own device
        var isForeignTrash = clipboard.SourceDevice is not null && !clipboard.IsFromDevice(context.Device) && RecycleBin.IsInTrash(clipboard.ParentFolder);
        PasteRequest request = new(context.Device,
                                   context.Selection,
                                   ActionFolder,
                                   IsSearchResults: context.IsSearchMode && !context.IsFolderFilter,
                                   IsForbidden: isForeignTrash || context.IsRecycleBin || _scope is { ForbidPaste: true })
        {
            IsListed = path => ActionListing?.Any(i => i.FullPath == path) is true,
        };

        FileActionRules.ApplyPaste(request, clipboard, Actions, context.IsAppDrive);
        FileActionRules.ApplyPasteLink(context, Actions, request, clipboard);
    }

    /// <summary>The clipboard Paste reads: the app's own, or files of this computer copied after it.</summary>
    private CopyPasteServiceBase PasteSource
    {
        get
        {
            if (_host.SystemClipboardFiles is not { Count: > 0 } localFiles)
                return CopyPaste;

            return new() { Files = [.. localFiles], PasteSource = 0, PasteEffect = ClipboardEffect.Copy };
        }
    }

    /// <summary>Open and Open in new tab; a tree node opens itself.</summary>
    private void ApplyOpenActions(FileActionContext context)
    {
        Actions.IsSingleFolder = !context.IsRecycleBin && ActionItems is [{ Package: null } item] && OpenedPath(item) is not null;

        if (_scope is { } scope)
            Actions.IsOpenInNewTabEnabled = !scope.Node.IsTemp && !scope.Node.IsInEditMode;
        else
            Actions.IsOpenInNewTabEnabled = !context.IsRecycleBin && ActionItems is [var opened] && NewTabPath(opened.File) is not null;
    }

    /// <summary>What Delete and Restore are called now; again when a menu opens, as Shift changes the first.</summary>
    internal void RefreshDeleteDescriptions()
    {
        if (_actionContext is { } context)
            FileActionRules.ApplyDeleteDescriptions(context, Actions, IsBinCardSelected, _host.IsShiftHeld);
    }

    private bool _isNewMenuVisible = true;

    /// <summary>
    /// Push goes in search results; New and Rename also where nothing can be made. While a folder lists, or a tree
    /// node's menu is open, that isn't known and the last answer stays, so the buttons don't blink.
    /// </summary>
    private void ApplyMenuVisibility()
    {
        Actions.IsPushMenuVisible.Value = !IsSearchLike;

        var isListed = !IsBusy && _lister?.CurrentPath == CurrentPath && (_lister.CurrentLocation is not null || IsInArchive);
        if (_scope is null && (SelectedDevice is null || IsDrivesView || IsRecycleBin || IsAppDrive || IsSearchLike || isListed))
            _isNewMenuVisible = Actions.IsNewMenuVisible.Value;

        Actions.IsNewMenuVisible.Value = _isNewMenuVisible;
    }

    private bool IsInArchive => SelectedDevice is { } device && ArchivePath.IsArchivePath(CurrentPath, device.ID);

    partial void OnIsBusyChanged(bool value)
    {
        UpdateFileActions();
        NotifyNavigationChanged();
        UpdateUnfinished();
        UpdateEmptyNotice();
    }

    private bool CanCreate() => Actions.NewEnabled;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private void NewFolder()
    {
        DropOwnClipboard();
        NewItem(isFolder: true);
    }

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private void NewFile()
    {
        DropOwnClipboard();
        NewItem(isFolder: false);
    }

    /// <summary>
    /// In the open folder, as the Windows app: a placeholder row on top, named inline, created on commit.
    /// From the tree's menu, the folder is named there.
    /// </summary>
    private void NewItem(bool isFolder)
    {
        if (ActionDevice is null)
            return;

        var defaultName = isFolder ? Strings.Resources.S_NEW_FOLDER : Strings.Resources.S_NEW_ITEM;

        if (_scope is null)
        {
            var name = UniqueName(defaultName);
            var type = isFolder ? AbstractFile.FileType.Folder : AbstractFile.FileType.File;
            var kind = isFolder ? FileKind.Folder : FileKind.File;
            AddNewRow(new(name, ChildPath(CurrentPath, name), kind, type, null, null) { IsTemp = true });

            return;
        }

        // Named in the tree once its menu has closed
        _host.Tree.QueueNewFolder(_scope.Node);
    }

    /// <summary>Puts a new item's row on top of the open folder and starts naming it; it's made once the name is committed.</summary>
    private void AddNewRow(FileItem item)
    {
        _listing.Insert(0, item);
        Items.Insert(0, item);
        Prompts?.SelectOnly(item);
        StartRename(item);
    }

    /// <summary>The selected item's path, or an app's package name.</summary>
    [RelayCommand(CanExecute = nameof(CanCopyItemPath))]
    private async Task CopyItemPath()
    {
        if (Prompts is null)
            return;

        await Prompts.CopyTextAsync(string.Join(Environment.NewLine, ActionItems.Select(i => i.FullPath)));
    }

    [RelayCommand]
    private void SelectAll() => Prompts?.ChangeSelection(SelectionChange.All);

    [RelayCommand]
    private void SelectNone() => Prompts?.ChangeSelection(SelectionChange.None);

    [RelayCommand]
    private void InvertSelection() => Prompts?.ChangeSelection(SelectionChange.Invert);

    /// <summary>Renames inline, in the list or, from the tree's menu, in the tree.</summary>
    [RelayCommand(CanExecute = nameof(CanRename))]
    private void Rename()
    {
        if (ActionDevice is null || ActionItems is not [var item])
            return;

        DropOwnClipboard();
        if (_scope is null)
        {
            // F2 again leaves the edit, keeping the name as typed, as in the Windows app
            if (item.Rename.IsActive)
                RenameRequested?.Invoke(item, RenameEnd.Commit);
            else
                StartRename(item);

            return;
        }

        _host.Tree.QueueRename(_scope.Node);
    }

    private async Task RenameOnDevice(LogicalDeviceViewModel device, FileItem item, string name)
    {
        var parent = ParentPath(item.FullPath) ?? CurrentPath;
        var target = ChildPath(parent, name);
        bool renamed;
        if (ArchivePath.TryParse(item.FullPath, out var archive, out var inside, device.ID) && inside.Length > 0)
        {
            renamed = await RunDeviceOperation(device, FileOperationBase.OperationType.Rename, Strings.Resources.S_MENU_RENAME, [item], archive,
                token => ArchiveEditing.RenameTarMember(device.ID, archive, inside, ArchivePath.NormalizeInternal(target[archive.Length..]), token));
        }
        else
        {
            renamed = await RunDeviceOperation(device, FileOperationBase.OperationType.Rename, Strings.Resources.S_MENU_RENAME, [item], parent,
                _ => Ensure(DeviceFileCommands.Move(device.ID, item.FullPath, target, out var error), error), select: target);
        }

        if (renamed)
            _host.UpdateInSearches(device, item.FullPath, file => file.UpdatePath(target));

        if (renamed && item.IsDirectory)
            _host.Tree.RenameFolder(device.ID, item.FullPath, target);
    }

    /// <summary>
    /// Names a tree node as typed: renames its folder, or creates the new one it stands for.
    /// A name that can't be used changes nothing, and drops the new folder.
    /// </summary>
    internal async Task RenameTreeNode(NavigationTreeNode node, string text)
    {
        if (node.File is not { } file || node.OwnerDevice is not { } device)
            return;

        var name = text.Trim();
        var isLegal = RenameCheck.Allows(node.IsRenameUnixLegal, node.IsRenameNamingLegal, node.IsRenameUnique, DrivePaths.GetRestrictions(node.Path, device));
        if (!isLegal || name.Length == 0)
        {
            if (name.Length > 0)
                ShowNameRule(node.IsRenameUnixLegal, node.IsRenameUnique);

            if (node.IsTemp)
                _host.Tree.CancelTempFile(file);

            return;
        }

        if (!node.IsTemp)
        {
            if (name != node.DisplayName)
                await RenameOnDevice(device, new(node.DisplayName, node.Path, FileKind.Folder, AbstractFile.FileType.Folder, null, null) { File = file }, name);

            return;
        }

        var target = ChildPath(ParentPath(node.Path) ?? CurrentPath, name);
        if (await CreateItem(device, target, isFolder: true))
        {
            file.UpdatePath(target);
            _host.Tree.CompleteTempFile(file);
        }
        else
            _host.Tree.CancelTempFile(file);
    }

    /// <summary>Creates an empty folder or file on the device, or in a tar.</summary>
    private Task<bool> CreateItem(LogicalDeviceViewModel device, string target, bool isFolder)
    {
        if (ArchivePath.TryParse(target, out var archive, out var inside, device.ID))
        {
            var type = isFolder ? AbstractFile.FileType.Folder : AbstractFile.FileType.File;
            var kind = isFolder ? FileKind.Folder : FileKind.File;

            return RunDeviceOperation(device, FileOperationBase.OperationType.Update, Strings.Resources.S_MENU_NEW,
                [new(PathHelper.GetFullName(target), target, kind, type, null, null)], archive,
                token => ArchiveEditing.CreateTarMember(device.ID, archive, inside, isFolder, token));
        }

        return RunAsync(() => isFolder ? DeviceFileCommands.MakeDirs(device.ID, [target]) : DeviceFileCommands.MakeFile(device.ID, target),
            select: target, errorTitle: Strings.Resources.S_CREATE_ERR_TITLE);
    }

    /// <summary>Creates the item a new row was named for, which the tree then shows too.</summary>
    private async Task CreateListedItem(LogicalDeviceViewModel device, string target, bool isFolder)
    {
        if (await CreateItem(device, target, isFolder) && isFolder)
            _host.Tree.AddCreatedFolder(device.ID, target);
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
        if (TakePendingImage(item) is { } stagingPath)
            PushImage(device, stagingPath, CurrentPath, valid);
        else if (TakePendingCompress(item) is { } sources)
            _ = RunDeviceOperation(device, FileOperationBase.OperationType.Compress, Strings.Resources.S_ACTION_COMPRESS, [item with { Name = valid }], CurrentPath,
                token => ArchiveEditing.CreateTarArchive(device.ID, target, sources, token));
        else
            _ = CreateListedItem(device, target, isFolder);

        return true;
    }

    /// <summary>Ends the edit; a new item that wasn't named yet is dropped.</summary>
    public void CancelRename(FileItem item)
    {
        EndRename(item);

        if (!item.IsTemp)
            return;

        TakePendingCompress(item);
        ClipboardImage.DeleteStagingFile(TakePendingImage(item));
        _listing.Remove(item);
        Items.Remove(item);
    }

    private void EndRename(FileItem item)
    {
        item.Rename.IsActive = false;
        StopNameCheck();
        if (_renaming == item)
            _renaming = null;

        Actions.IsExplorerEditing = false;
    }

    private bool CanRename() => Actions.RenameEnabled;

    private bool CanCopyItemPath() => Actions.IsCopyItemPathEnabled;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private Task Delete() => DeleteItems(permanent: false);

    /// <summary>Shift+Delete: skips the recycle bin, after asking.</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private Task DeletePermanently() => DeleteItems(permanent: true);

    /// <summary>
    /// Moves the selection to the recycle bin when it's enabled, as the Windows app does, without asking.
    /// Otherwise, and in the bin itself, deletes permanently after asking.
    /// </summary>
    internal async Task DeleteItems(bool permanent)
    {
        if (Prompts is null || ActionDevice is not { } device)
            return;

        DropOwnClipboard();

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

        if (CoreData.Settings.EnableRecycle && !permanent && !inBin && !inArchive)
        {
            await RunDeviceOperation(device, FileOperationBase.OperationType.Recycle, Strings.Resources.S_ACTION_RECYCLE, items, AdbExplorerConst.RECYCLE_PATH,
                token => RecycleItems(device, items, token));
            return;
        }

        // The Windows app's wording: the name (or how many), then Delete
        var what = FileActionRules.DescribeItems([.. items.Select(i => i.File!)], _ => items[0].DisplayName);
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

        DropOwnClipboard();
        var source = RestoreSource();
        var items = source.Where(IsRestorable).ToList();
        var restoringAll = ReferenceEquals(source, Items);
        var (conflicting, merge) = await Task.Run(() => RecycleBin.FindRestoreConflicts(device.ID, items, i => i.TrashIndex!, i => i.IsFolderLike && !i.TrashIndex!.IsLink));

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
    private void Copy() => SetClipboard([.. ActionItems.Select(i => i.AsFile())], ClipboardEffect.Copy);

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

        var updated = await RunDeviceOperation(device, FileOperationBase.OperationType.Update, Strings.Resources.S_MENU_UPDATE_MODIFIED,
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

        if (updated)
            ShowModifiedInSearches(device, changes);
    }

    private void ShowModifiedInSearches(LogicalDeviceViewModel device, IEnumerable<(FileItem Item, DateTime Date)> changes)
    {
        foreach (var (item, date) in changes)
        {
            _host.UpdateInSearches(device, item.FullPath, file => file.ModifiedTime = date);
        }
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

    /// <summary>Links the one copied item into the selected or open folder, as the Windows app's Paste link.</summary>
    [RelayCommand(CanExecute = nameof(CanPasteLink))]
    private async Task PasteLink()
    {
        if (ActionDevice is not { } device || !CanPasteLink())
            return;

        var (folder, listing) = PasteTarget(device);
        await TransferOnDevice(device, ClipboardItems, folder, isCut: false, listing, asLink: true);
    }

    private bool CanPasteLink() => Actions.IsPasteLinkEnabled;

    /// <summary>Ctrl+V, which takes several selected items as none.</summary>
    [RelayCommand(CanExecute = nameof(CanPasteByKeyboard))]
    private Task PasteByKeyboard() => Paste();

    private bool CanPasteByKeyboard() => Actions.IsKeyboardPasteEnabled;

    /// <summary>
    /// Pastes into the selected folder or tar, else into the open folder; copies get a new name when theirs is taken.
    /// Packages pasted into the apps drive are installed.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanPaste))]
    private async Task Paste()
    {
        if (ActionDevice is not { } device)
            return;

        var isAppDrive = IsActionAppDrive;
        var (folder, listing) = PasteTarget(device);
        if (_host.SystemClipboardFiles is { Count: > 0 } localFiles)
        {
            if (isAppDrive)
                await InstallLocal(device, localFiles);
            else
                await PushPaths(device, localFiles, folder, listing);

            return;
        }

        if (IsPastingImage)
        {
            await PasteImage(device);
            return;
        }

        if (!CopyPaste.HasClipboardFiles)
            return;

        if (isAppDrive)
        {
            await InstallItems(device, ClipboardItems, CopyPaste.SourceDevice);
            return;
        }

        var isCut = CopyPaste.IsCut;
        var succeeded = await TransferOnDevice(device, ClipboardItems, folder, isCut, listing, source: CopyPaste.SourceDevice);

        // A failed or declined move keeps the items cut, to try again
        if (isCut && succeeded)
            SetClipboard([], ClipboardEffect.None);
    }

    /// <summary>
    /// Copies or moves items into a folder, of the same device or another. Folders merge into those of their name, and taken
    /// files are asked about; a copy into its own folder gets a new name instead.
    /// </summary>
    /// <param name="listing">The folder's items, or null to read its names from the device.</param>
    /// <param name="asLink">Creates symbolic links to the items instead of copies.</param>
    /// <param name="source">The device the items are on, when it isn't the target.</param>
    /// <returns>Whether every item was placed.</returns>
    private async Task<bool> TransferOnDevice(LogicalDeviceViewModel device, IReadOnlyList<FileItem> items, string folder, bool isCut, IEnumerable<FileItem>? listing, bool asLink = false, LogicalDeviceViewModel? source = null)
    {
        var existing = await FolderEntries(device, folder, listing);
        if (source is not null && source.ID != device.ID)
            return !asLink && await TransferBetweenDevices(source, device, items, folder, isCut, existing);

        var taken = existing.Keys.ToHashSet(existing.Comparer);
        if (ArchivePath.TryParse(folder, out var targetArchive, out var targetInside, device.ID))
        {
            // Archives hold no symbolic links, as in the Windows app
            if (asLink)
                return false;

            return await TransferIntoArchive(device, items, targetArchive, targetInside, isCut, existing);
        }

        // Links get a new name when theirs is taken
        var answers = MergeConflicts.MergeAnswers.None;
        if (!asLink)
        {
            if (await ResolveDeviceConflicts(device, items, folder, existing) is not { } resolved)
                return false;

            (items, answers) = resolved;
            if (items.Count == 0)
                return true;
        }

        void Place(TransferOperation operation, CancellationToken token)
        {
            List<string> errors = [];
            HashSet<string> failed = [];
            List<PlacedItem> copied = [];
            void Fail(FileItem item, string error)
            {
                errors.Add(error);
                failed.Add(item.FullPath);
            }

            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();

                if (IsUnder(folder, item.FullPath))
                {
                    Fail(item, string.Format(Strings.Resources.S_PASTE_ANCESTOR, item.Name));
                    continue;
                }

                var isInPlace = IsIn(item, folder);

                // Cutting into the folder it came from leaves it in place
                if (isCut && isInPlace)
                    continue;

                var name = PathHelper.PlacedName(item.Name, asLink || isInPlace, taken);
                var target = ChildPath(folder, name);
                var (replace, skipped) = AnswersFor(answers, item, isInPlace);

                string error;
                bool done;
                if (asLink)
                    done = DeviceFileCommands.Link(device.ID, item.FullPath, target, out error);
                else if (TryExtract(device, item, target, replace, skipped, out error) is { } extracted)
                    done = extracted;
                else if (isCut && item.TrashIndex is { } index)
                    done = RecycleBin.MoveOut(device.ID, item.FullPath, target, index, out error);
                else
                    done = DeviceFileCommands.Place(device.ID, item.FullPath, target, isCut, out error, replace, skipped);

                if (!done)
                {
                    Fail(item, $"{item.Name}: {error.Trim()}");
                    continue;
                }

                // A link has nothing to compare, and what was moved has no source left
                FileSpot origin = item.FullPath;
                if (ArchivePath.TryParse(item.FullPath, out var archive, out var member, device.ID) && member.Length > 0)
                    origin = new(member, archive);
                else if (asLink || isCut)
                    continue;

                copied.Add(new(origin, item.IsFolderLike, target, skipped));
            }

            if (operation.ValidatePlaced(copied, isCut, token) && isCut)
                DeleteExtracted(device, [.. items.Where(i => !failed.Contains(i.FullPath) && answers.SkippedInside(i.FullPath, i.Name).Length == 0)], errors);

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));
        }

        // Each is an Operations entry, as the Windows app's
        FileOperationBase.OperationType type;
        string action;
        if (items.Any(i => IsArchiveMember(device, i)))
            (type, action) = (FileOperationBase.OperationType.Extract, Strings.Resources.S_ACTION_EXTRACT);
        else if (isCut)
            (type, action) = (FileOperationBase.OperationType.Move, Strings.Resources.S_ACTION_MOVE);
        else
            (type, action) = (FileOperationBase.OperationType.Copy, Strings.Resources.S_MENU_COPY);

        return await RunDeviceOperation(device, type, action, items, folder, Place);
    }

    private static bool IsIn(FileItem item, string folder) => ParentPath(item.FullPath) == folder.TrimEnd('/');

    /// <summary>Whether the item goes over what has its name in the target, and the files in it that are skipped. A copy next to itself has neither.</summary>
    private static (bool Replace, string[] Skipped) AnswersFor(MergeConflicts.MergeAnswers answers, FileItem item, bool isInPlace)
    {
        if (isInPlace)
            return (false, []);

        return (answers.IsReplaced(item.FullPath, item.Name), answers.SkippedInside(item.FullPath, item.Name));
    }


    private bool CanPaste() => Actions.PasteEnabled;

    /// <summary>Extracts an archive member to <paramref name="target"/>; null when the item isn't in an archive.</summary>
    private static bool? TryExtract(LogicalDeviceViewModel device, FileItem item, string target, bool replace, IReadOnlyCollection<string> skipped, out string error)
    {
        error = "";
        if (!ArchivePath.TryParse(item.FullPath, out var archive, out var inside, device.ID) || string.IsNullOrEmpty(inside))
            return null;

        try
        {
            ArchiveExtraction.ExtractSelection(device.ID, archive, inside, item.IsFolderLike, target, replace: replace, skipped: skipped);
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
    {
        var entries = await FolderEntries(device, folder, listing);

        return entries.Keys.ToHashSet(entries.Comparer);
    }

    /// <summary>The items in a folder by name: from its listing when known, else read from the device off the UI thread.</summary>
    private static async Task<Dictionary<string, MergeConflicts.DestEntry>> FolderEntries(LogicalDeviceViewModel device, string folder, IEnumerable<FileItem>? listing)
    {
        // Shared storage takes "A" and "a" as one name
        var caseInsensitive = DrivePaths.GetRestrictions(folder, device).CaseInsensitiveNames;
        var comparer = caseInsensitive ? StringComparer.InvariantCultureIgnoreCase : StringComparer.Ordinal;

        if (listing is not null)
            return listing.DistinctBy(i => i.Name, comparer).ToDictionary(i => i.Name, EntryOf, comparer);

        // An unreadable folder has nothing known to collide with
        var listed = await Task.Run(() => MergeConflicts.TryListDeviceFolder(device.ID, folder, comparer)) ?? [];

        return listed.Keys.ToDictionary(name => name, name => MergeConflicts.GetDeviceDestEntry(name, listed), comparer);
    }

    private static MergeConflicts.DestEntry EntryOf(FileItem item)
        => new(true, item.IsFolderLike, item.IsFolderLike ? null : item.Size, item.Modified?.ToUniversalTime());

    /// <summary>Asks about what the items' names, and those inside their folders, collide with at the target; null when cancelled.</summary>
    private Task<MergeConflicts.MergeOutcome<T>?> AskConflicts<T>(
        IReadOnlyList<T> items,
        Func<T, MergeConflicts.ConflictCandidate> describe,
        string sourceFolder,
        string target,
        Func<string, MergeConflicts.DestEntry> getDest,
        IEqualityComparer<string> comparer,
        bool sourceIsLocal,
        bool targetIsLocal,
        LogicalDeviceViewModel device,
        LogicalDeviceViewModel? source = null,
        Func<T, bool>? isInPlace = null)
        => MergeConflicts.Resolve(items, describe, target, getDest, sourceIsLocal, targetIsLocal, device.ID, (StringComparer)comparer, async conflicts =>
        {
            if (Prompts is null)
                return null;

            return await Prompts.ResolveConflictsAsync(sourceFolder, target, conflicts);
        }, source?.ID, isInPlace: isInPlace);

    /// <summary>The conflict dialogs for items put in a device folder; those already in it aren't asked about.</summary>
    private Task<MergeConflicts.MergeOutcome<FileItem>?> ResolveDeviceConflicts(LogicalDeviceViewModel device, IReadOnlyList<FileItem> items, string folder, Dictionary<string, MergeConflicts.DestEntry> existing, LogicalDeviceViewModel? source = null)
        => AskConflicts(items, DescribeItem, CommonFolder(items.Select(i => i.FullPath), source ?? device), folder,
            name => existing.GetValueOrDefault(name), existing.Comparer, sourceIsLocal: false, targetIsLocal: false, device, source,
            isInPlace: item => source is null && IsIn(item, folder));

    /// <summary>A linked folder is placed as a link, so it doesn't merge.</summary>
    private static MergeConflicts.ConflictCandidate DescribeItem(FileItem item)
    {
        var entry = EntryOf(item);

        return new(item.FullPath, item.Name, item.IsFolderLike && item.File is not { IsLink: true }, entry.Size, entry.MtimeUtc);
    }

    /// <summary>Runs a device command off the UI thread, then reloads the folder; failures go to the status bar, or a dialog with a title.</summary>
    /// <param name="select">An item of the open folder to select once it's done, as the Windows app does with new and renamed ones.</param>
    /// <returns>Whether the command succeeded.</returns>
    private async Task<bool> RunAsync(Func<Task> operation, string? select = null, string? errorTitle = null)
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

        if (error is not null && errorTitle is not null && Prompts is { } prompts)
        {
            ReloadAfterChange(path, error: null, select: null);
            await prompts.ShowMessageAsync(errorTitle, error);
        }
        else
            ReloadAfterChange(path, error, select);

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
    /// <summary>Shows the rule a name misses, as the Windows app's rename tooltip words it.</summary>
    private void ShowNameRule(bool isUnixLegal, bool isUnique)
    {
        string rule;
        if (!isUnixLegal)
            rule = Strings.Resources.S_POPUP_UNIX_NAMING;
        else if (!isUnique)
            rule = Strings.Resources.S_POPUP_UNIQUE_NAME;
        else
            rule = Strings.Resources.S_POPUP_RESTRICTED_NAMING;

        Status = $"\u2717 {rule}";
    }

    private string? ValidateNewName(string? name, FileItem? renaming, IReadOnlySet<string>? taken = null)
    {
        if (name is null)
            return null;

        var trimmed = name.Trim();

        // The Windows app's rules: legal on the device, under the drive's naming rules, and unique there
        var check = CheckNewName(trimmed, renaming, taken);
        if (check.Allows(NamingRestrictions(renaming)))
            return trimmed;

        // The checklist shows that the name is still being looked up
        if (IsCheckingName)
            return null;

        ShowNameRule(check.UnixLegal, check.Unique);

        return null;
    }

    /// <summary>A new item's name not taken in the folder, as the Windows app's: "New folder", "New folder 1"…</summary>
    private string UniqueName(string name) => PathHelper.DuplicateFile((ActionListing ?? []).Select(i => i.Name), name);

    private static string ChildPath(string folder, string name) => $"{folder.TrimEnd('/')}/{name}";
}

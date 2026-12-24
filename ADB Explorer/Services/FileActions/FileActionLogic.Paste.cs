using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

internal static partial class FileActionLogic
{
    public static void IsPasteEnabled()
    {
        // Do not update if drag is active
        if (Data.CopyPaste.IsDrag)
            return;

        if (!Data.CopyPaste.HasFiles)
        {
            ActionFlags.CutItemsCount.Value = "";

            if (CanPasteClipboardImage())
            {
                SetClipboardImagePasteLabels(ActionFlags);
                if (!ReferenceEquals(ActionFlags, Data.FileActions))
                    SetClipboardImagePasteLabels(Data.FileActions);

                ActionFlags.PasteEnabled = true;
                ActionFlags.IsKeyboardPasteEnabled = true;
                return;
            }

            ResetPasteImageLabels(ActionFlags);
            if (!ReferenceEquals(ActionFlags, Data.FileActions))
                ResetPasteImageLabels(Data.FileActions);

            ActionFlags.PasteEnabled = false;
            ActionFlags.IsKeyboardPasteEnabled = false;
            return;
        }

        SetPasteLabels(ActionFlags);
        if (!ReferenceEquals(ActionFlags, Data.FileActions))
            SetPasteLabels(Data.FileActions);

        if (!ActionFlags.IsPasteStateVisible)
        {
            ActionFlags.PasteEnabled = false;
            ActionFlags.IsKeyboardPasteEnabled = false;
            return;
        }

        FileActionRules.ApplyPaste(PasteRequest(), Data.CopyPaste, ActionFlags, ActionFlags.IsAppDrive);
    }

    // Each FileActionsEnable is its own tab's - a shared/cached BaseIcon here would have its one
    // WPF element pulled into whichever tab's toolbar last bound it, leaving the rest blank.
    private static void SetClipboardImagePasteLabels(FileActionsEnable actions)
    {
        actions.PasteDescription.Value = Strings.Resources.S_MENU_PASTE_IMAGE;
        actions.PasteIcon.Value = new BaseIcon(new ClipboardImageIcon(), 18);
        actions.ContextPasteIcon.Value = new BaseIcon(new ClipboardImageIcon(), 16);
    }

    private static void ResetPasteImageLabels(FileActionsEnable actions)
    {
        actions.PasteIcon.Value = new BaseIcon(new PasteIcon(), 18);
        actions.ContextPasteIcon.Value = new BaseIcon(new PasteIcon(), 16);
    }

    private static void SetPasteLabels(FileActionsEnable actions)
    {
        ResetPasteImageLabels(actions);

        actions.CutItemsCount.Value = Data.CopyPaste.Files.Length.ToString();
        actions.PasteDescription.Value = FileActionRules.PasteDescription(Data.CopyPaste, actions.IsAppDrive);
    }

    private static PasteRequest PasteRequest()
    {
        // Items of the recycle bin are only moved out of it, on their own device
        var isForeignTrash = Data.CopyPaste.IsFromTrash && !Data.CopyPaste.IsFromDevice(ActionDevice);

        // Virtual files are named by their descriptors
        IReadOnlyList<string>? names = null;
        if (Data.CopyPaste is { IsWindows: true, IsVirtual: true } virtualFiles
            && virtualFiles.Descriptors.Length == virtualFiles.Files.Length)
        {
            names = [.. virtualFiles.Descriptors.Select(d => d.Name)];
        }

        return new(ActionDevice,
                   [.. Data.SelectedFiles ?? []],
                   ActionPath,
                   IsSearchResults: ActionFlags.IsSearchMode && FileHelper.IsSearchLocation(ActionPath),
                   IsForbidden: ActionFlags.IsRecycleBin || ActionList.ForbidPaste || isForeignTrash)
        {
            Names = names,
            IsListed = path => Data.DirList?.FileList.Any(f => f.FullPath == path) is true,
        };
    }

    public static DragDropEffects EnableDropPaste(FileClass? target = null)
    {
        if (!Data.CopyPaste.CurrentFiles.Any())
            return DragDropEffects.None;

        var pastingInDescendant = Data.CopyPaste.DragFiles.Length == 1
            && Data.CopyPaste.CurrentFiles.First().Relation(Data.CurrentPath) is RelationType.Descendant or RelationType.Self;

        if (pastingInDescendant || Data.FileActions.IsRecycleBin)
            return DragDropEffects.None;

        if (target is null && Data.FileActions.IsSearchMode)
            return DragDropEffects.None;

        if (Data.CopyPaste.IsFromTrash)
            return Data.CopyPaste.IsSelf ? DragDropEffects.Move : DragDropEffects.None;

        string targetPath = target switch
        {
            null => Data.CurrentPath,
            _ when target.IsLink => target.LinkTarget,
            _ => target.FullPath,
        };

        var deviceId = Data.ActiveDevice?.ID ?? "";
        targetPath = ArchiveHelper.ResolvePasteTargetPath(targetPath, deviceId);

        if (IsDraggedDrive(DriveHelper.GetCurrentDrive(targetPath, Data.ActiveDevice), Data.ActiveDevice))
            return DragDropEffects.None;

        if (!DriveHelper.IsModificationAllowedAt(targetPath, deviceId))
            return DragDropEffects.None;

        var intoArchive = ArchivePath.IsArchivePath(targetPath, deviceId);
        if (intoArchive && !ArchiveHelper.CanPasteIntoArchive(targetPath, deviceId))
            return DragDropEffects.None;

        UpdatePastingRestrictions(targetPath, [.. Data.CopyPaste.CurrentFiles.Select(f => f.FullPath)]);

        var fromArchive = ArchiveExtract.IsArchiveSource(Data.CopyPaste.CurrentFiles, deviceId);
        // Archive → archive not supported.
        if (intoArchive && fromArchive)
            return DragDropEffects.None;

        var result = DragDropEffects.Copy;
        // Link and archive targets are incompatible; archive extract is copy-only for sources.
        if (!intoArchive
            && !fromArchive
            && HasRootShell
            && Data.CopyPaste.IsSelf
            && DriveHelper.GetRestrictions(targetPath).NoSymbolicLinks is not true
            && Data.CopyPaste.CurrentFiles.Count() == 1)
            result |= DragDropEffects.Link;

        if (Data.FileActions.IsPastingIllegalNaming)
            return DragDropEffects.None;

        if (target is null)
        {
            if (Data.CopyPaste.IsDraggedFrom(Data.CurrentPath))
                return result;
        }
        else
        {
            if (!ArchiveHelper.IsPasteTargetContainer(target, deviceId))
                return DragDropEffects.None;

            pastingInDescendant = (Data.CopyPaste.DragFiles.Length == 1 && Data.CopyPaste.CurrentFiles.First().FullPath == target.FullPath)
                || Data.CopyPaste.IsDraggedFrom(target.FullPath);
        }

        if (pastingInDescendant)
            return DragDropEffects.None;

        // Archive extract is copy-only.
        return fromArchive ? result : result | DragDropEffects.Move;
    }

    /// <summary>
    /// Whether <paramref name="drive"/> on <paramref name="device"/> is the drive being dragged: like a dragged folder,
    /// neither it nor its folders take the drop. Its root's path may not match the drive's (a linked one), so it goes by the drive.
    /// </summary>
    private static bool IsDraggedDrive(DriveViewModel? drive, LogicalDeviceViewModel? device)
        => Data.CopyPaste.SelfDragDrive is { } dragged
        && drive is not null
        && dragged.Path == drive.Path
        && Data.CopyPaste.IsFromDevice(device);

    public static DragDropEffects EnableTreeDropPaste(NavigationTreeNode target)
    {
        var isUnnamed = Data.CopyPaste.HasUnnamedFiles;
        if (!Data.CopyPaste.CurrentFiles.Any() && !isUnnamed)
            return DragDropEffects.None;

        if (target.Device is not null || target.IsTemp || target.IsInEditMode)
            return DragDropEffects.None;

        var drive = target.Drive ?? DriveHelper.GetCurrentDrive(target.Path, target.OwnerDevice);
        if (drive is null)
            return DragDropEffects.None;

        if (drive.Type is AbstractDrive.DriveType.Trash || IsDraggedDrive(drive, target.OwnerDevice))
            return DragDropEffects.None;

        if (target.Drive?.Type is AbstractDrive.DriveType.Root)
            return DragDropEffects.None;

        var deviceId = target.OwnerDevice?.ID ?? Data.ActiveDevice?.ID ?? "";

        if (drive.Type is AbstractDrive.DriveType.Package)
        {
            if (Data.CopyPaste.IsSelf && Data.FileActions.IsAppDrive)
                return DragDropEffects.None;

            return FileHelper.AllFilesAreApks(Data.CopyPaste.DragFiles)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        var targetPath = ArchiveHelper.ResolvePasteTargetPath(target.DropTargetPath, deviceId);
        if (!DriveHelper.IsModificationAllowedAt(targetPath, deviceId))
            return DragDropEffects.None;

        if (ArchivePath.IsArchivePath(targetPath, deviceId)
            && !ArchiveHelper.CanPasteIntoArchive(targetPath, deviceId))
            return DragDropEffects.None;

        if (Data.CopyPaste.IsFromTrash)
            return Data.CopyPaste.IsFromDevice(target.OwnerDevice) ? DragDropEffects.Move : DragDropEffects.None;

        // Names known only at the drop can't be checked here
        if (!isUnnamed)
        {
            UpdatePastingRestrictions(targetPath, [.. Data.CopyPaste.CurrentFiles.Select(f => f.FullPath)]);
            if (Data.FileActions.IsPastingIllegalNaming)
                return DragDropEffects.None;
        }

        var fromArchive = ArchiveExtract.IsArchiveSource(Data.CopyPaste.CurrentFiles, deviceId);
        var intoArchive = ArchivePath.IsArchivePath(targetPath, deviceId);
        if (intoArchive && fromArchive)
            return DragDropEffects.None;

        if (Data.CopyPaste.CurrentSource.HasFlag(CopyPasteService.DataSource.Android))
        {
            var sameDevice = Data.CopyPaste.IsFromDevice(target.OwnerDevice);
            if (sameDevice)
            {
                foreach (var file in Data.CopyPaste.CurrentFiles)
                {
                    var relation = FileHelper.RelationFrom(file.FullPath, targetPath);
                    if (relation is RelationType.Self or RelationType.Descendant)
                        return DragDropEffects.None;
                }
            }

            var result = DragDropEffects.Copy;
            if (!intoArchive
                && !fromArchive
                && target.OwnerDevice?.HasRootShell == true
                && sameDevice
                && DriveHelper.GetRestrictions(targetPath, target.OwnerDevice).NoSymbolicLinks is not true
                && Data.CopyPaste.CurrentFiles.Count() == 1)
                result |= DragDropEffects.Link;

            return fromArchive ? result : result | DragDropEffects.Move;
        }

        if (Data.CopyPaste.CurrentSource.HasFlag(CopyPasteService.DataSource.Virtual))
            return DragDropEffects.Copy;

        if (ArchiveHelper.CanPasteIntoArchive(targetPath, deviceId))
            return DragDropEffects.Copy | DragDropEffects.Move;

        return DragDropEffects.Move | DragDropEffects.Copy;
    }

    private static void UpdatePastingRestrictions(string targetPath, string[] files)
    {
        if (ActionFlags.IsAppDrive)
        {
            ActionFlags.IsPastingIllegalNaming = Data.CopyPaste.IsSelf
                && DriveHelper.GetRestrictions(files[0]).RestrictedNaming;
            ActionFlags.IsPastingRenamed = false;
            return;
        }

        FileActionRules.ApplyPastedNames(ActionFlags, targetPath, ActionDevice, files);
    }

    public static void PasteFiles(IEnumerable<FileClass> selectedFiles, bool isLink = false)
    {
        // Toolbar and keyboard paste share this executor - CanExecute already applied the
        // stricter (non-keyboard) selection rule for toolbar/context, so a multi-selection
        // can only reach here via the keyboard's more lenient gating.
        if (!Data.CopyPaste.HasFiles && CanPasteClipboardImageAtSelection(isKeyboard: true))
        {
            BeginPasteClipboardImage();
            return;
        }

        Data.CopyPaste.AcceptDataObject(Clipboard.GetDataObject(), selectedFiles, isLink);

        IsPasteEnabled();
    }

    public static void CutItems(bool isCopy = false)
    {
        if (ActionFlags.IsAppDrive)
            CopyPackages(Data.SelectedPackages);
        else
            CutFiles(Data.SelectedFiles, isCopy);
    }

    public static void CutFiles(IEnumerable<FileClass> items, bool isCopy = false)
    {
        var itemsToCut = HasRootShell
                    ? items : items.Where(file => file.Type is FileType.File or FileType.Folder);

        ActionFlags.CopyEnabled = !isCopy;
        ActionFlags.CutEnabled = isCopy;

        IsPasteEnabled();

        var dropEffect = isCopy ? DragDropEffects.Copy : DragDropEffects.Move;
        var vfdo = AdbDataObject.PrepareTransfer(itemsToCut, dropEffect);
        if (vfdo is null)
            return;

        // Mark clipboard as self immediately so paste enablement works while descriptors
        // (and archive extract staging) finish asynchronously.
        Data.CopyPaste.UpdateSelfVFDO(isDrag: false, pasteEffect: dropEffect);
        vfdo.TrySetClipboard(dropEffect);
        Data.CopyPaste.MarkSelfClipboardWritten();
    }

    public static void CopyLinkFiles(IEnumerable<FileClass> items)
    {
        var itemsToCopy = items;

        ActionFlags.CopyEnabled = true;
        ActionFlags.CutEnabled = true;

        IsPasteEnabled();

        var dropEffect = DragDropEffects.Link;
        var vfdo = AdbDataObject.PrepareTransfer(itemsToCopy, dropEffect);
        if (vfdo is null)
            return;

        Data.CopyPaste.UpdateSelfVFDO(isDrag: false, pasteEffect: dropEffect);
        vfdo.TrySetClipboard(dropEffect);
        Data.CopyPaste.MarkSelfClipboardWritten();
    }

    private static string GetUiPasteTargetPath()
        => FileActionRules.PasteTarget([.. Data.SelectedFiles ?? []], ActionPath, ActionDevice?.ID ?? "");
}

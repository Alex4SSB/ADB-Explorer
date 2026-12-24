using ADB_Explorer.Helpers;
using ADB_Explorer.ViewModels;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

/// <summary>Where the clipboard's items would be pasted.</summary>
/// <param name="Folder">The folder that's open, or that a tree node or drive card is in.</param>
/// <param name="IsSearchResults">The open list is of search results, so only an item selected in it can take the paste.</param>
/// <param name="IsForbidden">The list takes no paste at all, such as the recycle bin.</param>
public sealed record PasteRequest(
    LogicalDeviceViewModel? Device,
    IReadOnlyList<FileClassBase> Selection,
    string Folder,
    bool IsSearchResults = false,
    bool IsForbidden = false)
{
    /// <summary>The names the pasted items will have, when they aren't those of the clipboard's paths.</summary>
    public IReadOnlyList<string>? Names { get; init; }

    /// <summary>Whether a path is in the open list.</summary>
    public Func<string, bool> IsListed { get; init; } = _ => false;
}

/// <summary>Paste and archive rules.</summary>
public static partial class FileActionRules
{
    private static string PathOf(FileClassBase item) => item.IsLink ? item.LinkTarget : item.FullPath;

    /// <summary>
    /// Where a paste, push or extraction goes: into the one selected item when it holds others
    /// (a folder, or a tar the device can change), else into <paramref name="folder"/>.
    /// </summary>
    public static string PasteTarget(IReadOnlyCollection<FileClassBase> selection, string folder, string deviceId)
    {
        if (selection.Count != 1 || selection.First() is not { } item || !ArchiveEditing.IsPasteTarget(item, deviceId))
            return folder;

        return ArchiveEditing.ResolvePasteTarget(PathOf(item), deviceId);
    }

    /// <summary>What Paste is called for the items on the clipboard.</summary>
    public static string PasteDescription(CopyPasteServiceBase clipboard, bool isAppDrive)
    {
        var count = clipboard.Files.Length;
        if (isAppDrive && count == 1)
        {
            var name = PathHelper.GetFullName(clipboard.Files[0]);

            return string.Format(Strings.Resources.S_DRAG_INSTALL_SINGLE, name[..^PathHelper.GetExtension(name).Length]);
        }

        if (isAppDrive)
            return Strings.Plurals.InstallApks(count);

        return clipboard.IsCut ? Strings.Plurals.PasteCutItems(count) : Strings.Plurals.PasteCopiedItems(count);
    }

    /// <summary>Paste from the menu and by keyboard, for a clipboard that holds files. Into the apps drive, packages are installed.</summary>
    public static void ApplyPaste(PasteRequest request, CopyPasteServiceBase clipboard, FileActionsEnableBase actions, bool isAppDrive)
    {
        if (isAppDrive)
        {
            actions.PasteEnabled = PathHelper.AllFilesAreApks(clipboard.Files);
            actions.IsKeyboardPasteEnabled = false;
            return;
        }

        // A copied link is only pasted as one
        var canPaste = clipboard.PasteEffect is not ClipboardEffect.Link;
        actions.PasteEnabled = canPaste && CanPaste(request, clipboard, actions, isKeyboard: false);
        actions.IsKeyboardPasteEnabled = canPaste && CanPaste(request, clipboard, actions, isKeyboard: true);
    }

    /// <summary>
    /// Whether the clipboard's items can be pasted. The keyboard takes several selected items as none,
    /// and pastes another copy next to the copied item while it, or its last copy, is selected.
    /// </summary>
    private static bool CanPaste(PasteRequest request, CopyPasteServiceBase clipboard, FileActionsEnableBase actions, bool isKeyboard)
    {
        if (request.IsForbidden)
            return false;

        var deviceId = request.Device?.ID ?? "";
        var files = clipboard.Files;

        // The same path on another device is another folder
        var sameDevice = clipboard.IsFromDevice(request.Device);

        actions.IsPastingInDescendant = sameDevice
            && files.Length == 1
            && PathHelper.RelationFrom(files[0], request.Folder) is RelationType.Descendant or RelationType.Self;

        if (actions.IsPastingInDescendant)
            return false;

        var selection = request.Selection;
        if (isKeyboard && selection.Count > 1)
            selection = [];

        if (selection.Count > 1)
            return false;

        var selected = selection.Count == 1 ? selection[0] : null;
        var intoSelected = selected is not null && ArchiveEditing.IsPasteTarget(selected, deviceId);
        var target = PasteTarget(selection, request.Folder, deviceId);
        if (!intoSelected && request.IsSearchResults)
            return false;

        if (ArchivePath.IsArchivePath(target, deviceId) && !ArchiveEditing.CanEditInside(target, deviceId))
            return false;

        ApplyPastedNames(actions, target, request.Device, request.Names ?? files);
        if (actions.IsPastingIllegalNaming)
            return false;

        if (selected is null)
        {
            actions.IsPastingInDescendant = sameDevice && clipboard.IsCut && clipboard.AreAllIn(target);
        }
        else if (!intoSelected)
        {
            // When duplicating a file several times by keyboard, the selection is the previous copy
            if (!isKeyboard || clipboard.PasteEffect is not ClipboardEffect.Copy || !request.IsListed(files[0]))
                return false;
        }
        else
        {
            actions.IsPastingInDescendant = sameDevice
                && (files.Any(file => NavigationTreeNode.PathsEqual(file, selected.FullPath))
                    || clipboard.AreAllIn(selected.FullPath));
        }

        return !actions.IsPastingInDescendant && DrivePaths.IsModificationAllowedAt(target, deviceId);
    }

    /// <summary>
    /// How the target takes the items' names. With names substituted, those it refuses only rename the copies there.
    /// </summary>
    public static void ApplyPastedNames(FileActionsEnableBase actions, string targetPath, LogicalDeviceViewModel? device, IReadOnlyList<string> files)
    {
        var substitute = CoreData.Settings?.SubstituteIllegalNames is true;
        var hasIllegal = HasIllegalNames(targetPath, device, files);

        actions.IsPastingIllegalNaming = hasIllegal && !substitute;
        actions.IsPastingRenamed = hasIllegal && substitute;
    }

    private static bool HasIllegalNames(string targetPath, LogicalDeviceViewModel? device, IReadOnlyList<string> files)
        => DrivePaths.GetRestrictions(targetPath, device).RestrictedNaming
            && !PathHelper.FileNameLegal(files.Select(PathHelper.GetFullName), RenameTarget.RestrictedNaming);

    /// <summary>What a target allows to be done with items dragged from a device; which one happens is up to the keys held.</summary>
    /// <param name="files">The dragged items' paths.</param>
    public static ClipboardEffect AllowedDrop(IReadOnlyList<string> files, LogicalDeviceViewModel source, string targetPath, LogicalDeviceViewModel target)
    {
        if (files.Count == 0)
            return ClipboardEffect.None;

        var sameDevice = source.ID == target.ID;
        if (sameDevice && files.Any(file => PathHelper.RelationFrom(file, targetPath) is RelationType.Self or RelationType.Descendant))
            return ClipboardEffect.None;

        // Items of the recycle bin are only moved out of it, on their own device
        var intoArchive = ArchivePath.IsArchivePath(targetPath, target.ID);
        if (RecycleBin.IsInTrash(PathHelper.GetParentPath(files[0])))
            return sameDevice && !intoArchive ? ClipboardEffect.Move : ClipboardEffect.None;

        var fromArchive = files.Any(file => ArchivePath.IsArchivePath(file, source.ID));
        if (intoArchive && fromArchive)
            return ClipboardEffect.None;

        if (!AcceptsNames(targetPath, target, files))
            return ClipboardEffect.None;

        // Archive members are extracted, so they're only copied
        if (fromArchive)
            return ClipboardEffect.Copy;

        // Items already there can't move to where they are
        var result = ClipboardEffect.Copy;
        if (!sameDevice || files.Any(file => !NavigationTreeNode.PathsEqual(PathHelper.GetParentPath(file), targetPath)))
            result |= ClipboardEffect.Move;

        if (sameDevice && files.Count == 1 && !intoArchive && target.HasRootShell && !DrivePaths.GetRestrictions(targetPath, target).NoSymbolicLinks)
            result |= ClipboardEffect.Link;

        return result;
    }

    /// <summary>
    /// Whether a folder can hold the items under their names, or lookalikes when those are substituted.
    /// Items of one name are asked about when they're transferred.
    /// </summary>
    public static bool AcceptsNames(string targetPath, LogicalDeviceViewModel? device, IReadOnlyList<string> files)
        => CoreData.Settings?.SubstituteIllegalNames is true || !HasIllegalNames(targetPath, device, files);

    /// <summary>One item of this device, copied or its link copied, into a folder that can hold symbolic links.</summary>
    public static void ApplyPasteLink(FileActionContext c, FileActionsEnableBase actions, PasteRequest request, CopyPasteServiceBase clipboard)
    {
        // Search results have no folder of their own to link into
        string? target;
        if (!c.HasFileSelection)
            target = c.IsSearchMode ? null : request.Folder;
        else if (c.SelectedItem is { IsDirectory: true } folder)
            target = PathOf(folder);
        else
            target = null;

        actions.IsPasteLinkEnabled = target is not null
            && !c.IsAppDrive
            && !c.IsRecycleBin
            && !request.IsForbidden
            && c.HasRoot
            && clipboard.Files.Length == 1
            && clipboard.IsFromDevice(c.Device)
            && clipboard.PasteEffect is ClipboardEffect.Copy or ClipboardEffect.Link
            && !ArchivePath.IsArchivePath(target, c.DeviceId)
            && DrivePaths.GetRestrictions(target, c.Device) is { NoSymbolicLinks: false, ReadOnly: false };
    }

    /// <summary>The single selected archive that can be browsed, outside an archive and the special drives.</summary>
    public static FileClassBase? SelectedArchive(FileActionContext c)
    {
        if (c.SelectedItem is not { } item || c.DeviceId is not { } deviceId || c.IsAppDrive || c.IsRecycleBin || !c.IsRegularItem)
            return null;

        return ArchiveFormats.CanNavigateIntoArchive(item.FullPath, item.FullName, deviceId, c.IsArchive) ? item : null;
    }

    /// <summary>The clipboard holds one copied archive file, not items inside one.</summary>
    public static string? CopiedArchive(CopyPasteServiceBase clipboard, LogicalDeviceViewModel? device)
    {
        if (device is null || !clipboard.IsFromDevice(device) || clipboard is not { PasteEffect: ClipboardEffect.Copy, Files: [var path] })
            return null;

        if (ArchivePath.IsArchivePath(path, device.ID) || !ArchiveFormats.IsNavigableArchive(PathHelper.GetFullName(path), device.ID))
            return null;

        return path;
    }

    /// <summary>
    /// Copy contents, Extract here, Compress to and app backup. The first two are of the selected archive, or a copied one
    /// for Extract here, and go once the clipboard holds that archive's contents.
    /// </summary>
    /// <param name="folder">The folder the selection is in.</param>
    public static void ApplyArchives(FileActionContext c, FileActionsEnableBase actions, string folder, CopyPasteServiceBase clipboard)
    {
        var deviceId = c.DeviceId ?? "";
        bool CanExtractTo(string target) => !ArchivePath.IsArchivePath(target, deviceId) && DrivePaths.IsModificationAllowedAt(target, deviceId);

        var archive = SelectedArchive(c);
        var isContentsCopied = archive is not null && IsContentsCopied(archive.FullPath, c.Device, clipboard);

        actions.IsCopyContentsEnabled = archive is not null && !isContentsCopied;
        actions.IsExtractHereEnabled = (archive is not null && !isContentsCopied && CanExtractTo(folder))
            || (CopiedArchive(clipboard, c.Device) is not null && CanExtractTo(PasteTarget(c.Selection, folder, deviceId)));

        var tarAvailable = c.DeviceId is not null && ShellCommands.TarExists(c.DeviceId);

        actions.IsCompressToEnabled.Value = actions.NewEnabled && !c.IsArchive && tarAvailable;
        actions.IsCompressToContextEnabled = actions.IsCompressToEnabled && c.HasFileSelection;

        actions.BackupPackageEnabled = c.IsAppDrive && c.HasPackageSelection && tarAvailable && c.IsNotRecovery;
    }

    private static bool IsContentsCopied(string archive, LogicalDeviceViewModel? device, CopyPasteServiceBase clipboard)
    {
        if (!clipboard.IsFromDevice(device) || clipboard.PasteEffect is not ClipboardEffect.Copy)
            return false;

        return clipboard.Files.AnyAll(path => ArchivePath.TryParse(path, out var parent, out var inside, device!.ID)
            && !string.IsNullOrEmpty(inside)
            && string.Equals(parent, archive, StringComparison.Ordinal));
    }
}

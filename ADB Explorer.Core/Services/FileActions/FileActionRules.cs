using ADB_Explorer.Helpers;
using ADB_Explorer.ViewModels;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

/// <summary>
/// The rules that decide which file actions are enabled, shared by every UI. Each method fills one group;
/// apps call them in order and add what only they have (recycle bin, paste, name checks, tar support).
/// </summary>
public static partial class FileActionRules
{
    /// <summary>Every shared group, for an app that has nothing to add between them.</summary>
    public static void ApplyAll(FileActionContext c, FileActionsEnableBase actions)
    {
        ApplySelection(c, actions);
        ApplyPackages(c, actions);
        ApplyNavigation(c, actions);
        ApplyCreate(c, actions);
        ApplyDelete(c, actions);
        ApplyTransfers(c, actions);
        ApplyListRestrictions(c, actions);
    }

    public static void ApplySelection(FileActionContext c, FileActionsEnableBase actions)
    {
        actions.IsRegularItem = c.IsRegularItem;
        actions.IsFollowLinkEnabled = c.IsFollowLinkEnabled;
        actions.IsOpenItemLocationEnabled = !c.IsRecycleBin && c.IsSearchMode && !c.IsFolderFilter && c.SelectedItem is not null;
        actions.IsArchive = c.IsArchive;

        // With a single folder selected, paste targets that folder rather than the listing.
        var pasteTargetWritable = c.IsSelectedPasteTarget ? c.IsSelectedTargetModifiable : c.IsWritable;

        actions.IsCurrentLocationReadOnly = (c.IsExplorerFolder || c.CanPasteIntoTar) && !pasteTargetWritable;
        actions.IsSelectionFuseProtectedAndroidRoot = c.HasFileSelection && c.FuseProtectedRoot;

        actions.IsSelectionConflictingNames = c.Restrictions.CaseInsensitiveNames
            && c.Selection.Select(f => f.FullName).Distinct(StringComparer.InvariantCultureIgnoreCase).Count() != c.Selection.Count;
    }

    public static void ApplyPackages(FileActionContext c, FileActionsEnableBase actions)
    {
        actions.IsApkActionsVisible.Value = c.EnableApk && c.Device is not null;
        actions.PushPackageEnabled = actions.IsApkActionsVisible && c.IsNotRecovery;

        actions.UninstallPackageEnabled = c.IsAppDrive && c.HasPackageSelection;
        actions.ContextPushPackagesEnabled = c.IsAppDrive && !c.HasPackageSelection;

        actions.IsOpenApkLocationEnabled = c.IsAppDrive && c.SinglePackageSelected;

        // APK enabled in settings, all selected files are installable (or app backups), not in trash or recovery.
        var allInstallOrBackup = c.Selection.AnyAll(file => file.IsInstallApk || PathHelper.IsApkBackup(file.FullName));

        actions.PackageActionsEnabled = c.EnableApk
            && allInstallOrBackup
            && !c.IsRecycleBin
            && c.IsNotRecovery;

        actions.SubmenuUninstallEnabled = c.Selection.AnyAll(file => file.IsInstallApk) && c.IsNotRecovery;
        actions.InstallPackageEnabled = c.IsNotRecovery;
    }

    /// <summary>
    /// Folder, archive or drive location that opens in a new tab, or null when the item can't. In search mode
    /// any other item opens its containing folder, as its results come from all over.
    /// </summary>
    public static string? NewTabPath(object? item, LogicalDeviceViewModel device, bool isAppDrive, bool isArchive, bool isSearchMode)
    {
        return item switch
        {
            DriveViewModel drive => drive.Path,
            FileClassBase { Type: FileType.Folder } folder => string.IsNullOrEmpty(folder.LinkTarget) ? folder.FullPath : folder.LinkTarget,
            FileClassBase archive when !isAppDrive
                && ArchiveFormats.CanNavigateIntoArchive(archive.FullPath, archive.FullName, device.ID, isArchive) => ArchivePath.Join(archive.FullPath, ""),
            FileClassBase file when isSearchMode && !isAppDrive => PathHelper.GetParentPath(file.FullPath),
            _ => null,
        };
    }

    public static void ApplyNavigation(FileActionContext c, FileActionsEnableBase actions)
    {
        actions.IsRefreshEnabled = c.IsDriveViewVisible || c.IsExplorerVisible;
        actions.IsPushMenuVisible.Value = !c.IsSearchMode;

        actions.IsCopyCurrentPathEnabled = c.IsExplorerVisible
            && !c.IsRecycleBin
            && !c.IsAppDrive
            && !c.IsSearchMode;

        if (c.IsAppDrive)
            actions.IsCopyItemPathEnabled = c.SinglePackageSelected;
        else
            actions.IsCopyItemPathEnabled = c.SingleFileSelected && !c.IsRecycleBin;

        actions.CopyPathDescription.Value = c.IsAppDrive
            ? Strings.Resources.S_COPY_APK_NAME
            : Strings.Resources.S_COPY_PATH;
    }

    public static void ApplyCreate(FileActionContext c, FileActionsEnableBase actions)
    {
        // Push into modifiable tar is allowed; New File/Folder inside modifiable tar is allowed.
        var isSearchFolderTarget = c.IsSearchMode && c.SelectedItem is { IsDirectory: true };

        actions.PushFilesFoldersEnabled = c.IsWritable && (c.IsExplorerFolder || c.CanPasteIntoTar || isSearchFolderTarget);
        actions.NewEnabled = c.IsWritable && (c.IsExplorerFolder || c.CanPasteIntoTar);
        actions.IsNewMenuVisible.Value = c.IsExplorerVisible
            && !c.IsRecycleBin
            && !c.IsAppDrive
            && actions.NewEnabled;

        // A selected folder is the push target, so its own path decides writability,
        // not the listing it sits in (e.g. /data selected from the read-only root).
        bool contextPushWritable;
        if (c.IsSelectedPasteTarget)
            contextPushWritable = c.IsSelectedTargetModifiable;
        else
            contextPushWritable = c.IsWritable && c.ArchiveAllowsModify && !c.IsSearchMode && !c.HasFileSelection;

        actions.ContextPushEnabled = contextPushWritable
            && !c.IsRecycleBin
            && !c.IsAppDrive;

        var contextNewOnFolder = c.IsTreeList && c.SelectedItem is { IsDirectory: true };

        actions.ContextNewEnabled = c.IsWritable
            && !c.IsRecycleBin
            && !c.IsAppDrive
            && !c.IsSearchMode
            && c.ArchiveAllowsModify
            && !c.ForbidNew
            && (!c.HasFileSelection || contextNewOnFolder);

        actions.UpdateModifiedEnabled = c.IsWritable
            && !c.IsRecycleBin
            && c.Selection.AnyAll(file => file.Type is FileType.File && !file.IsApk && !file.IsLink);

        actions.IsContextSortViewEnabled = c.IsExplorerVisible
            && !c.IsTreeList
            && !c.HasFileSelection
            && !c.HasPackageSelection;
    }

    /// <summary>Delete outside the recycle bin, whose own rules stay with the app that has one.</summary>
    public static void ApplyDelete(FileActionContext c, FileActionsEnableBase actions)
    {
        actions.DeleteEnabled = c.IsWritable
            && !c.FuseProtectedRoot
            && c.HasFileSelection
            && (c.HasRoot || c.Selection.All(CanDeleteWithoutRoot))
            && c.ArchiveAllowsModify;

        actions.RestoreEnabled = false;
    }

    /// <summary>Files, folders, and links of any kind, as deleting a link leaves its target alone; not devices and sockets.</summary>
    public static bool CanDeleteWithoutRoot(FileClassBase item) => item.IsLink || item.Type is FileType.File or FileType.Folder;

    /// <summary>
    /// What Delete and Restore are called: Delete empties the recycle bin with nothing selected in it, or with its
    /// drive selected; the context menu's also tells when it skips the bin.
    /// </summary>
    /// <param name="isPermanent">Shift is held, which deletes without recycling.</param>
    public static void ApplyDeleteDescriptions(FileActionContext c, FileActionsEnableBase actions, bool isTrashDriveSelected, bool isPermanent)
    {
        var description = Strings.Resources.S_DELETE_ACTION;
        if (c.IsRecycleBin && c.HasFileSelection)
            description = Strings.Resources.S_PERM_DEL;
        else if (c.IsRecycleBin || isTrashDriveSelected)
            description = Strings.Resources.S_EMPTY_TRASH;

        actions.DeleteDescription.Value = description;

        if (description == Strings.Resources.S_DELETE_ACTION && (c.IsArchive || isPermanent))
            description = Strings.Resources.S_PERM_DEL;

        actions.ContextDeleteDescription.Value = description;

        actions.RestoreDescription.Value = c.IsRecycleBin && !c.HasFileSelection
            ? Strings.Resources.S_RESTORE_ALL
            : Strings.Resources.S_RESTORE_ACTION;
    }

    /// <summary>Only a delete that skips the recycle bin asks for confirmation.</summary>
    public static bool DeleteOpensDialog(string description)
        => description != Strings.Resources.S_DELETE_ACTION || !CoreData.Settings.EnableRecycle;

    /// <summary>The items as a confirmation names them: a single one's name, or how many files, folders or items.</summary>
    public static string DescribeItems(IReadOnlyCollection<FileClassBase> items, Func<FileClassBase, string> nameOf)
    {
        if (items.Count == 1)
            return nameOf(items.First());

        if (items.All(item => item.IsDirectory))
            return Strings.Plurals.Folders(items.Count);

        if (items.All(item => !item.IsDirectory))
            return Strings.Plurals.Files(items.Count);

        return Strings.Plurals.Items(items.Count);
    }

    /// <summary>"Push to {folder}": the single selected folder, else the listed one.</summary>
    public static string PushDescription(FileActionContext c)
    {
        string? target;
        if (c.IsSelectedPasteTarget && c.SelectedItem is { } item)
            target = DisplayNames.Of(item.FullPath, c.DeviceId);
        else if (c.ListingPath is { } listing)
            target = DisplayNames.Of(listing, c.DeviceId);
        else
            target = null;

        if (string.IsNullOrEmpty(target))
            return Strings.Resources.S_BUTTON_PUSH;

        return string.Format(Strings.Resources.S_PUSH_TO, target);
    }

    /// <summary>"Pull {item}", or "Pull {n} items" for several.</summary>
    public static string PullDescription(FileActionContext c)
    {
        string what;
        if (c.SelectedItem is { } item)
            what = DisplayNames.Of(item.FullPath, c.DeviceId);
        else if (c.Selection.Count > 1)
            what = Strings.Plurals.Items(c.Selection.Count);
        else
            return Strings.Resources.S_PULL_ACTION;

        return string.Format(Strings.Resources.S_PULL_ITEMS, what);
    }

    /// <summary>Pull, rename, cut, copy and links. Name checks the app ran before (illegal on Windows, conflicting) block pull.</summary>
    public static void ApplyTransfers(FileActionContext c, FileActionsEnableBase actions)
    {
        var selectedItem = c.SelectedItem;

        actions.PullDescription.Value = PullDescription(c);

        actions.PushDescription.Value = PushDescription(c);

        // Pull from archive extracts selected members to /data/local/tmp then pulls.
        if (c.IsAppDrive)
            actions.PullEnabled = c.HasPackageSelection;
        else
        {
            var canPullArchiveMembers = !c.IsArchive
                || c.Selection.AnyAll(f =>
                    ArchivePath.TryParse(f.FullPath, out _, out var inner, c.DeviceId)
                    && !string.IsNullOrEmpty(inner));

            // The root folder has no name to be pulled by
            actions.PullEnabled = !c.IsRecycleBin
                && c.SelectedItem?.FullPath is not "/"
                && c.NoBrokenLinks
                && c.IsRegularItem
                && !actions.IsSelectionIllegalOnWindows
                && !actions.IsSelectionIllegalNaming
                && canPullArchiveMembers;
        }

        actions.RenameEnabled = c.IsWritable
            && c.ArchiveAllowsModify
            && !c.FuseProtectedRoot
            && !c.IsRecycleBin
            && c.SingleFileSelected
            && c.IsRegularItem
            && c.FollowLinkAllowsAction;

        // Cut from archive is not supported (extract is copy-only).
        actions.CutEnabled = c.IsWritable
            && !c.IsArchive
            && !c.FuseProtectedRoot
            && c.NoBrokenLinks
            && !c.CutIsMove
            && c.IsRegularItem
            && c.FollowLinkAllowsAction;

        if (c.IsAppDrive)
            actions.CopyEnabled = c.HasPackageSelection;
        else
        {
            actions.CopyEnabled = c.NoBrokenLinks
                && !c.CutIsCopy
                && !c.CutIsLink
                && c.IsRegularItem
                && !c.IsRecycleBin;
        }

        actions.IsCopyAsImageEnabled = !c.IsAppDrive
            && !c.IsRecycleBin
            && selectedItem is not null
            && PathHelper.IsSupportedImageFile(selectedItem);

        actions.IsCopyLinkEnabled = !c.Restrictions.NoSymbolicLinks
            && c.HasRoot
            && c.SingleFileSelected
            && c.NoBrokenLinks
            && c.IsRegularItem
            && !c.IsRecycleBin
            && !c.CutIsLink;
    }

    /// <summary>What the list itself forbids, applied last so it overrides the groups above.</summary>
    public static void ApplyListRestrictions(FileActionContext c, FileActionsEnableBase actions)
    {
        if (c.ForbidDestructive)
        {
            actions.CutEnabled = false;
            actions.RenameEnabled = false;
            if (!c.IsRecycleBin)
                actions.DeleteEnabled = false;
        }

        if (!c.HasDirList)
        {
            if (!c.IsTreeList)
            {
                actions.NewEnabled = false;
                actions.ContextNewEnabled = false;
                actions.RenameEnabled = false;
            }

            actions.IsCompressToEnabled.Value = false;
            actions.IsCompressToContextEnabled = false;
            actions.IsSingleFolder = false;
        }
    }
}

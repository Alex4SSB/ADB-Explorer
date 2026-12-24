using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

/// <summary>
/// Selection, location and device state that every action's enabled state is derived from.
/// The app sets the inputs, then calls <see cref="Derive"/> before passing it to <see cref="FileActionRules"/>.
/// </summary>
public class FileActionContext
{
    #region Inputs

    public IReadOnlyList<FileClassBase> Selection { get; init; } = [];
    public bool HasPackageSelection { get; init; }
    public bool SinglePackageSelected { get; init; }

    public bool IsAppDrive { get; init; }
    public bool IsRecycleBin { get; init; }
    public bool IsSearchMode { get; init; }

    /// <summary>A search of the listed folder: a search mode whose results are all in that folder.</summary>
    public bool IsFolderFilter { get; init; }
    public bool IsExplorerVisible { get; init; }
    public bool IsDriveViewVisible { get; init; }

    /// <summary>The list belongs to a tree node or drive card, not to the explorer itself.</summary>
    public bool IsTreeList { get; init; }
    public bool EnableApk { get; init; }
    public LogicalDeviceViewModel? Device { get; init; }
    public bool HasRoot { get; init; }

    public string? ListingPath { get; init; }

    /// <summary>Used when there is no device or listing path to check for an archive.</summary>
    public bool IsArchiveFallback { get; init; }

    /// <summary>Writability computed by the caller for the actual selected node (a tree drive node's path is its parent).</summary>
    public bool? CanWriteOverride { get; init; }
    public bool SearchOriginCanWrite { get; init; }
    public bool LocationCanWrite { get; init; }

    public bool CutIsMove { get; init; }
    public bool CutIsCopy { get; init; }
    public bool CutIsLink { get; init; }

    public bool ForbidNew { get; init; }
    public bool ForbidDestructive { get; init; }

    /// <summary>The list shows a folder listing (tree nodes and drive cards have none).</summary>
    public bool HasDirList { get; init; } = true;

    #endregion

    #region Derived

    public FileClassBase? SelectedItem { get; private set; }
    public bool HasFileSelection { get; private set; }
    public bool SingleFileSelected { get; private set; }
    public string? DeviceId { get; private set; }

    /// <summary>The selection is FUSE-protected Android storage that even root can't modify.</summary>
    public bool FuseProtectedRoot { get; private set; }

    /// <summary>The listing is inside a tar the device can change.</summary>
    public bool CanPasteIntoTar { get; private set; }

    /// <summary>The single selected item is a folder, or an archive that can take a paste.</summary>
    public bool IsSelectedPasteTarget { get; private set; }

    /// <summary>The single selected paste target can be written to.</summary>
    public bool IsSelectedTargetModifiable { get; private set; }

    public bool IsNotRecovery { get; private set; }
    public bool IsRegularItem { get; private set; }
    public bool IsFollowLinkEnabled { get; private set; }
    public bool FollowLinkAllowsAction { get; private set; }
    public bool NoBrokenLinks { get; private set; }
    public DriveRestrictions Restrictions { get; private set; }
    public bool IsArchive { get; private set; }
    public bool IsWritable { get; private set; }
    public bool ArchiveAllowsModify { get; private set; }
    public bool IsExplorerFolder { get; private set; }

    #endregion

    public FileActionContext Derive()
    {
        HasFileSelection = Selection.Count > 0;
        SingleFileSelected = Selection.Count == 1;
        SelectedItem = SingleFileSelected ? Selection[0] : null;

        DeviceId = Device?.ID;
        IsNotRecovery = Device?.Type is not DeviceType.Recovery;

        FuseProtectedRoot = Selection.Any(f => ShellAccessHelper.IsFuseProtectedAndroidRoot(f.FullPath));
        CanPasteIntoTar = DeviceId is not null && ArchiveEditing.CanEditInside(ListingPath ?? "", DeviceId);
        IsSelectedPasteTarget = DeviceId is not null && SelectedItem is not null && ArchiveEditing.IsPasteTarget(SelectedItem, DeviceId);
        IsSelectedTargetModifiable = IsSelectedPasteTarget
            && DrivePaths.IsModificationAllowedAt(FileActionRules.PasteTarget(Selection, "", DeviceId!), DeviceId!);

        IsRegularItem = !HasFileSelection || HasRoot
            || Selection.AnyAll(item => item.Type is FileType.File or FileType.Folder);

        IsFollowLinkEnabled = !IsRecycleBin
            && SelectedItem is { IsLink: true, Type: not FileType.BrokenLink };

        FollowLinkAllowsAction = !IsFollowLinkEnabled || HasRoot;
        NoBrokenLinks = Selection.AnyAll(f => f.Type is not FileType.BrokenLink);

        Restrictions = DrivePaths.GetRestrictions(ListingPath ?? "", Device);
        if (DeviceId is not null && !string.IsNullOrEmpty(ListingPath))
            IsArchive = ArchivePath.IsArchivePath(ListingPath, DeviceId);
        else
            IsArchive = IsArchiveFallback;

        if (CanWriteOverride is bool canWrite)
            IsWritable = canWrite;
        else if (Restrictions.ReadOnly)
            IsWritable = false;
        else if (IsSearchMode && !IsFolderFilter)
            IsWritable = SearchOriginCanWrite;
        else
            IsWritable = LocationCanWrite;

        ArchiveAllowsModify = !IsArchive || CanPasteIntoTar;
        IsExplorerFolder = IsExplorerVisible
            && !IsRecycleBin
            && !IsAppDrive
            && !IsArchive
            && !IsSearchMode;

        return this;
    }
}

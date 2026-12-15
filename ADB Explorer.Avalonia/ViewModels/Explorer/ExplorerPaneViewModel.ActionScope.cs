using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>
/// What a context menu acts on when it isn't the file list's selection, e.g. a navigation tree node:
/// the Windows app shows the same menu for a tree folder as for that folder selected in its parent.
/// </summary>
/// <param name="Folder">Where New, Paste and Push put items.</param>
public sealed record ActionScope(
    LogicalDeviceViewModel Device,
    IReadOnlyList<FileItem> Items,
    string ParentPath,
    string Folder,
    bool CanWrite,
    bool IsRecycleBin = false,
    bool ForbidDestructive = false,
    bool ForbidPaste = false,
    bool ForbidNew = false,
    bool ForbidSavedLocation = false);

public sealed partial class ExplorerPaneViewModel
{
    private ActionScope? _scope;

    /// <summary>The device the file actions run on: the menu's target, else the open one.</summary>
    public LogicalDeviceViewModel? ActionDevice => _scope?.Device ?? SelectedDevice;

    /// <summary>The items the file actions run on: the menu's target, else the list's selection.</summary>
    public IReadOnlyList<FileItem> ActionItems => _scope?.Items ?? SelectedItems;

    /// <summary>Whether the menu offers to save or remove the folder as a saved location; not a drive card's.</summary>
    public bool CanSaveLocation => _scope is not { ForbidSavedLocation: true };

    /// <summary>Whether Delete empties the recycle bin: nothing selected in it, or the bin's own menu.</summary>
    /// <summary>Whether Delete asks first: it skips the recycle bin, so it can't be undone.</summary>
    public bool DeleteOpensDialog => DeleteEmptiesBin || !CoreData.Settings.EnableRecycle || IsRecycleBin
        || (ActionDevice is { } device && ArchivePath.IsArchivePath(ActionFolder, device.ID));

    public bool DeleteEmptiesBin => _scope is { IsRecycleBin: true, Items.Count: 0 } || (_scope is null && IsRecycleBin && SelectedItems.Count == 0) || IsBinCardSelected;

    /// <summary>The drive view with the recycle bin's card selected, where Delete empties the bin.</summary>
    private bool IsBinCardSelected => _scope is null && IsDrivesView && SelectedDrive is VirtualDriveViewModel { Type: AbstractDrive.DriveType.Trash };

    /// <summary>The folder New, Paste and Push go into.</summary>
    public string ActionFolder => _scope?.Folder ?? CurrentPath;

    /// <summary>Items already in <see cref="ActionFolder"/>, or null when they aren't listed (a tree node's folder).</summary>
    private IReadOnlyList<FileItem>? ActionListing => _scope is null ? _listing : null;

    /// <summary>Makes the file actions apply to a tree node until <see cref="EndActionScope"/>.</summary>
    /// <returns>False for nodes with no file menu (devices, apps).</returns>
    /// <param name="forbidNew">For a drive card's menu: no New, as the drive view has no place to show it.</param>
    public bool BeginActionScope(NavigationTreeNode node, bool forbidNew = false)
    {
        if (ScopeOf(node) is not { } scope)
            return false;

        _scope = forbidNew ? scope with { ForbidNew = true, ForbidSavedLocation = true } : scope;
        UpdateFileActions();

        return true;
    }

    public void EndActionScope()
    {
        if (_scope is null)
            return;

        _scope = null;
        UpdateFileActions();
    }

    /// <summary>As the Windows app's <c>FileList.FromTreeNode</c>.</summary>
    private static ActionScope? ScopeOf(NavigationTreeNode node)
    {
        if (node.Device is not null || node.OwnerDevice is not { } device || string.IsNullOrEmpty(node.Path))
            return null;

        var drive = node.Drive ?? DrivePaths.GetCurrentDrive(node.Path, device);
        if (drive?.Type is AbstractDrive.DriveType.Package)
            return null;

        var forbidDestructive = node.Drive is not null || drive?.Type is AbstractDrive.DriveType.Root || node.IsSavedLocation;

        if (drive?.Type is AbstractDrive.DriveType.Trash)
            return new(device, [], AdbExplorerConst.RECYCLE_PATH, AdbExplorerConst.RECYCLE_PATH, true, IsRecycleBin: true, ForbidDestructive: true, ForbidPaste: true, ForbidNew: true);

        var name = PathHelper.GetFullName(node.Path);
        var file = new FileClassBase(name, node.Path, AbstractFile.FileType.Folder);
        var item = new FileItem(name, node.Path, FileKind.Folder, AbstractFile.FileType.Folder, null, null) { File = file };
        var parent = ParentPath(node.Path) ?? node.Path;

        return new(device,
                   [item],
                   parent,
                   node.Path,
                   DrivePaths.GetRestrictions(node.Path, device).ReadOnly is not true,
                   ForbidDestructive: forbidDestructive,
                   ForbidPaste: node.Drive?.Type is AbstractDrive.DriveType.Root,
                   ForbidNew: node.IsSavedLocation);
    }
}

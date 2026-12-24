using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>
/// What a context menu acts on when it isn't the file list's selection, e.g. a navigation tree node:
/// the Windows app shows the same menu for a tree folder as for that folder selected in its parent.
/// </summary>
/// <param name="Folder">The folder the items are in, or the special drive.</param>
/// <param name="CanAddSavedLocation">The node isn't saved, and its folder can be.</param>
public sealed record ActionScope(
    LogicalDeviceViewModel Device,
    NavigationTreeNode Node,
    IReadOnlyList<FileItem> Items,
    string Folder,
    bool CanWrite,
    bool IsRecycleBin = false,
    bool IsAppDrive = false,
    bool ForbidDestructive = false,
    bool ForbidPaste = false,
    bool ForbidNew = false,
    bool CanAddSavedLocation = false);

public sealed partial class ExplorerPaneViewModel
{
    private ActionScope? _scope;

    /// <summary>The device the file actions run on: the menu's target, else the open one.</summary>
    public LogicalDeviceViewModel? ActionDevice => _scope?.Device ?? SelectedDevice;

    /// <summary>The items the file actions run on: the menu's target, else the list's selection.</summary>
    public IReadOnlyList<FileItem> ActionItems => _scope?.Items ?? SelectedItems;

    /// <summary>The tree node or drive card whose menu is open, or null for the file list's.</summary>
    public ActionScope? Scope => _scope;

    /// <summary>The actions are the Apps drive's: its own list's, or its node's menu.</summary>
    public bool IsActionAppDrive => _scope?.IsAppDrive ?? IsAppDrive;

    /// <summary>Whether a delete named <paramref name="description"/> asks first: it skips the recycle bin, so it can't be undone.</summary>
    public bool DeleteOpensDialog(string description) => FileActionRules.DeleteOpensDialog(description)
        || (ActionDevice is { } device && ArchivePath.IsArchivePath(ActionFolder, device.ID));

    /// <summary>The drive view with the recycle bin's card selected, where Delete empties the bin.</summary>
    private bool IsBinCardSelected => _scope is null && IsDrivesView && SelectedDrive is VirtualDriveViewModel { Type: AbstractDrive.DriveType.Trash };

    /// <summary>The folder the items are in, which takes a paste or push when no folder is selected.</summary>
    public string ActionFolder => _scope?.Folder ?? CurrentPath;

    private IReadOnlyList<FileClassBase> ActionFiles => [.. ActionItems.Select(i => i.File).OfType<FileClassBase>()];

    /// <summary>Where Paste, Push and Extract here put items, with that folder's items when it's the one listed.</summary>
    private (string Folder, IReadOnlyList<FileItem>? Listing) PasteTarget(LogicalDeviceViewModel device)
    {
        var folder = FileActionRules.PasteTarget(ActionFiles, ActionFolder, device.ID);

        return (folder, folder == ActionFolder ? ActionListing : null);
    }

    /// <summary>Items already in <see cref="ActionFolder"/>, or null when they aren't listed (a tree node's folder).</summary>
    private IReadOnlyList<FileItem>? ActionListing => _scope is null ? _listing : null;

    /// <summary>Makes the file actions apply to a tree node until <see cref="EndActionScope"/>.</summary>
    /// <returns>False for nodes with no file menu (devices).</returns>
    /// <param name="forbidNew">For a drive card's menu: no New, as the drive view has no place to show it.</param>
    public bool BeginActionScope(NavigationTreeNode node, bool forbidNew = false)
    {
        if (ScopeOf(node) is not { } scope)
            return false;

        _scope = forbidNew ? scope with { ForbidNew = true, CanAddSavedLocation = false } : scope;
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
            return new(device, node, [], AppsLocation, true, IsAppDrive: true, ForbidNew: true);

        var forbidDestructive = node.Drive is not null || drive?.Type is AbstractDrive.DriveType.Root || node.IsSavedLocation;

        if (drive?.Type is AbstractDrive.DriveType.Trash)
            return new(device, node, [], AdbExplorerConst.RECYCLE_PATH, true, IsRecycleBin: true, ForbidDestructive: true, ForbidPaste: true, ForbidNew: true);

        var name = PathHelper.GetFullName(node.Path);
        var file = new FileClassBase(name, node.Path, AbstractFile.FileType.Folder);
        var item = new FileItem(name, node.Path, FileKind.Folder, AbstractFile.FileType.Folder, null, null) { File = file };

        return new(device,
                   node,
                   [item],
                   ParentPath(node.Path) ?? node.Path,
                   DrivePaths.GetRestrictions(node.Path, device).ReadOnly is not true,
                   ForbidDestructive: forbidDestructive,
                   ForbidPaste: node.Drive?.Type is AbstractDrive.DriveType.Root,
                   ForbidNew: node.IsSavedLocation,
                   CanAddSavedLocation: CanAddSavedLocation(node, device));
    }

    /// <summary>A folder or storage drive, not a saved shortcut, whose path isn't saved for its device yet.</summary>
    private static bool CanAddSavedLocation(NavigationTreeNode node, LogicalDeviceViewModel device)
        => !node.IsSavedLocation
            && !node.IsTemp
            && (node.IsFolderNode || node.IsLogicalDriveNode)
            && !CoreData.Settings.SavedLocations.Any(e => e.DeviceId == device.SavedLocationsKey && NavigationTreeNode.PathsEqual(e.Path, node.Path));
}

using Avalonia.Input;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>Where a drop lands: a folder of a device, and its items when they're known (null: read from the device).</summary>
public sealed record DropTarget(LogicalDeviceViewModel Device, string Folder, IReadOnlyList<FileItem>? Listing)
{
    /// <summary>The Apps drive, which installs the packages dropped on it.</summary>
    public bool IsInstall { get; init; }

    /// <summary>What the drag image calls the target.</summary>
    public string Name => PathHelper.GetFullName(Folder);
}

public sealed partial class ExplorerPaneViewModel
{
    /// <summary>The items being dragged out of the file list, while a drag runs.</summary>
    public IReadOnlyList<FileItem> DraggedItems { get; private set; } = [];

    private LogicalDeviceViewModel? _dragDevice;
    private bool _isDragOfApps;

    public void BeginDrag(IReadOnlyList<FileItem> items)
    {
        DraggedItems = [.. items.Select(i => i.AsFile())];
        _dragDevice = SelectedDevice;
        _isDragOfApps = IsAppDrive;
        _host.DragSource = this;
    }

    public void EndDrag()
    {
        DraggedItems = [];
        _dragDevice = null;
        _host.DragSource = null;
    }

    /// <summary>A folder row takes the drop; anywhere else in the list the open folder does.</summary>
    public DropTarget? DropTargetOf(FileItem? row)
    {
        if (SelectedDevice is not { } device || IsDrivesView || IsRecycleBin)
            return null;

        if (IsAppDrive)
            return new(device, AppsLocation, null) { IsInstall = true };

        if (row is { IsDirectory: true } && !DraggedItems.Contains(row))
            return Writable(new(device, row.FullPath, null));

        // A tar that can be changed takes the drop at its top level
        if (row is { Kind: FileKind.File } && !DraggedItems.Contains(row) && ArchiveFormats.GetFamily(row.Name) is ArchiveFamily.Tar
            && !ArchivePath.IsArchivePath(row.FullPath, device.ID) && ArchiveEditing.CanEditInside(ArchivePath.Join(row.FullPath, ""), device.ID))
            return Writable(new(device, ArchivePath.Join(row.FullPath, ""), null));

        // Search results have no folder of their own
        if (IsSearchMode)
            return null;

        return Writable(new(device, CurrentPath, _listing));
    }

    /// <summary>A folder or drive node of the tree, where its menu could paste.</summary>
    public DropTarget? DropTargetOf(NavigationTreeNode node)
    {
        if (ScopeOf(node) is { IsAppDrive: true } apps)
            return new(apps.Device, AppsLocation, null) { IsInstall = true };

        if (ScopeOf(node) is not { } scope || scope.IsRecycleBin || scope.ForbidPaste || !scope.CanWrite)
            return null;

        IReadOnlyList<FileItem>? listing = null;
        if (node.Path == CurrentPath)
            listing = _listing;

        return new(scope.Device, node.Path, listing);
    }

    /// <summary>The target, unless its drive is read-only or it's inside an archive that can't be changed.</summary>
    private static DropTarget? Writable(DropTarget target)
    {
        var folder = target.Folder;
        if (ArchivePath.TryParse(folder, out var archive, out _, target.Device.ID))
        {
            if (!ArchiveEditing.CanEditInside(folder, target.Device.ID))
                return null;

            folder = archive;
        }

        return DrivePaths.GetRestrictions(folder, target.Device).ReadOnly ? null : target;
    }

    /// <summary>
    /// What a drop does, as in the Windows app: within a device a move, else a copy. Ctrl copies, Shift moves, and Alt links.
    /// Local files are pushed. None where items would land inside themselves, or be moved to where they are.
    /// </summary>
    /// <param name="localPaths">The files dragged in from another app, or null for this app's own items.</param>
    public ClipboardEffect DropEffect(DropTarget? target, IReadOnlyList<string>? localPaths, KeyModifiers modifiers)
    {
        if (target is null)
            return ClipboardEffect.None;

        IReadOnlyList<string> paths = localPaths ?? [.. DraggedItems.Select(i => i.FullPath)];
        if (target.IsInstall)
            return paths.Count > 0 && !_isDragOfApps && PathHelper.AllFilesAreApks([.. paths]) ? ClipboardEffect.Copy : ClipboardEffect.None;

        var alt = modifiers.HasFlag(KeyModifiers.Alt);
        if (localPaths is not null)
            return alt || !FileActionRules.AcceptsNames(target.Folder, target.Device, localPaths) ? ClipboardEffect.None : ClipboardEffect.Copy;

        if (_dragDevice is not { } source)
            return ClipboardEffect.None;

        // Without a key, items dropped where they are stay
        if (modifiers is KeyModifiers.None && IsDraggedItemsFolder(target))
            return ClipboardEffect.None;

        var allowed = FileActionRules.AllowedDrop(paths, source, target.Folder, target.Device);

        return CopyPasteServiceBase.ResolveDropEffect(allowed,
                                                      modifiers.HasFlag(KeyModifiers.Control),
                                                      modifiers.HasFlag(KeyModifiers.Shift),
                                                      alt,
                                                      source.ID == target.Device.ID);
    }

    /// <summary>The folder every dragged item is already in.</summary>
    public bool IsDraggedItemsFolder(DropTarget target)
        => DraggedItems.Count > 0 && _dragDevice?.ID == target.Device.ID && DraggedItems.All(i => ParentPath(i.FullPath) == target.Folder.TrimEnd('/'));

    public Task DropItems(DropTarget target, ClipboardEffect effect)
    {
        var items = DraggedItems;
        if (effect is ClipboardEffect.None || items.Count == 0)
            return Task.CompletedTask;

        if (target.IsInstall)
            return InstallItems(target.Device, items, _dragDevice);

        return TransferOnDevice(target.Device, items, target.Folder, effect is ClipboardEffect.Move, target.Listing, effect is ClipboardEffect.Link, _dragDevice);
    }

    public Task DropLocalPaths(DropTarget target, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return Task.CompletedTask;

        return target.IsInstall ? InstallLocal(target.Device, paths) : PushPaths(target.Device, paths, target.Folder, target.Listing);
    }
}

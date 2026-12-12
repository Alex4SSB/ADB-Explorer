using Avalonia.Input;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>Where a drop lands: a folder of a device, and its items when they're known (null: read from the device).</summary>
public sealed record DropTarget(LogicalDeviceViewModel Device, string Folder, IReadOnlyList<FileItem>? Listing);

public sealed partial class ExplorerPaneViewModel
{
    /// <summary>The items being dragged out of the file list, while a drag runs.</summary>
    public IReadOnlyList<FileItem> DraggedItems { get; private set; } = [];

    private LogicalDeviceViewModel? _dragDevice;

    public void BeginDrag(IReadOnlyList<FileItem> items)
    {
        DraggedItems = items;
        _dragDevice = SelectedDevice;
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

        if (row is { IsFolderLike: true } && !DraggedItems.Contains(row))
            return Writable(new(device, row.FullPath, null));

        // A tar that can be changed takes the drop at its top level
        if (row is { Kind: FileKind.File } && !DraggedItems.Contains(row) && ArchiveFormats.GetFamily(row.Name) is ArchiveFamily.Tar
            && !ArchivePath.IsArchivePath(row.FullPath, device.ID) && ArchiveEditing.CanEditInside(ArchivePath.Join(row.FullPath, ""), device.ID))
            return Writable(new(device, ArchivePath.Join(row.FullPath, ""), null));

        return Writable(new(device, CurrentPath, _listing));
    }

    /// <summary>A folder or drive node of the tree, where its menu could paste.</summary>
    public DropTarget? DropTargetOf(NavigationTreeNode node)
    {
        if (ScopeOf(node) is not { } scope || scope.IsRecycleBin || scope.ForbidPaste || !scope.CanWrite)
            return null;

        IReadOnlyList<FileItem>? listing = null;
        if (scope.Folder == CurrentPath)
            listing = _listing;

        return new(scope.Device, scope.Folder, listing);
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
    /// What a drop does, as in the Windows app: within a device a move, Ctrl copies; local files are pushed.
    /// None where items would land inside themselves, or be moved to where they are.
    /// </summary>
    /// <summary>The Windows app's ResolveDropEffect keys: Ctrl copies, Shift moves, and Alt asks for a link, which isn't offered.</summary>
    public ClipboardEffect DropEffect(DropTarget? target, bool fromApp, KeyModifiers modifiers)
    {
        if (target is null || modifiers.HasFlag(KeyModifiers.Alt))
            return ClipboardEffect.None;

        var copyKey = modifiers.HasFlag(KeyModifiers.Control);

        if (!fromApp)
            return ClipboardEffect.Copy;

        if (DraggedItems.Count == 0 || _dragDevice?.ID != target.Device.ID)
            return ClipboardEffect.None;

        if (DraggedItems.Any(i => IsUnder(target.Folder, i.FullPath)))
            return ClipboardEffect.None;

        if (copyKey)
            return ClipboardEffect.Copy;

        return IsDraggedItemsFolder(target) ? ClipboardEffect.None : ClipboardEffect.Move;
    }

    /// <summary>The folder every dragged item is already in.</summary>
    public bool IsDraggedItemsFolder(DropTarget target)
        => DraggedItems.Count > 0 && DraggedItems.All(i => ParentPath(i.FullPath) == target.Folder.TrimEnd('/'));

    public Task DropItems(DropTarget target, ClipboardEffect effect)
    {
        var items = DraggedItems;
        if (effect is ClipboardEffect.None || items.Count == 0)
            return Task.CompletedTask;

        return TransferOnDevice(target.Device, items, target.Folder, effect is ClipboardEffect.Move, target.Listing);
    }

    public Task DropLocalPaths(DropTarget target, IReadOnlyList<string> paths)
        => paths.Count == 0 ? Task.CompletedTask : PushPaths(target.Device, paths, target.Folder, target.Listing);
}

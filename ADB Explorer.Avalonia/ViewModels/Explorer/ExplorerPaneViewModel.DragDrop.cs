using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>Where a drop lands: a folder of a device, and its items when they're known (null: read from the device).</summary>
public sealed record DropTarget(LogicalDeviceViewModel Device, string Folder, IReadOnlyList<FileItem>? Listing);

public sealed partial class MainViewModel
{
    /// <summary>The items being dragged out of the file list, while a drag runs.</summary>
    public IReadOnlyList<FileItem> DraggedItems { get; private set; } = [];

    private LogicalDeviceViewModel? _dragDevice;

    public void BeginDrag(IReadOnlyList<FileItem> items)
    {
        DraggedItems = items;
        _dragDevice = SelectedDevice;
    }

    public void EndDrag()
    {
        DraggedItems = [];
        _dragDevice = null;
    }

    /// <summary>A folder row takes the drop; anywhere else in the list the open folder does.</summary>
    public DropTarget? DropTargetOf(FileItem? row)
    {
        if (SelectedDevice is not { } device || IsDrivesView || IsRecycleBin)
            return null;

        if (row is { IsFolderLike: true } && !DraggedItems.Contains(row))
            return Writable(new(device, row.FullPath, null));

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

    private static DropTarget? Writable(DropTarget target)
        => DrivePaths.GetRestrictions(target.Folder, target.Device).ReadOnly is true ? null : target;

    /// <summary>
    /// What a drop does, as in the Windows app: within a device a move, Ctrl copies; local files are pushed.
    /// None where items would land inside themselves, or be moved to where they are.
    /// </summary>
    public ClipboardEffect DropEffect(DropTarget? target, bool fromApp, bool copyKey)
    {
        if (target is null)
            return ClipboardEffect.None;

        if (!fromApp)
            return ClipboardEffect.Copy;

        if (DraggedItems.Count == 0 || _dragDevice?.ID != target.Device.ID)
            return ClipboardEffect.None;

        if (DraggedItems.Any(i => IsUnder(target.Folder, i.FullPath)))
            return ClipboardEffect.None;

        if (copyKey)
            return ClipboardEffect.Copy;

        return DraggedItems.All(i => ParentPath(i.FullPath) == target.Folder.TrimEnd('/')) ? ClipboardEffect.None : ClipboardEffect.Move;
    }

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

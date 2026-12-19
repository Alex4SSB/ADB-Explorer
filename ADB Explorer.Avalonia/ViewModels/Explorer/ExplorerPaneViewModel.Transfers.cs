using System.Collections.ObjectModel;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using ADB_Explorer.Services;
using CommunityToolkit.Mvvm.Input;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class ExplorerPaneViewModel
{
    private bool CanPull() => Actions.PullEnabled;

    private bool CanPush() => Actions.PushEnabled;

    /// <summary>Pulls the selected items into a local folder the user picks.</summary>
    [RelayCommand(CanExecute = nameof(CanPull))]
    private async Task Pull()
    {
        if (Prompts is null || ActionDevice is not { } device)
            return;

        List<FileClassBase> items = [.. ActionItems.Select(i => i.File).OfType<FileClassBase>()];
        if (items.Count == 0 || await Prompts.PickPathAsync(Actions.PullDescription.Value, file: false) is not { } folder)
            return;

        await PullInto(device, items, folder);
    }

    /// <summary>A double-clicked row: folders open, files are pulled to the default folder when "pull on double-click" is on.</summary>
    public void DoubleClick(FileItem item)
    {
        if (item.IsFolderLike || !PullOnDoubleClick())
            Open(item);
    }

    /// <returns>Whether the selection was pulled to the default folder, as the Windows app's double-click does.</returns>
    private bool PullOnDoubleClick()
    {
        var settings = CoreData.Settings;
        if (!settings.DoubleClickToPull || !settings.IsPullOnDoubleClickEnabled || !Actions.PullEnabled || ActionDevice is not { } device)
            return false;

        List<FileClassBase> items = [.. ActionItems.Select(i => i.File).OfType<FileClassBase>()];
        if (items.Count == 0)
            return false;

        _ = PullInto(device, items, settings.DefaultFolder);
        return true;
    }

    /// <summary>Pulls dragged items into the folder a file manager named for an XDS drop.</summary>
    public Task PullDropped(IReadOnlyList<FileItem> dragged, string folder)
    {
        List<FileClassBase> items = [.. dragged.Select(i => i.File).OfType<FileClassBase>()];
        if (ActionDevice is not { } device || items.Count == 0)
            return Task.CompletedTask;

        return PullInto(device, items, folder);
    }

    private async Task PullInto(LogicalDeviceViewModel device, List<FileClassBase> items, string folder)
    {
        if (Prompts is null)
            return;

        var parent = items[0].ParentPath;
        var asked = items.Count;
        var conflicts = items.Select(i => LocalConflict(i, folder)).OfType<ConflictComparisonInfo>().ToList();
        if (conflicts.Count > 0)
        {
            if (await Prompts.ResolveConflictsAsync(parent, folder, conflicts) is not { } replace)
                return;

            items = [.. items.Where(i => replace.Contains(i.FullName) || !conflicts.Any(c => c.Name == i.FullName))];
            if (items.Count == 0)
                return;
        }

        var title = Title(Strings.Resources.S_PULL_ACTION, items.Count, items[0].FullName);
        if (!items.Any(i => ArchivePath.IsArchivePath(i.FullPath, device.ID)))
        {
            Enqueue(new(FileOperationBase.OperationType.Pull, device, title, parent, folder,
                token => BatchRoot(parent, FilePathType.Android, items.Select(i => SyncTransfer.DeviceTree(device.ID, i, token))))
            {
                FilesSkipped = asked - items.Count,
            });

            return;
        }

        // Archive members are extracted to a staging folder first, keeping their names, and pulled from there
        var stagingRoot = ArchiveStaging.CreateStagingRoot(device.ID);
        Enqueue(new(FileOperationBase.OperationType.Pull, device, title, parent, folder,
            token => BatchRoot(stagingRoot, FilePathType.Android, items.Select(i => SyncTransfer.DeviceTree(device.ID, StageMember(device, i, stagingRoot, token), token))))
        {
            Cleanup = () => ArchiveStaging.CleanupStaging(device.ID, stagingRoot),
            FilesSkipped = asked - items.Count,
        });
    }

    /// <summary>An archive member extracted into <paramref name="stagingRoot"/> under its own name; other items as they are.</summary>
    private static FileClassBase StageMember(LogicalDeviceViewModel device, FileClassBase item, string stagingRoot, CancellationToken token)
    {
        if (!ArchivePath.TryParse(item.FullPath, out var archive, out var member, device.ID) || member.Length == 0)
            return item;

        var staged = $"{stagingRoot}/{item.FullName}";
        ArchiveExtraction.ExtractSelection(device.ID, archive, member, item.IsDirectory, staged, token);

        return new(item.FullName, staged, item.Type, size: item.Size, modifiedTime: item.ModifiedTime);
    }

    [RelayCommand(CanExecute = nameof(CanPush))]
    private Task PushFolders() => Push(files: false);

    [RelayCommand(CanExecute = nameof(CanPush))]
    private Task PushFiles() => Push(files: true);

    /// <summary>Pushes local files or folders the user picks into the open folder.</summary>
    private async Task Push(bool files)
    {
        if (Prompts is null || ActionDevice is not { } device)
            return;

        // As in the Windows app, a single selected folder is the target, else the open folder
        string target;
        IReadOnlyList<FileItem>? listing;
        if (ActionItems is [{ File.IsDirectory: true } folder])
        {
            target = folder.FullPath;
            listing = null;
        }
        else
        {
            target = ActionFolder;
            listing = ActionListing;
        }

        var title = string.Format(Strings.Resources.S_PUSH_TO, DisplayNames.Of(target, device.ID));
        var paths = await Prompts.PickPathsAsync(title, files);
        if (paths.Count == 0)
            return;

        await PushPaths(device, paths, target, listing);
    }

    /// <summary>Pushes local files or folders into a device folder, asking before replacing items it's known to have.</summary>
    /// <param name="listing">The folder's items, or null to read its names from the device.</param>
    private async Task PushPaths(LogicalDeviceViewModel device, IReadOnlyList<string> paths, string folder, IReadOnlyList<FileItem>? listing)
    {
        var parent = Path.GetDirectoryName(paths[0]) ?? "";
        var asked = paths.Count;
        var existing = await FolderEntries(device, folder, listing);
        List<ConflictComparisonInfo> conflicts = [.. paths.Select(p => PushConflict(p, existing)).OfType<ConflictComparisonInfo>()];
        if (conflicts.Count > 0)
        {
            if (Prompts is null || await Prompts.ResolveConflictsAsync(parent, folder, conflicts) is not { } replace)
                return;

            paths = [.. paths.Where(p => replace.Contains(Path.GetFileName(p)) || !existing.ContainsKey(Path.GetFileName(p)))];
            if (paths.Count == 0)
                return;
        }

        var names = paths.Select(Path.GetFileName).OfType<string>().ToList();
        var title = Title(Strings.Resources.S_BUTTON_PUSH, paths.Count, names[0]);
        TransferOperation operation;
        if (ArchivePath.TryParse(folder, out var archive, out var inside, device.ID))
        {
            // Into a tar: pushed to a staging folder, then moved into the extracted archive, which is repacked
            var stagingRoot = ArchiveStaging.CreateStagingRoot(device.ID);
            var incoming = $"{stagingRoot}/incoming";
            operation = new(FileOperationBase.OperationType.Push, device, title, parent, folder, _ =>
            {
                DeviceFileCommands.MakeDirs(device.ID, [incoming]).GetAwaiter().GetResult();

                return BatchRoot(parent, FilePathType.Windows, paths.Select(SyncFile.FromLocal));
            })
            {
                TransferTarget = incoming,
                AfterTransfer = token => ArchiveEditing.AddTarMembers(device.ID, archive, inside, dest => MoveInto(device, incoming, dest, names, token), token),
                Cleanup = () => ArchiveStaging.CleanupStaging(device.ID, stagingRoot),
            };
        }
        else
        {
            operation = new(FileOperationBase.OperationType.Push, device, title, parent, folder,
                _ => BatchRoot(parent, FilePathType.Windows, paths.Select(SyncFile.FromLocal)));
        }

        operation.FilesSkipped = asked - paths.Count;

        // The open folder shows what was pushed into it
        operation.WhenFinished(_ =>
        {
            if (CurrentPath == folder)
                ShowLocation(folder);
        });

        Enqueue(operation);
    }

    /// <summary>Moves the named items from one device folder into another, replacing what's there.</summary>
    private static void MoveInto(LogicalDeviceViewModel device, string from, string to, IEnumerable<string> names, CancellationToken token)
    {
        foreach (var name in names)
        {
            token.ThrowIfCancellationRequested();
            var target = $"{to}/{name}";
            ArchiveStaging.RemoveDeviceTree(device.ID, target);

            if (!DeviceFileCommands.Move(device.ID, $"{from}/{name}", target, out var error))
                throw new IOException($"{name}: {error.Trim()}");
        }
    }

    /// <summary>What the conflict dialogs show of an item and the one its name is taken by.</summary>
    private static ConflictComparisonInfo Conflict(string name, bool isDirectory, long? sourceSize, DateTime? sourceTime, long? destSize, DateTime? destTime)
    {
        var sourceUtc = sourceTime?.ToUniversalTime();
        var destUtc = destTime?.ToUniversalTime();
        var identical = !isDirectory
            && sourceSize is not null && sourceSize == destSize
            && sourceUtc is { } s && destUtc is { } d && Math.Abs((s - d).TotalSeconds) < 2;

        return new(name, isDirectory, sourceSize, sourceUtc, destSize, destUtc, identical);
    }

    /// <summary>The conflict of a pulled item with what's in the local folder, if its name is taken there.</summary>
    private static ConflictComparisonInfo? LocalConflict(FileClassBase item, string folder)
    {
        var target = Path.Combine(folder, item.FullName);
        if (Directory.Exists(target))
            return Conflict(item.FullName, true, null, item.ModifiedTime, null, Directory.GetLastWriteTimeUtc(target));

        if (!File.Exists(target))
            return null;

        var local = new FileInfo(target);

        return Conflict(item.FullName, item.IsDirectory, item.Size, item.ModifiedTime, local.Length, local.LastWriteTimeUtc);
    }

    /// <summary>The conflict of a pushed local item with the device folder's item of its name, if there is one.</summary>
    private static ConflictComparisonInfo? PushConflict(string path, IReadOnlyDictionary<string, FolderEntry> existing)
    {
        var name = Path.GetFileName(path);
        if (!existing.TryGetValue(name, out var dest))
            return null;

        if (Directory.Exists(path))
            return Conflict(name, true, null, Directory.GetLastWriteTimeUtc(path), null, dest.Modified);

        var local = new FileInfo(path);

        return Conflict(name, dest.IsDirectory, local.Length, local.LastWriteTimeUtc, dest.Size, dest.Modified);
    }

    /// <summary>The conflicts of items moved on the device with the folder's items of their names.</summary>
    private static List<ConflictComparisonInfo> DeviceConflicts(IEnumerable<FileItem> items, IReadOnlyDictionary<string, FolderEntry> existing)
        => [.. items.Where(i => existing.ContainsKey(i.Name)).Select(i =>
        {
            var dest = existing[i.Name];
            return Conflict(i.Name, i.IsFolderLike || dest.IsDirectory, i.Size, i.Modified, dest.Size, dest.Modified);
        })];

    /// <summary>A folder standing for the items' parent, so several items go as one tree, as the Windows app's batches do.</summary>
    private static SyncFile BatchRoot(string parentPath, FilePathType pathType, IEnumerable<SyncFile> items)
    {
        SyncFile root = new(parentPath, FileType.Folder) { PathType = pathType };
        root.Children.AddRange(items);

        return root;
    }

    private static string Title(string action, int count, string firstName)
    {
        var what = count == 1 ? firstName : Strings.Plurals.Items(count);

        return $"{action}: {what}";
    }

    private void Enqueue(TransferOperation operation) => _host.Enqueue(operation);
}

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
        if (items.Count == 0 || await Prompts.PickPathAsync(Strings.Resources.S_PULL_ACTION, file: false) is not { } folder)
            return;

        var taken = items.Where(i => Path.Exists(Path.Combine(folder, i.FullName))).Select(i => i.FullName).ToList();
        if (taken.Count > 0 && !await ConfirmReplace(taken))
            return;

        var parent = items[0].ParentPath;
        var title = Title(Strings.Resources.S_PULL_ACTION, items.Count, items[0].FullName);
        if (!items.Any(i => ArchivePath.IsArchivePath(i.FullPath, device.ID)))
        {
            Enqueue(new(FileOperationBase.OperationType.Pull, device, title, parent, folder,
                token => BatchRoot(parent, FilePathType.Android, items.Select(i => SyncTransfer.DeviceTree(device.ID, i, token)))));

            return;
        }

        // Archive members are extracted to a staging folder first, keeping their names, and pulled from there
        var stagingRoot = ArchiveStaging.CreateStagingRoot(device.ID);
        Enqueue(new(FileOperationBase.OperationType.Pull, device, title, parent, folder,
            token => BatchRoot(stagingRoot, FilePathType.Android, items.Select(i => SyncTransfer.DeviceTree(device.ID, StageMember(device, i, stagingRoot, token), token))))
        {
            Cleanup = () => ArchiveStaging.CleanupStaging(device.ID, stagingRoot),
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

        var title = files ? Strings.Resources.S_SELECT_FILE_PUSH : Strings.Resources.S_SELECT_FOLDER_PUSH;
        var paths = await Prompts.PickPathsAsync(title, files);
        if (paths.Count == 0)
            return;

        await PushPaths(device, paths, ActionFolder, ActionListing);
    }

    /// <summary>Pushes local files or folders into a device folder, asking before replacing items it's known to have.</summary>
    /// <param name="listing">The folder's items, or null to read its names from the device.</param>
    private async Task PushPaths(LogicalDeviceViewModel device, IReadOnlyList<string> paths, string folder, IReadOnlyList<FileItem>? listing)
    {
        var names = paths.Select(Path.GetFileName).OfType<string>().ToList();
        var existing = await FolderNames(device, folder, listing);
        var taken = names.Where(existing.Contains).ToList();
        if (taken.Count > 0 && !await ConfirmReplace(taken))
            return;

        var parent = Path.GetDirectoryName(paths[0]) ?? "";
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

    private Task<bool> ConfirmReplace(List<string> names)
    {
        var shown = string.Join(Environment.NewLine, names.Take(5));
        if (names.Count > 5)
            shown += Environment.NewLine + "…";

        return Prompts!.ConfirmAsync(Strings.Resources.S_MERGE_OR_REPLACE, shown, Strings.Resources.S_REPLACE);
    }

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

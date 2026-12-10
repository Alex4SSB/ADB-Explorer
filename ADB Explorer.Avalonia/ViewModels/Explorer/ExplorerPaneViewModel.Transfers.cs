using System.Collections.ObjectModel;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using ADB_Explorer.Services;
using CommunityToolkit.Mvvm.Input;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class MainViewModel
{
    private const int MaxShownTransfers = 3;

    /// <summary>The shared operation queue: pushes and pulls run several at a time, as in the Windows app.</summary>
    public TransferQueue Queue { get; } = new();

    /// <summary>The running pulls and pushes, and the latest that ended, newest first, for the status bar.</summary>
    public ObservableCollection<TransferOperation> Transfers { get; } = [];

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
        Enqueue(new(FileOperationBase.OperationType.Pull, device, Title(Strings.Resources.S_PULL_ACTION, items.Count, items[0].FullName), parent, folder,
            token => BatchRoot(parent, FilePathType.Android, items.Select(i => SyncTransfer.DeviceTree(device.ID, i, token)))));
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
        TransferOperation operation = new(FileOperationBase.OperationType.Push, device, Title(Strings.Resources.S_BUTTON_PUSH, paths.Count, names[0]), parent, folder,
            _ => BatchRoot(parent, FilePathType.Windows, paths.Select(SyncFile.FromLocal)));

        // The open folder shows what was pushed into it
        operation.WhenFinished(_ =>
        {
            if (CurrentPath == folder)
                ShowLocation(folder);
        });

        Enqueue(operation);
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

    private void Enqueue(TransferOperation operation)
    {
        Transfers.Insert(0, operation);

        // The status bar keeps the running ones and the latest few that ended; the queue keeps them all for the Operations page
        while (Transfers.Count > MaxShownTransfers && Transfers.LastOrDefault(t => !t.IsRunning) is { } ended)
        {
            Transfers.Remove(ended);
        }

        Queue.AddOperation(operation);
    }
}

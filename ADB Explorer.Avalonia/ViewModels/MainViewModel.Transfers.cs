using System.Collections.ObjectModel;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using CommunityToolkit.Mvvm.Input;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class MainViewModel
{
    private const int MaxShownTransfers = 3;

    /// <summary>The running pulls and pushes, and the latest that ended, newest first.</summary>
    public ObservableCollection<TransferItem> Transfers { get; } = [];

    private bool CanPull() => Actions.PullEnabled;

    private bool CanPush() => Actions.PushEnabled;

    /// <summary>Pulls the selected items into a local folder the user picks.</summary>
    [RelayCommand(CanExecute = nameof(CanPull))]
    private async Task Pull()
    {
        if (Prompts is null || SelectedDevice is not { } device)
            return;

        List<FileClassBase> items = [.. SelectedItems.Select(i => i.File).OfType<FileClassBase>()];
        if (items.Count == 0 || await Prompts.PickPathAsync(Strings.Resources.S_PULL_ACTION, file: false) is not { } folder)
            return;

        var taken = items.Where(i => Path.Exists(Path.Combine(folder, i.FullName))).Select(i => i.FullName).ToList();
        if (taken.Count > 0 && !await ConfirmReplace(taken))
            return;

        var transfer = NewTransfer(Strings.Resources.S_PULL_ACTION, items.Count, items[0].FullName);
        await RunTransfer(transfer, token =>
        {
            var root = BatchRoot(items[0].ParentPath, FilePathType.Android, items.Select(i => SyncTransfer.DeviceTree(device.ID, i, token)));

            return new SyncTransfer(SyncDirection.Pull, device, root, folder);
        });
    }

    [RelayCommand(CanExecute = nameof(CanPush))]
    private Task PushFolders() => Push(files: false);

    [RelayCommand(CanExecute = nameof(CanPush))]
    private Task PushFiles() => Push(files: true);

    /// <summary>Pushes local files or folders the user picks into the open folder.</summary>
    private async Task Push(bool files)
    {
        if (Prompts is null || SelectedDevice is not { } device)
            return;

        var title = files ? Strings.Resources.S_SELECT_FILE_PUSH : Strings.Resources.S_SELECT_FOLDER_PUSH;
        var paths = await Prompts.PickPathsAsync(title, files);
        if (paths.Count == 0)
            return;

        var folder = CurrentPath;
        var names = paths.Select(Path.GetFileName).OfType<string>().ToList();
        var taken = names.Where(name => _listing.Any(i => i.Name == name)).ToList();
        if (taken.Count > 0 && !await ConfirmReplace(taken))
            return;

        var transfer = NewTransfer(Strings.Resources.S_BUTTON_PUSH, paths.Count, names[0]);
        await RunTransfer(transfer, _ =>
        {
            var parent = Path.GetDirectoryName(paths[0]) ?? "";
            var root = BatchRoot(parent, FilePathType.Windows, paths.Select(SyncFile.FromLocal));

            return new SyncTransfer(SyncDirection.Push, device, root, folder);
        });

        if (CurrentPath == folder)
            ShowLocation(folder);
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

    private TransferItem NewTransfer(string action, int count, string firstName)
    {
        var what = count == 1 ? firstName : Strings.Plurals.Items(count);
        TransferItem transfer = new($"{action}: {what}");
        Transfers.Insert(0, transfer);

        // The status bar keeps the running ones and the latest few that ended
        while (Transfers.Count > MaxShownTransfers && Transfers.LastOrDefault(t => !t.IsRunning) is { } ended)
        {
            Transfers.Remove(ended);
        }

        return transfer;
    }

    /// <summary>Lists the source off the UI thread, then runs the transfer, its progress shown on <paramref name="item"/>.</summary>
    private async Task RunTransfer(TransferItem item, Func<CancellationToken, SyncTransfer> create)
    {
        SyncTransferResult result;
        try
        {
            result = await Task.Run(async () =>
            {
                var transfer = create(item.Token);
                transfer.ProgressChanged += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => item.Update(transfer));

                return await transfer.RunAsync(item.Token);
            });
        }
        catch (Exception e)
        {
            result = new(0, 0, 0, TimeSpan.Zero, item.Token.IsCancellationRequested, e.Message);
        }

        item.Finish(result);
    }
}

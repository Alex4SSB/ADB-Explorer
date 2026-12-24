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

    private bool CanPush() => Actions.PushFilesFoldersEnabled;

    /// <summary>Pulls the selected items into a local folder the user picks.</summary>
    [RelayCommand(CanExecute = nameof(CanPull))]
    private async Task Pull()
    {
        if (Prompts is null || ActionDevice is not { } device)
            return;

        DropOwnClipboard();

        List<FileClassBase> items = [.. ActionItems.Select(i => i.File).OfType<FileClassBase>()];
        if (items.Count == 0 || await Prompts.PickPathAsync(Actions.PullDescription.Value, file: false) is not { } folder)
            return;

        await PullInto(device, items, folder);
    }

    /// <summary>A double-clicked row: folders open, files are pulled to the default folder when "pull on double-click" is on.</summary>
    public void DoubleClick(FileItem item)
    {
        // As the Windows app: nothing opens from the recycle bin, and only files that don't open are pulled
        if (IsRecycleBin)
            return;

        if (item.Package is null && item.Type is AbstractFile.FileType.File && OpenedPath(item) is null)
            PullOnDoubleClick();
        else
            Open(item);
    }

    /// <summary>Pulls the selection to the default folder, when the settings say double-click does.</summary>
    private void PullOnDoubleClick()
    {
        var settings = CoreData.Settings;
        if (!settings.DoubleClickToPull || !settings.IsPullOnDoubleClickEnabled || !Actions.PullEnabled || ActionDevice is not { } device)
            return;

        List<FileClassBase> items = [.. ActionItems.Select(i => i.File).OfType<FileClassBase>()];
        if (items.Count > 0)
            _ = PullInto(device, items, settings.DefaultFolder);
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

        var parent = CommonFolder(items.Select(i => i.FullPath), device);
        var outcome = await AskConflicts(items, DescribeFile, parent, folder, name => MergeConflicts.GetLocalDestEntry(folder, name),
            StringComparer.Ordinal, sourceIsLocal: false, targetIsLocal: true, device);

        if (outcome is not { Items.Count: > 0 } merge)
            return;

        items = [.. merge.Items];

        // Archive members are extracted to a staging folder first, and pulled from there
        var hasMembers = items.Any(i => ArchivePath.IsArchivePath(i.FullPath, device.ID));
        var stagingRoot = hasMembers ? ArchiveStaging.CreateStagingRoot(device.ID) : null;
        var title = Title(Strings.Resources.S_PULL_ACTION, items.Count, items[0].FullName);
        Enqueue(new(FileOperationBase.OperationType.Pull, device, title, parent, folder,
            token => BatchRoot(parent, FilePathType.Android, KeptTrees(DeviceTrees(device, items, stagingRoot, token), merge.Answers, Path.DirectorySeparatorChar)))
        {
            Cleanup = () =>
            {
                if (stagingRoot is not null)
                    ArchiveStaging.CleanupStaging(device.ID, stagingRoot);
            },
            OriginOf = file => OriginOf(device, items, stagingRoot, file),
            Displaced = [.. items.SelectMany(i => merge.Answers.DisplacedBy(i.FullPath, folder))],
            FilesSkipped = merge.Answers.SkippedCount,
        });
    }

    /// <summary>The deepest folder all the items are in, which stands for them as the source.</summary>
    private static string CommonFolder(IEnumerable<string> paths, LogicalDeviceViewModel? device)
    {
        List<string> parents = [.. paths.Select(path => PathHelper.GetParentPath(path, device?.ID)).Distinct(StringComparer.Ordinal)];

        return parents.Count == 1 ? parents[0] : PathHelper.GetLowestCommonParent(parents, device?.ID);
    }


    /// <summary>The tree of each device item with the item's own path, archive members from the staging folder.</summary>
    private static IEnumerable<(string Key, SyncFile Tree)> DeviceTrees(LogicalDeviceViewModel device, IReadOnlyList<FileClassBase> items, string? stagingRoot, CancellationToken token)
        => items.Select((item, i) =>
        {
            var staged = stagingRoot is null ? item : StageMember(device, item, $"{stagingRoot}/{i}", token);

            return (item.FullPath, SyncTransfer.DeviceTree(device.ID, staged, token));
        });

    /// <summary>Where a file in <see cref="DeviceTrees"/> is really from: its archive, for one in the staging folder.</summary>
    private static FileSpot OriginOf(LogicalDeviceViewModel device, IReadOnlyList<FileClassBase> items, string? stagingRoot, SyncFile file)
    {
        if (stagingRoot is null || !file.FullPath.StartsWith($"{stagingRoot}/", StringComparison.Ordinal))
            return file.FullPath;

        // {index}/{name}, and the path inside a folder
        var parts = file.FullPath[(stagingRoot.Length + 1)..].Split('/', 3);
        ArchivePath.TryParse(items[int.Parse(parts[0])].FullPath, out var archive, out var member, device.ID);
        FileSpot origin = new(member, archive);

        return parts.Length < 3 ? origin : origin.Below(parts[2]);
    }

    /// <summary>An archive member extracted into <paramref name="stagingFolder"/> under its own name; other items as they are.</summary>
    private static FileClassBase StageMember(LogicalDeviceViewModel device, FileClassBase item, string stagingFolder, CancellationToken token)
    {
        if (!ArchivePath.TryParse(item.FullPath, out var archive, out var member, device.ID) || member.Length == 0)
            return item;

        var staged = $"{stagingFolder}/{item.FullName}";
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

        DropOwnClipboard();

        // As in the Windows app, a single selected folder or tar is the target, else the open folder
        var (target, listing) = PasteTarget(device);
        var title = string.Format(Strings.Resources.S_PUSH_TO, DisplayNames.Of(target, device.ID));
        var paths = await Prompts.PickPathsAsync(title, files);
        if (paths.Count == 0)
            return;

        await PushPaths(device, paths, target, listing);
    }

    /// <summary>Pushes local files or folders into a device folder, asking before replacing items it's known to have.</summary>
    /// <param name="listing">The folder's items, or null to read its names from the device.</param>
    /// <param name="onCreated">Gets the operation before it's queued.</param>
    private async Task PushPaths(LogicalDeviceViewModel device, IReadOnlyList<string> paths, string folder, IReadOnlyList<FileItem>? listing,
        Action<TransferOperation>? onCreated = null)
    {
        var parent = CommonFolder(paths, device: null);
        var existing = await FolderEntries(device, folder, listing);
        var outcome = await AskConflicts(paths, DescribeLocal, parent, folder, name => existing.GetValueOrDefault(name),
            existing.Comparer, sourceIsLocal: true, targetIsLocal: false, device);

        if (outcome is not { Items.Count: > 0 } merge)
            return;

        paths = merge.Items;

        var title = Title(Strings.Resources.S_BUTTON_PUSH, paths.Count, Path.GetFileName(paths[0]));
        SyncFile Batch() => BatchRoot(parent, FilePathType.Windows, KeptTrees(paths.Select(path => (path, SyncFile.FromLocal(path))), merge.Answers, '/'));

        TransferOperation operation;
        if (ArchivePath.TryParse(folder, out var archive, out var inside, device.ID))
        {
            // Into a tar: pushed to a staging folder, then moved into the extracted archive, which is repacked
            var stagingRoot = ArchiveStaging.CreateStagingRoot(device.ID);
            var incoming = $"{stagingRoot}/incoming";
            List<string> sent = [];
            operation = new(FileOperationBase.OperationType.Push, device, title, parent, folder, _ =>
            {
                DeviceFileCommands.MakeDirs(device.ID, [incoming]).GetAwaiter().GetResult();
                var batch = Batch();
                sent = NamesOf(batch);

                return batch;
            })
            {
                TransferTarget = incoming,
                ArchiveTarget = new(inside, archive),
                AfterTransfer = token => AddToTar(device, archive, inside, incoming, sent, ReplacedNames(merge.Answers, paths.Select(path => (path, Path.GetFileName(path)))), token),
                Cleanup = () => ArchiveStaging.CleanupStaging(device.ID, stagingRoot),
            };
        }
        else
        {
            operation = new(FileOperationBase.OperationType.Push, device, title, parent, folder, _ => Batch())
            {
                Displaced = [.. paths.SelectMany(path => merge.Answers.DisplacedBy(path, folder))],
            };
        }

        operation.FilesSkipped = merge.Answers.SkippedCount;
        onCreated?.Invoke(operation);

        // The open folder shows what was pushed into it
        operation.WhenFinished(_ =>
        {
            _host.ReloadFolder(device, folder);
            _host.Tree.ReloadFolder(device.ID, folder);
        });

        Enqueue(operation);
    }

    /// <summary>The names a batch's items get; folders of one name merge.</summary>
    private static List<string> NamesOf(SyncFile batch) => [.. batch.Children.Select(c => c.FullName).Distinct(StringComparer.Ordinal)];

    /// <summary>Names of items that go over what's in the target, which may be of another kind.</summary>
    private static HashSet<string> ReplacedNames(MergeConflicts.MergeAnswers answers, IEnumerable<(string Key, string Name)> items)
        => items.Where(i => answers.IsReplaced(i.Key, i.Name)).Select(i => i.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>Moves the named items from a device folder into a folder of a tar, merging folders and replacing files.</summary>
    /// <param name="replaced">Names that may be replaced by an item of another kind.</param>
    private static void AddToTar(LogicalDeviceViewModel device, string archive, string inside, string incoming, IReadOnlyList<string> names, IReadOnlySet<string> replaced, CancellationToken token)
    {
        // Everything in the folders was skipped
        if (names.Count == 0)
            return;

        ArchiveEditing.AddTarMembers(device.ID, archive, inside, dest =>
        {
            foreach (var name in names)
            {
                token.ThrowIfCancellationRequested();
                if (!DeviceFileCommands.Place(device.ID, $"{incoming}/{name}", $"{dest}/{name}", isMove: true, out var error, replaced.Contains(name)))
                    throw new IOException($"{name}: {error.Trim()}");
            }
        }, token);
    }

    /// <summary>A local item, as the conflict dialogs compare it.</summary>
    private static MergeConflicts.ConflictCandidate DescribeLocal(string path)
    {
        var name = Path.GetFileName(path);
        var entry = MergeConflicts.GetLocalDestEntry(Path.GetDirectoryName(path) ?? "", name);

        return new(path, name, entry.IsDirectory, entry.Size, entry.MtimeUtc);
    }

    /// <inheritdoc cref="DescribeLocal"/>
    private static MergeConflicts.ConflictCandidate DescribeFile(FileClassBase file)
        => new(file.FullPath, file.FullName, file.IsDirectory, file.IsDirectory ? null : file.Size, file.ModifiedTime?.ToUniversalTime());

    /// <summary>The trees without the files the user chose to skip.</summary>
    /// <param name="trees">Each with the path of the item it was asked about by.</param>
    private static IEnumerable<SyncFile> KeptTrees(IEnumerable<(string Key, SyncFile Tree)> trees, MergeConflicts.MergeAnswers answers, char separator)
        => trees.Where(item => answers.Filter(item.Key, item.Tree, separator)).Select(item => item.Tree);

    /// <summary>
    /// Copies or moves items to another device, through this computer without a temporary file. Archive members are unpacked
    /// on their device first, and an archive target is filled through a staging folder on its own.
    /// </summary>
    private async Task<bool> TransferBetweenDevices(LogicalDeviceViewModel source, LogicalDeviceViewModel target, IReadOnlyList<FileItem> items, string folder, bool isCut, Dictionary<string, MergeConflicts.DestEntry> existing)
    {
        if (await ResolveDeviceConflicts(target, items, folder, existing, source) is not { } merge)
            return false;

        // Under the name shown: one from the recycle bin or an app has another on the device
        List<FileClassBase> files = [.. merge.Items.Select(i => new FileClassBase(i.Name, i.FullPath, i.Type, size: i.Size, modifiedTime: i.Modified))];
        if (files.Count == 0)
            return true;

        var parent = CommonFolder(files.Select(f => f.FullPath), source);
        var action = isCut ? Strings.Resources.S_ACTION_MOVE : Strings.Resources.S_MENU_COPY;
        var type = isCut ? FileOperationBase.OperationType.Move : FileOperationBase.OperationType.Copy;
        var fromArchive = files.Any(f => ArchivePath.IsArchivePath(f.FullPath, source.ID));
        var sourceStaging = fromArchive ? ArchiveStaging.CreateStagingRoot(source.ID) : null;
        var intoArchive = ArchivePath.TryParse(folder, out var archive, out var inside, target.ID);
        var targetStaging = intoArchive ? ArchiveStaging.CreateStagingRoot(target.ID) : null;
        var incoming = $"{targetStaging}/incoming";
        List<string> sent = [];
        HashSet<string> transferred = [];
        TaskCompletionSource<bool> finished = new();
        FileSpot? archiveTarget = intoArchive ? new(inside, archive) : null;
        Action? removeSource = null;
        if (isCut)
            removeSource = () => RemoveTransferred(source, [.. files.Where(f => merge.Answers.SkippedInside(f.FullPath, f.FullName).Length == 0)], transferred);

        TransferOperation operation = new(type, source, Title(action, files.Count, files[0].FullName), parent, folder, token =>
        {
            if (intoArchive)
                DeviceFileCommands.MakeDirs(target.ID, [incoming]).GetAwaiter().GetResult();

            var batch = BatchRoot(parent, FilePathType.Android, KeptTrees(DeviceTrees(source, files, sourceStaging, token), merge.Answers, '/'));
            sent = NamesOf(batch);
            transferred = FolderTrees.FilePaths(batch).ToHashSet(StringComparer.Ordinal);

            return batch;
        })
        {
            TargetDevice = target,
            TransferTarget = intoArchive ? incoming : null,
            FilesSkipped = merge.Answers.SkippedCount,
            Displaced = intoArchive ? [] : [.. files.SelectMany(f => merge.Answers.DisplacedBy(f.FullPath, folder))],
            ArchiveTarget = archiveTarget,
            OriginOf = file => OriginOf(source, files, sourceStaging, file),
            AfterTransfer = token =>
            {
                if (intoArchive)
                    AddToTar(target, archive, inside, incoming, sent, ReplacedNames(merge.Answers, files.Select(f => (f.FullPath, f.FullName))), token);
            },
            RemoveSource = removeSource,
            Cleanup = () =>
            {
                if (sourceStaging is not null)
                    ArchiveStaging.CleanupStaging(source.ID, sourceStaging);

                if (targetStaging is not null)
                    ArchiveStaging.CleanupStaging(target.ID, targetStaging);
            },
        };

        operation.WhenFinished(status =>
        {
            _host.ReloadFolder(target, folder);
            _host.Tree.ReloadFolder(target.ID, folder);
            if (isCut)
            {
                foreach (var emptied in FoldersOf(files.Select(f => f.FullPath), source))
                {
                    _host.ReloadFolder(source, emptied);
                    _host.Tree.ReloadFolder(source.ID, emptied);
                }

                _ = RemoveGone(source, files.Select(f => f.FullPath));
            }

            finished.TrySetResult(status is FileOperationBase.OperationStatus.Completed);
        });

        Enqueue(operation);

        return await finished.Task;
    }

    /// <summary>Deletes what a move put on another device. A folder holding anything that isn't in <paramref name="transferred"/> stays.</summary>
    private static void RemoveTransferred(LogicalDeviceViewModel source, IReadOnlyList<FileClassBase> files, IReadOnlySet<string> transferred)
    {
        List<string> gone = [];
        List<(string Archive, string Member)> members = [];
        foreach (var file in files)
        {
            if (ArchivePath.TryParse(file.FullPath, out var archive, out var member, source.ID) && member.Length > 0)
            {
                members.Add((archive, member));
                continue;
            }

            if (FolderTrees.IsAllTransferred(source.ID, file, transferred))
                gone.Add(file.FullPath);
        }

        if (gone.Count > 0 && !DeviceFileCommands.Delete(source.ID, gone, out var error))
            throw new IOException(error.Trim());

        foreach (var group in members.GroupBy(m => m.Archive, m => m.Member))
        {
            ArchiveEditing.DeleteTarMembers(source.ID, group.Key, [.. group]);
        }
    }

    /// <summary>A folder standing for the items' own, so several items go as one tree, as the Windows app's batches do.</summary>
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

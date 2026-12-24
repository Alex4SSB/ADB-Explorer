using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>Archives: Copy contents and Extract here, Compress to, and changes inside a tar.</summary>
public sealed partial class ExplorerPaneViewModel
{
    /// <summary>The single selected archive that can be browsed, outside an archive and the special drives.</summary>
    private FileItem? SelectedArchive
        => _actionContext is { } context && FileActionRules.SelectedArchive(context) is not null && ActionItems is [var item] ? item : null;

    private bool CanCopyContents() => Actions.IsCopyContentsEnabled;

    private bool CanExtractHere() => Actions.IsExtractHereEnabled;

    /// <summary>Puts the archive's top-level members on the clipboard, to paste as an extraction.</summary>
    [RelayCommand(CanExecute = nameof(CanCopyContents))]
    private async Task CopyArchiveContents()
    {
        if (SelectedArchive is not { } archive || ActionDevice is not { } device)
            return;

        var members = await ListArchiveRoot(device, archive.FullPath);
        if (members.Count > 0)
            SetClipboard(members, ClipboardEffect.Copy);
    }

    /// <summary>Extracts the top-level members of the selected archive into its folder, or of a copied one into the selected or open folder.</summary>
    [RelayCommand(CanExecute = nameof(CanExtractHere))]
    private async Task ExtractArchiveHere()
    {
        if (ActionDevice is not { } device || !CanExtractHere())
            return;

        var folder = ActionFolder;
        var listing = ActionListing;
        var archive = SelectedArchive?.FullPath;
        if (archive is null)
        {
            archive = FileActionRules.CopiedArchive(CopyPaste, device);
            (folder, listing) = PasteTarget(device);
        }

        if (archive is null)
            return;

        var members = await ListArchiveRoot(device, archive);
        if (members.Count > 0)
            await TransferOnDevice(device, members, folder, isCut: false, listing);
    }

    private async Task<IReadOnlyList<FileItem>> ListArchiveRoot(LogicalDeviceViewModel device, string archive)
    {
        try
        {
            return await Task.Run(() => ArchiveListing.ListEntries(device.ID, archive, "", CoreData.GetDeviceToken())
                .Select(stat => FileItem.From(new FileClassBase(stat)))
                .ToList());
        }
        catch (Exception e)
        {
            Status = e.Message.Trim();
            return [];
        }
    }

    /// <summary>The new archive being named inline, and the items it will hold.</summary>
    private (FileItem Item, IReadOnlyList<string> Sources)? _pendingCompress;

    /// <summary>Whether the open folder can take a new tar archive: writable, not an archive, and the device has tar.</summary>
    internal bool CanCompress
        => Actions.IsCompressToEnabled;

    /// <summary>The tar formats an archive can be made in, each with its compression, when the device's tar supports them.</summary>
    private static readonly (string Extension, TarCompression Compression)[] TarFormats =
    [
        (".tar", TarCompression.None),
        (".tar.gz", TarCompression.Gzip),
        (".tar.bz2", TarCompression.Bzip2),
        (".tar.xz", TarCompression.Xz),
        (".tar.zst", TarCompression.Zstd),
    ];

    public static IReadOnlyList<string> TarExtensions { get; } = [.. TarFormats.Select(f => f.Extension)];

    /// <summary>As the Windows app's IsTar*Supported: the device's probed support for the format's compression.</summary>
    internal bool CanCreateArchive(string extension)
        => ActionDevice is { } device
        && TarFormats.FirstOrDefault(f => f.Extension == extension) is { Extension: not null } format
        && ShellCommands.CanCreateTar(device.ID, format.Compression);

    /// <summary>
    /// As the Windows app: a new archive row named after the first selected item (or "New archive"), renamed inline;
    /// committing the name creates it, holding the selection when <paramref name="withSelection"/>.
    /// </summary>
    public void BeginCompress(string extension, bool withSelection)
    {
        if (!CanCompress)
            return;

        DropOwnClipboard();

        List<string> sources = withSelection ? [.. ActionItems.Select(i => i.FullPath)] : [];
        var baseName = Strings.Resources.S_NEW_ARCHIVE;
        if (withSelection && ActionItems.FirstOrDefault() is { } first)
        {
            var firstExtension = first.IsFolderLike ? "" : PathHelper.GetExtension(first.Name);
            baseName = first.Name[..^firstExtension.Length];
        }

        var taken = (ActionListing ?? []).Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
        var name = baseName + extension;
        for (var i = 2; taken.Contains(name); i++)
            name = $"{baseName} ({i}){extension}";

        var item = new FileItem(name, ChildPath(CurrentPath, name), FileKind.File, AbstractFile.FileType.File, null, null) { IsTemp = true };
        _pendingCompress = (item, sources);
        AddNewRow(item);
    }

    /// <summary>The items a new archive row holds, once; null for any other row.</summary>
    private IReadOnlyList<string>? TakePendingCompress(FileItem item)
    {
        if (_pendingCompress is not { } pending || pending.Item != item)
            return null;

        _pendingCompress = null;

        return pending.Sources;
    }

    /// <summary>
    /// Pastes into a folder inside a tar: the tar is extracted once, the items are copied, moved or extracted
    /// into it, and it's repacked. Folders merge, and taken files are asked about.
    /// </summary>
    private async Task<bool> TransferIntoArchive(LogicalDeviceViewModel device, IReadOnlyList<FileItem> items, string archive, string inside, bool isCut, Dictionary<string, MergeConflicts.DestEntry> existing)
    {
        var folder = ArchivePath.Join(archive, inside);
        var taken = existing.Keys.ToHashSet(existing.Comparer);
        if (await ResolveDeviceConflicts(device, items, folder, existing) is not { } merge)
            return false;

        items = merge.Items;
        var answers = merge.Answers;

        List<(FileItem Item, string Name, bool IsInPlace)> placed = [];
        foreach (var item in items)
        {
            var isInPlace = IsIn(item, folder);
            if (isCut && isInPlace)
                continue;

            placed.Add((item, PathHelper.PlacedName(item.Name, isInPlace, taken), isInPlace));
        }

        if (placed.Count == 0)
            return true;

        var type = isCut ? FileOperationBase.OperationType.Move : FileOperationBase.OperationType.Copy;
        var action = isCut ? Strings.Resources.S_ACTION_MOVE : Strings.Resources.S_MENU_COPY;

        return await RunDeviceOperation(device, type, action, [.. placed.Select(p => p.Item)], folder, (operation, token) =>
        {
            List<string> errors = [];
            HashSet<string> failed = [];
            List<PlacedItem> copied = [];

            // When transfers are validated, the files are compared before their sources are deleted
            var isMove = isCut && !operation.ValidatesWhenDone;
            FileSpot targetFolder = new(inside, archive);
            ArchiveEditing.AddTarMembers(device.ID, archive, inside, dest =>
            {
                var root = inside.Length == 0 ? dest : dest[..^(inside.Length + 1)];
                foreach (var (item, name, isInPlace) in placed)
                {
                    var target = ChildPath(dest, name);
                    var (replace, skipped) = AnswersFor(answers, item, isInPlace);

                    string error;
                    bool done;
                    FileSpot origin = item.FullPath;
                    if (ArchivePath.TryParse(item.FullPath, out var source, out var member, device.ID) && member.Length > 0)
                    {
                        origin = new(member, source);

                        // A member of this tar is already in the extracted tree
                        if (source == archive)
                        {
                            done = DeviceFileCommands.Place(device.ID, ChildPath(root, member), target, isCut, out error, replace, skipped);
                        }
                        else
                        {
                            done = TryExtract(device, item, target, replace, skipped, out error) is true;
                        }
                    }
                    else
                    {
                        done = DeviceFileCommands.Place(device.ID, item.FullPath, target, isMove, out error, replace, skipped);
                    }

                    // What was moved, here or inside the tar, has no source left to compare with
                    var isMoved = origin.Archive == archive ? isCut : isMove && origin.Archive is null;

                    if (!done)
                    {
                        errors.Add($"{item.Name}: {error.Trim()}");
                        failed.Add(item.FullPath);
                    }
                    else if (!isMoved)
                    {
                        copied.Add(new(origin, item.IsFolderLike, targetFolder.Below(name), skipped));
                    }
                }
            }, token);

            // Members moved out of another archive leave it after it's written, as do files that were copied to be compared
            if (operation.ValidatePlaced(copied, isCut, token) && isCut)
            {
                List<FileItem> done = [.. placed.Select(p => p.Item).Where(i => !failed.Contains(i.FullPath)
                    && answers.SkippedInside(i.FullPath, i.Name).Length == 0
                    && !ArchivePath.GetArchivePath(i.FullPath, device.ID).Equals(archive, StringComparison.Ordinal))];

                DeleteExtracted(device, done, errors);

                List<string> left = [.. done.Where(i => !isMove && !IsArchiveMember(device, i)).Select(i => i.FullPath)];
                if (left.Count > 0 && !DeviceFileCommands.Delete(device.ID, left, out var error))
                    errors.Add(error.Trim());
            }

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));
        });
    }

    private static bool IsArchiveMember(LogicalDeviceViewModel device, FileItem item)
        => ArchivePath.TryParse(item.FullPath, out _, out var member, device.ID) && member.Length > 0;

    /// <summary>
    /// Runs a change on the device as an Operations entry, titled as the Windows app's batches are.
    /// The folder shown reloads when it ends, with a failure in the status bar.
    /// </summary>
    /// <returns>Whether it completed.</returns>
    private Task<bool> RunDeviceOperation(LogicalDeviceViewModel device, FileOperationBase.OperationType type, string action, IReadOnlyList<FileItem> items, string target, Action<CancellationToken> work, string? select = null)
        => RunDeviceOperation(device, type, action, items, target, (_, token) => work(token), select);

    /// <param name="work">Gets the operation too, to have it validate what was placed.</param>
    /// <inheritdoc cref="RunDeviceOperation(LogicalDeviceViewModel, FileOperationBase.OperationType, string, IReadOnlyList{FileItem}, string, Action{CancellationToken}, string?)"/>
    private Task<bool> RunDeviceOperation(LogicalDeviceViewModel device, FileOperationBase.OperationType type, string action, IReadOnlyList<FileItem> items, string target, Action<TransferOperation, CancellationToken> work, string? select = null)
    {
        var path = CurrentPath;
        var source = items.Count > 0 ? CommonFolder(items.Select(i => i.FullPath), device) : path;
        var title = Title(action, items.Count, items.FirstOrDefault()?.Name ?? "");
        TaskCompletionSource<bool> finished = new();

        // Installing leaves the items, and the paths of apps aren't files
        var mayRemove = type is FileOperationBase.OperationType.Move or FileOperationBase.OperationType.Extract
            or FileOperationBase.OperationType.Recycle or FileOperationBase.OperationType.Delete;

        TransferOperation operation = new(type, device, title, source, target, work);
        operation.WhenFinished(status =>
        {
            string? error = null;
            if (status is not FileOperationBase.OperationStatus.Completed)
                error = operation.Error ?? operation.StatusName;

            ReloadAfterChange(path, error, select);
            _host.ReloadFolder(device, target, except: this);
            if (mayRemove)
            {
                foreach (var folder in FoldersOf(items.Select(i => i.FullPath), device).Where(folder => folder != target))
                {
                    _host.ReloadFolder(device, folder, except: this);
                }

                _ = RemoveGone(device, items.Where(i => i.Package is null).Select(i => i.FullPath));
            }

            // What a failed operation did place shows too
            if (type is FileOperationBase.OperationType.Move or FileOperationBase.OperationType.Copy or FileOperationBase.OperationType.Extract
                && items.Any(i => i.IsFolderLike))
            {
                _host.Tree.ReloadFolder(device.ID, target);
            }

            finished.TrySetResult(status is FileOperationBase.OperationStatus.Completed);
        });

        Enqueue(operation);

        return finished.Task;
    }

    /// <summary>Lists the open folder again after a change in it; search results stay as they are.</summary>
    /// <param name="path">The folder that was open when the change began.</param>
    /// <param name="select">An item to select, when nothing failed.</param>
    private void ReloadAfterChange(string path, string? error, string? select)
    {
        if (IsSearchMode)
        {
            if (error is not null)
                Status = error;

            return;
        }

        if (error is not null)
            _pendingError = error;

        if (CurrentPath != path)
            return;

        if (error is null)
            _selectAfterListing = select;

        ShowLocation(path);
    }

    private static IEnumerable<string> FoldersOf(IEnumerable<string> paths, LogicalDeviceViewModel device)
        => paths.Select(path => PathHelper.GetParentPath(path, device.ID)).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Takes what a move or delete really removed out of the tree and of open search results: a folder with a skipped file,
    /// or an item that failed, is still there.
    /// </summary>
    private async Task RemoveGone(LogicalDeviceViewModel device, IEnumerable<string> paths)
    {
        List<string> checkedPaths = [.. paths];
        var gone = await Task.Run(() => DeviceFileCommands.FindGone(device.ID, checkedPaths));
        foreach (var path in gone)
        {
            _host.Tree.RemoveDeletedFolder(device.ID, path);
        }

        if (gone.Count > 0)
            _host.RemoveFromSearches(device, gone);
    }

    /// <summary>Removes moved archive members from their archives.</summary>
    private static void DeleteExtracted(LogicalDeviceViewModel device, IReadOnlyList<FileItem> items, List<string> errors)
    {
        var byArchive = items
            .Select(i => (Item: i, Ok: ArchivePath.TryParse(i.FullPath, out var a, out var m, device.ID), Archive: a, Member: m))
            .Where(x => x.Ok && x.Member.Length > 0)
            .GroupBy(x => x.Archive);

        foreach (var group in byArchive)
        {
            try
            {
                ArchiveEditing.DeleteTarMembers(device.ID, group.Key, [.. group.Select(x => x.Member)]);
            }
            catch (Exception e)
            {
                errors.Add($"{PathHelper.GetFullName(group.Key)}: {e.Message.Trim()}");
            }
        }
    }
}

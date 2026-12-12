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
    internal FileItem? SelectedArchive
    {
        get
        {
            if (ActionDevice is not { } device || IsAppDrive || IsRecycleBin || ActionItems.ToList() is not [{ Kind: FileKind.File } item])
                return null;

            var insideArchive = ArchivePath.IsArchivePath(ActionFolder, device.ID);

            return ArchiveFormats.CanNavigateIntoArchive(item.FullPath, item.Name, device.ID, insideArchive) ? item : null;
        }
    }

    /// <summary>Puts the archive's top-level members on the clipboard, to paste as an extraction.</summary>
    [RelayCommand]
    private async Task CopyArchiveContents()
    {
        if (SelectedArchive is not { } archive || ActionDevice is not { } device)
            return;

        var members = await ListArchiveRoot(device, archive);
        if (members.Count > 0)
            SetClipboard(members, ClipboardEffect.Copy);
    }

    /// <summary>Extracts the archive's top-level members into the folder it's in.</summary>
    [RelayCommand]
    private async Task ExtractArchiveHere()
    {
        if (SelectedArchive is not { } archive || ActionDevice is not { } device)
            return;

        var folder = ActionFolder;
        if (DrivePaths.GetRestrictions(folder, device).ReadOnly)
            return;

        var listing = ActionListing;
        var members = await ListArchiveRoot(device, archive);
        if (members.Count > 0)
            await TransferOnDevice(device, members, folder, isCut: false, listing);
    }

    private async Task<IReadOnlyList<FileItem>> ListArchiveRoot(LogicalDeviceViewModel device, FileItem archive)
    {
        try
        {
            return await Task.Run(() => ArchiveListing.ListEntries(device.ID, archive.FullPath, "", CoreData.GetDeviceToken())
                .Select(FileItem.From)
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
        => _scope is null && Actions.NewEnabled && !Actions.IsArchive && ActionDevice is { } device && ShellCommands.TarExists(device.ID);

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

        _listing.Insert(0, item);
        Items.Insert(0, item);
        Prompts?.SelectOnly(item);
        StartRename(item);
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
    /// into it, and it's repacked. Copies get a new name when theirs is taken; a move asks before replacing.
    /// </summary>
    private async Task<bool> TransferIntoArchive(LogicalDeviceViewModel device, IReadOnlyList<FileItem> items, string archive, string inside, bool isCut, Dictionary<string, FolderEntry> existing)
    {
        var folder = ArchivePath.Join(archive, inside);
        var taken = existing.Keys.ToHashSet(StringComparer.Ordinal);
        if (await ResolveMoveConflicts(items, folder, isCut, existing) is not { } resolved)
            return false;

        items = resolved.Kept;
        var replaced = resolved.Replaced;

        List<(FileItem Item, string Name)> placed = [];
        foreach (var item in items)
        {
            if (isCut && ParentPath(item.FullPath) == folder.TrimEnd('/'))
                continue;

            var name = isCut || !taken.Contains(item.Name) ? item.Name : PathHelper.DuplicateFile(taken, item.Name, asCopy: true);
            taken.Add(name);
            placed.Add((item, name));
        }

        if (placed.Count == 0)
            return true;

        var type = isCut ? FileOperationBase.OperationType.Move : FileOperationBase.OperationType.Copy;
        var action = isCut ? Strings.Resources.S_ACTION_MOVE : Strings.Resources.S_MENU_COPY;

        return await RunDeviceOperation(device, type, action, [.. placed.Select(p => p.Item)], folder, token =>
        {
            List<string> errors = [];
            ArchiveEditing.AddTarMembers(device.ID, archive, inside, dest =>
            {
                var root = inside.Length == 0 ? dest : dest[..^(inside.Length + 1)];
                foreach (var (item, name) in placed)
                {
                    var target = ChildPath(dest, name);
                    if (replaced.Contains(name))
                        ArchiveStaging.RemoveDeviceTree(device.ID, target);

                    string error;
                    bool done;
                    if (ArchivePath.TryParse(item.FullPath, out var source, out var member, device.ID) && member.Length > 0)
                    {
                        // A member of this tar is already in the extracted tree
                        if (source == archive)
                        {
                            var from = ChildPath(root, member);
                            done = isCut
                                ? DeviceFileCommands.Move(device.ID, from, target, out error)
                                : DeviceFileCommands.Copy(device.ID, from, target, item.IsFolderLike, out error);
                        }
                        else
                        {
                            done = TryExtract(device, item, target, out error) is true;
                        }
                    }
                    else if (isCut)
                    {
                        done = DeviceFileCommands.Move(device.ID, item.FullPath, target, out error);
                    }
                    else
                    {
                        done = DeviceFileCommands.Copy(device.ID, item.FullPath, target, item.IsFolderLike, out error);
                    }

                    if (!done)
                        errors.Add($"{item.Name}: {error.Trim()}");
                }
            }, token);

            // Members moved out of another archive leave it after it's written
            if (isCut)
                DeleteExtracted(device, [.. placed.Select(p => p.Item).Where(i => !ArchivePath.GetArchivePath(i.FullPath, device.ID).Equals(archive, StringComparison.Ordinal))], errors);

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
    private Task<bool> RunDeviceOperation(LogicalDeviceViewModel device, FileOperationBase.OperationType type, string action, IReadOnlyList<FileItem> items, string target, Action<CancellationToken> work)
    {
        var path = CurrentPath;
        var source = items.Count > 0 ? ParentPath(items[0].FullPath) ?? path : path;
        var title = Title(action, items.Count, items.FirstOrDefault()?.Name ?? "");
        TaskCompletionSource<bool> finished = new();

        TransferOperation operation = new(type, device, title, source, target, work);
        operation.WhenFinished(status =>
        {
            if (status is not FileOperationBase.OperationStatus.Completed)
                _pendingError = operation.Error ?? operation.StatusName;

            if (CurrentPath == path)
                ShowLocation(path);

            finished.TrySetResult(status is FileOperationBase.OperationStatus.Completed);
        });

        Enqueue(operation);

        return finished.Task;
    }

    /// <summary>Removes moved archive members from their archives, except those that failed.</summary>
    private static void DeleteExtracted(LogicalDeviceViewModel device, IReadOnlyList<FileItem> items, List<string> errors)
    {
        var byArchive = items
            .Where(i => !errors.Any(e => e.StartsWith(i.Name + ":", StringComparison.Ordinal)))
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

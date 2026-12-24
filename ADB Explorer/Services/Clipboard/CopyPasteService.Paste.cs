using Vanara.Windows.Shell;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

public partial class CopyPasteService
{
    public static void VerifyAndPush(string targetPath, IEnumerable<ShellItem> pasteItems, LogicalDeviceViewModel? device = null)
        => VerifyAndPush(targetPath, pasteItems.Select(item => new FileClass(item)), DragDropEffects.Copy, device);

    public static async void VerifyAndPush(string targetPath, IEnumerable<FileClass> pasteItems, DragDropEffects dropEffects = DragDropEffects.Copy, LogicalDeviceViewModel? device = null)
        => await VerifyAndPushAsync(targetPath, pasteItems, dropEffects, device);

    /// <summary>Completes once the pushes are queued, or nothing is to be pushed.</summary>
    public static async Task VerifyAndPushAsync(string targetPath, IEnumerable<FileClass> pasteItems, DragDropEffects dropEffects = DragDropEffects.Copy, LogicalDeviceViewModel? device = null)
    {
        device ??= Data.ActiveDevice;
        if (device is null)
            return;

        var (files, answers) = await MergeFiles(targetPath, pasteItems, device);
        List<ShellItem> items = [.. files.Select(f => f.ShellItem).OfType<ShellItem>()];
        if (items.Count == 0)
            return;

        if (ArchiveHelper.CanPasteIntoArchive(targetPath, device.ID))
            ShellFileOperation.PushItemsToTar(device, items, targetPath, App.AppDispatcher, answers);
        else
            FileActionLogic.PushShellObjects(items, targetPath, dropEffects, answers, device);
    }

    /// <summary>
    /// Resolves conflicts at the target, then pushes the files a FileGroupDescriptor describes,
    /// each read from the data object's FileContents as it's pushed.
    /// </summary>
    public static async void VerifyAndPushContents(
        string targetPath,
        System.Runtime.InteropServices.ComTypes.IDataObject dataObject,
        FileDescriptor[] descriptors,
        LogicalDeviceViewModel? device)
    {
        device ??= Data.ActiveDevice;
        if (device is null)
            return;

        var roots = GetContentTrees(dataObject, descriptors);
        if (roots.Count == 0)
            return;

        // Conflicts inside a folder are found by listing its tree, which only exists here
        roots.ForEach(SyncFile.RegisterVirtualRoot);

        try
        {
            var candidates = roots.Select(root => new FileClass(
                root.FullName,
                root.FullPath,
                root.IsDirectory ? FileType.Folder : FileType.File,
                size: root.Size,
                modifiedTime: root.SourceModified) { PathType = FilePathType.Windows });

            var outcome = await MergeFiles(targetPath, candidates, device);
            if (outcome.Items.Count == 0)
                return;

            var kept = outcome.Items.Select(f => f.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            FileActionLogic.PushVirtualItems(
                [.. roots.Where(root => kept.Contains(root.FullPath))],
                targetPath,
                outcome.Answers,
                device);
        }
        finally
        {
            roots.ForEach(SyncFile.UnregisterVirtualRoot);
        }
    }

    /// <summary>
    /// The described files as trees, their content opened from the data object when pushed. Their paths are
    /// under the temp folder only to have a Windows shape; nothing is written there.
    /// </summary>
    internal static List<SyncFile> GetContentTrees(System.Runtime.InteropServices.ComTypes.IDataObject dataObject, FileDescriptor[] descriptors)
    {
        // A folder of their own, so trees of two pastes with the same names are told apart while registered
        var root = FileHelper.ConcatPaths(Data.RuntimeSettings.TempDragPath.TrimEnd('\\'), Guid.NewGuid().ToString("N"), '\\');
        Dictionary<string, SyncFile> nodes = new(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < descriptors.Length; i++)
        {
            var descriptor = descriptors[i];
            if (FileHelper.HasParentReference(descriptor.Name))
                continue;

            var index = i;
            var path = FileHelper.ConcatPaths(root, descriptor.Name, '\\');

            // A descriptor without FD_WRITESTIME reads as 1601
            DateTime? modified = descriptor.ChangeTimeUtc is { Year: > 1601 } time ? time : null;

            Func<Stream>? openContent = null;
            if (!descriptor.IsDirectory)
                openContent = () => ShellContentStream.FromDataObject(dataObject, index);

            nodes[path] = new(path, descriptor.IsDirectory, descriptor.Length, modified, openContent);
        }

        // Linked once all exist, as a folder may be described after its files, or not at all
        List<SyncFile> roots = [];
        foreach (var node in nodes.Values.ToList())
        {
            var child = node;
            var parentPath = FileHelper.GetParentPath(child.FullPath);
            while (parentPath.Length > root.Length)
            {
                if (nodes.TryGetValue(parentPath, out var parent))
                {
                    parent.Children.Add(child);
                    child = null;
                    break;
                }

                parent = new SyncFile(parentPath, true, null, null, null);
                nodes[parentPath] = parent;
                parent.Children.Add(child);
                child = parent;
                parentPath = FileHelper.GetParentPath(parentPath);
            }

            if (child is not null)
                roots.Add(child);
        }

        return roots;
    }

    /// <summary>Resolves conflicts at the target, then queues a device to device transfer.</summary>
    public static async void VerifyAndTransfer(
        string targetPath,
        IEnumerable<FileClass> transferItems,
        bool isMove,
        LogicalDeviceViewModel sourceDevice,
        LogicalDeviceViewModel targetDevice)
    {
        var (items, answers) = await MergeFiles(targetPath, transferItems, targetDevice, sourceDevice);
        if (items.Count == 0)
            return;

        try
        {
            await Task.Run(() => FileActionLogic.TransferItems(items, targetPath, isMove, sourceDevice, targetDevice, answers));
        }
        catch (Exception e)
        {
            DialogService.ShowMessage(e.Message,
                                      Strings.Resources.S_DEST_ERR,
                                      DialogService.DialogIcon.Critical,
                                      copyToClipboard: true,
                                      error: DialogError.DestinationPathFailed);
        }
    }

    public async void VerifyAndPaste(DragDropEffects cutType,
                               string targetPath,
                               IEnumerable<FileClass> pasteItems,
                               Dispatcher dispatcher,
                               LogicalDeviceViewModel device,
                               string currentPath)
    {
        pasteItems = await RemoveAncestor(pasteItems, targetPath, cutType);

        // Cutting into the folder an item came from leaves it in place
        if (cutType is DragDropEffects.Move)
            pasteItems = pasteItems.Where(f => f.ParentPath != targetPath);

        List<FileClass> items = [.. pasteItems];
        if (items.Count == 0)
            return;

        var isLink = cutType is DragDropEffects.Link;
        var isIntoArchive = ArchivePath.IsArchivePath(targetPath, device.ID);
        if (isIntoArchive && (isLink || !ArchiveHelper.CanPasteIntoArchive(targetPath, device.ID) || ArchiveExtract.IsArchiveSource(items, device.ID)))
            return;

        // Links, and copies next to the item itself, get a new name when theirs is taken
        IEnumerable<string> existing = [];
        if (!isIntoArchive && (isLink || items.Any(f => f.ParentPath == targetPath)))
            existing = await GetNamesIn(targetPath, device);

        var answers = MergeConflicts.MergeAnswers.None;
        if (!isLink)
        {
            var outcome = await MergeFiles(targetPath, items, device);
            items = [.. outcome.Items];
            answers = outcome.Answers;
            if (items.Count == 0)
                return;
        }

        // Device paste into a modifiable tar archive.
        if (isIntoArchive)
        {
            ShellFileOperation.PasteItemsToTar(device, items, targetPath, dispatcher, cutType, answers);
            return;
        }

        // Archive sources: extract selected members (copy only — no in-archive cut yet). A search finds them along with files.
        var members = items.Where(f => ArchiveExtract.IsArchiveSource(f, device.ID)).ToList();
        if (members.Count > 0)
        {
            ShellFileOperation.ExtractItems(device, members, targetPath, dispatcher, answers);
            items = [.. items.Except(members)];
        }

        if (items.Count > 0)
            ShellFileOperation.MoveItems(device, items, targetPath, currentPath, existing, dispatcher, cutType, answers);
    }

    /// <summary>
    /// Check for pasting in descendant or self
    /// </summary>
    public async Task<IEnumerable<FileClass>> RemoveAncestor(IEnumerable<FileClass> pasteItems, string targetPath, DragDropEffects cutType)
    {
        if (cutType is DragDropEffects.Link || !IsSelf)
            return pasteItems;

        var ancestors = pasteItems.Where(f => f.Relation(targetPath) is RelationType.Self or RelationType.Descendant).ToList();
        if (ancestors.Count == 0)
            return pasteItems;

        var result = await DialogService.ShowConfirmation(
            string.Format(Strings.Resources.S_PASTE_ANCESTOR, string.Join(", ", ancestors.Select(f => f.FullName))),
            IsDrag ? Strings.Resources.S_DROP_CONFLICT_TITLE : Strings.Resources.S_PASTE_CONFLICT_TITLE,
            Strings.Resources.S_SKIP,
            cancelText: Strings.Resources.S_BUTTON_ABORT,
            icon: DialogService.DialogIcon.Exclamation);

        return result.Item1 is Wpf.Ui.Controls.ContentDialogResult.Primary
            ? pasteItems.Except(ancestors)
            : [];
    }
}

namespace ADB_Explorer.ViewModels;

public partial class NavigationTreeViewModel
{
    private readonly Dictionary<NavigationTreeNode, Task> _childLoadTasks = [];

    private void AddSubfolders(NavigationTreeNode node)
    {
        if (Actions.IsAppDrive || Actions.ListingInProgress)
            return;

        if (node.Drive?.Type is AbstractDrive.DriveType.Package or AbstractDrive.DriveType.Trash)
            return;

        ApplyTreeFolders(node, CurrentSubfolders().ToList());
        node.ChildrenLoaded = true;
        node.ChildrenLoading = false;
        UpdateCanExpand(node);
    }

    private IEnumerable<FileClassBase> CurrentSubfolders()
    {
        var source = _currentExplorerItems();
        if (source is null)
            return [];

        return SubfoldersOf(source, ActiveDevice?.ID, Actions.IsArchive);
    }

    /// <summary>The items of a folder's listing that can be navigated into: folders and navigable archives.</summary>
    public static IEnumerable<FileClassBase> SubfoldersOf(IEnumerable<IBrowserItem> source, string? deviceId, bool isInsideArchive)
    {
        var allowHidden = CoreData.Settings.ShowHiddenItems;
        foreach (var item in source)
        {
            if (item is not FileClassBase file)
                continue;

            if (!allowHidden && file.IsHidden)
                continue;

            if (PathHelper.IsHiddenRecycleItem(file))
                continue;

            if (file.IsDirectory)
            {
                yield return file;
                continue;
            }

            if (deviceId is not null
                && ArchiveFormats.CanNavigateIntoArchive(file.FullPath, file.FullName, deviceId, isInsideArchive))
                yield return file;
        }
    }

    private void OnTreeNodeExpanded(NavigationTreeNode node)
    {
        if (node.Device is not null)
            return;

        if (node.Drive?.Type is AbstractDrive.DriveType.Package or AbstractDrive.DriveType.Trash)
            return;

        _ = LoadTreeChildrenAsync(node);
    }

    private Task LoadTreeChildrenAsync(NavigationTreeNode node)
    {
        if (node.ChildrenLoaded)
            return Task.CompletedTask;

        if (_childLoadTasks.TryGetValue(node, out var inflight))
            return inflight;

        var task = LoadTreeChildrenCoreAsync(node);
        _childLoadTasks[node] = task;
        _ = task.ContinueWith(_ => PlatformServices.Dispatcher.Invoke(() =>
        {
            if (_childLoadTasks.TryGetValue(node, out var current) && ReferenceEquals(current, task))
                _childLoadTasks.Remove(node);
        }));
        return task;
    }

    private async Task LoadTreeChildrenCoreAsync(NavigationTreeNode node)
    {
        var epoch = node.ChildrenLoadEpoch;

        if (IsCurrentExplorerPath(node) && Actions.ListingInProgress)
            return;

        if (IsCurrentExplorerPath(node))
        {
            ApplyTreeFolders(node, CurrentSubfolders().ToList());
            node.ChildrenLoaded = true;
            UpdateCanExpand(node);
            return;
        }

        var deviceId = node.OwnerDevice?.ID;
        if (string.IsNullOrEmpty(deviceId))
            return;

        node.ChildrenLoading = true;
        var path = node.DropTargetPath;
        var token = TreeListingToken(node);

        List<FileClassBase> folders;
        try
        {
            folders = await Task.Run(() => ListTreeSubfolders(deviceId, path, token), token);
        }
        catch (OperationCanceledException)
        {
            node.ChildrenLoading = false;
            return;
        }
        catch
        {
            node.ChildrenLoading = false;
            return;
        }

        PlatformServices.Dispatcher.Invoke(() =>
        {
            if (epoch != node.ChildrenLoadEpoch
                || token.IsCancellationRequested
                || !IsTreeNodeAttached(node))
            {
                node.ChildrenLoading = false;
                return;
            }

            ApplyTreeFolders(node, folders);
            node.ChildrenLoaded = true;
            node.ChildrenLoading = false;
            UpdateCanExpand(node);
        });
    }

    private void ApplyTreeFolders(NavigationTreeNode node, List<FileClassBase> folders)
    {
        var deviceId = node.OwnerDevice?.ID;
        var matching = folders
            .Select(folder => (File: folder, Path: TreeItemPath(folder, deviceId)))
            .Where(item => node.IsDirectChildPath(item.Path) || node.IsDirectChildPath(item.File.FullPath))
            .ToList();

        foreach (var item in matching)
            FindOrCreateChild(node, item.Path, item.File);

        foreach (var child in node.Children.ToList())
        {
            if (child.Drive is not null || child.IsTemp || child.IsInEditMode)
                continue;

            if (matching.Any(item => NavigationTreeNode.PathsEqual(item.Path, child.Path)))
                continue;

            child.Detach();
            node.Children.Remove(child);
        }
    }

    /// <summary>Folders show a chevron until expanding them finds no subfolders.</summary>
    private static void UpdateCanExpand(NavigationTreeNode node)
    {
        if (!node.AlwaysExpandable)
            node.CanExpand = node.Children.Count > 0;
    }

    public static List<FileClassBase> ListTreeSubfolders(string deviceId, string path, CancellationToken token)
    {
        List<FileStat> entries;
        var listingInsideArchive = ArchivePath.TryParse(path, out var archivePath, out var internalPath, deviceId);
        try
        {
            // Materialize here - the listing is lazy, so failures would otherwise escape this catch
            if (listingInsideArchive)
                entries = [.. ArchiveListing.ListEntries(deviceId, archivePath, internalPath, token)];
            else
                entries = [.. AdbService.ListDirectoryEntries(deviceId, path, token)];
        }
        catch (AdbService.ProcessFailedException)
        {
            return [];
        }

        var allowHidden = CoreData.Settings.ShowHiddenItems;
        var device = CoreData.Devices?.LogicalDeviceViewModels.FirstOrDefault(d => d.Matches(deviceId));
        var folders = new List<FileClassBase>();
        var unresolvedLinks = new List<FileStat>();
        foreach (var entry in entries)
        {
            if (!allowHidden && entry.FullName.StartsWith('.'))
                continue;

            if (entry.Type is AbstractFile.FileType.Folder)
            {
                var file = Actions.CreateFile(entry.FullName, entry.FullPath, AbstractFile.FileType.Folder, entry.IsLink);
                file.Device = device;
                if (PathHelper.IsHiddenRecycleItem(file))
                    continue;

                folders.Add(file);
                continue;
            }

            if (!listingInsideArchive
                && entry.Type is AbstractFile.FileType.File
                && !entry.IsLink
                && ArchiveFormats.IsNavigableArchive(entry.FullName, deviceId))
            {
                var archive = Actions.CreateFile(entry.FullName, entry.FullPath, AbstractFile.FileType.File);
                archive.Device = device;
                if (PathHelper.IsHiddenRecycleItem(archive))
                    continue;

                folders.Add(archive);
                continue;
            }

            if (entry.IsLink && entry.Type is AbstractFile.FileType.Unknown)
                unresolvedLinks.Add(entry);
        }

        if (listingInsideArchive || unresolvedLinks.Count == 0)
            return folders;

        List<(string Target, AbstractFile.FileType Type)> linkTypes;
        try
        {
            var linkPaths = unresolvedLinks.Select(link => link.FullPath).ToList();
            linkTypes = [.. AdbService.GetLinkType(deviceId, linkPaths, token)];
        }
        catch (AdbService.ProcessFailedException)
        {
            return folders;
        }

        for (var i = 0; i < unresolvedLinks.Count && i < linkTypes.Count; i++)
        {
            if (linkTypes[i].Type is not AbstractFile.FileType.Folder)
                continue;

            var entry = unresolvedLinks[i];
            var file = Actions.CreateFile(entry.FullName, entry.FullPath, AbstractFile.FileType.Folder, isLink: true);
            file.LinkTarget = linkTypes[i].Target;
            file.Device = device;

            if (PathHelper.IsHiddenRecycleItem(file))
                continue;

            folders.Add(file);
        }

        return folders;
    }

    private void InvalidateTreeChildrenLoaded()
    {
        _childLoadTasks.Clear();
        foreach (var node in TreeSource)
            InvalidateTreeChildrenLoaded(node);
    }

    private static void InvalidateTreeChildrenLoaded(NavigationTreeNode node)
    {
        if (node.Device is null
            && node.Drive?.Type is not AbstractDrive.DriveType.Package
            && node.Drive?.Type is not AbstractDrive.DriveType.Trash)
        {
            node.ChildrenLoaded = false;
            node.ChildrenLoading = false;
            node.ChildrenLoadEpoch++;
        }

        foreach (var child in node.Children)
            InvalidateTreeChildrenLoaded(child);
    }

    private void ReloadExpandedTreeFolders()
    {
        foreach (var node in TreeSource)
            ReloadExpandedTreeFolders(node);
    }

    private void ReloadExpandedTreeFolders(NavigationTreeNode node)
    {
        if (node.IsExpanded && node.Device is null)
            _ = LoadTreeChildrenAsync(node);

        foreach (var child in node.Children)
            ReloadExpandedTreeFolders(child);
    }

    /// <summary>
    /// Token for ADB listing of a tree node. The device token (<see cref="CoreData.GetDeviceToken"/>) is cancelled whenever the
    /// explorer's current device is cleared (including while no device is open, on every poll) — so
    /// listings for other devices, or any device while none is selected, must not use it.
    /// </summary>
    private static CancellationToken TreeListingToken(NavigationTreeNode node)
    {
        if (IsActiveDevice(node.OwnerDevice))
            return CoreData.GetDeviceToken();

        return CancellationToken.None;
    }

    /// <summary>A device folder just received items (drop / paste), so its tree node shows them when next expanded.</summary>
    public void OnFolderContentsChanged(string deviceId, string folder)
    {
        var node = FindNode(TreeSource, n => n.Device is null
                                          && n.Drive is null
                                          && n.OwnerDevice?.ID == deviceId
                                          && NavigationTreeNode.PathsEqual(n.DropTargetPath, folder));

        // The current folder follows its own listing
        if (node is null || IsCurrentExplorerPath(node))
            return;

        // Lazy again: its children are reloaded on the next expand, and an empty folder regains its chevron
        node.CanExpand = true;
        node.ChildrenLoaded = false;
        node.ChildrenLoadEpoch++;

        if (node.IsExpanded)
            _ = LoadTreeChildrenAsync(node);
    }
}

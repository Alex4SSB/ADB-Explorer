namespace ADB_Explorer.ViewModels;

/// <summary>The Windows app's parts of the Core navigation tree: icons, file items and file-operation watching.</summary>
public static class NavigationTreeIcons
{
    /// <summary>A device node's icon, for drawing its row elsewhere (a dragged device); XAML can't bind extension members.</summary>
    public static BitmapSource? DeviceRowIcon => NavigationTreeNode.DeviceIcon();

    extension(NavigationTreeNode)
    {
        public static BitmapSource? DriveIcon(DriveViewModel drive)
        {
            var trashEmpty = drive is VirtualDriveViewModel { ItemsCount: null or <= 0 };
            return FileIconProvider.GetDriveIcon(drive.Type, 16, trashEmpty);
        }

        public static BitmapSource? DeviceIcon() => FileIconProvider.GetPhoneIcon(16);

        public static BitmapSource? FolderIcon(string path, string? deviceId = null)
        {
            deviceId ??= Data.ActiveDevice?.ID;

            string name;
            if (ArchivePath.IsArchivePath(path, deviceId))
                name = ArchivePath.GetBreadcrumbLabel(path, deviceId);
            else
                name = FileHelper.GetFullName(path);

            AbstractFile.FileType type;
            if (ArchivePath.TryParse(path, out _, out var internalPath, deviceId)
                && string.IsNullOrEmpty(internalPath))
                type = AbstractFile.FileType.File;
            else
                type = AbstractFile.FileType.Folder;

            return new FileClass(name, path, type).Icon;
        }
    }

    extension(NavigationTreeNode node)
    {
        /// <summary>The node's file as the Windows app's <see cref="FileClass"/>, which the tree creates through <see cref="WpfNavigationTreeActions"/>.</summary>
        public FileClass? FileItem => node.File as FileClass;

        public BitmapSource? IconImage => node.Icon as BitmapSource;
    }

    /// <summary>Watches file ops, so a tree folder that just received items (drop / paste) shows them when next expanded.</summary>
    public static void SubscribeFileOps(this NavigationTreeViewModel tree, FileOperationQueue queue)
    {
        HashSet<FileOperation> watched = [];

        // Batch adds raise Reset, which carries no items - diff against the ops already watched
        void Watch()
        {
            watched.IntersectWith(queue.Operations);

            foreach (var op in queue.Operations.Where(watched.Add).ToList())
                op.WhenCompleted(() => App.SafeInvoke(() => OnCompleted(op)));
        }

        void OnCompleted(FileOperation op)
        {
            if (op.TargetPath is not { PathType: AbstractFile.FilePathType.Android })
                return;

            tree.OnFolderContentsChanged((op.TargetDevice ?? op.Device).ID, op.TargetFolderPath);
        }

        queue.Operations.CollectionChanged += (_, _) => App.SafeInvoke(Watch);
        Watch();
    }
}

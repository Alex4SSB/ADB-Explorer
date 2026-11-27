namespace ADB_Explorer.Models;

/// <summary>
/// A file or folder tree a transfer moves, with each item's progress.
/// Local items an OS shell describes are created by the app (e.g. the Windows app's <c>SyncFile.FromShell</c>).
/// </summary>
public class SyncFile : FilePath
{
    public ObservableList<FileOpProgressInfo> ProgressUpdates { get; set; } = [];

    public FileOpProgressInfo? LastUpdate => ProgressUpdates.LastOrDefault();

    public double? CurrentPercentage => LastUpdate is AdbSyncProgressInfo adbInfo ? adbInfo.CurrentFilePercentage : null;

    public long? BytesTransferred => LastUpdate is AdbSyncProgressInfo adbInfo ? adbInfo.CurrentFileBytesTransferred : null;

    public ObservableList<SyncFile> Children { get; set; } = [];

    public long? Size { get; set; }

    public double? UnixTime { get; set; }

    private readonly DateTime? _dateModified;

    /// <summary>The date the target gets, when the settings keep it.</summary>
    public DateTime? DateModified
    {
        get
        {
            if (!CoreData.Settings.KeepDateModified)
                return null;

            return SourceModified;
        }
    }

    /// <summary>Has no path on the file system (a zip member, a file on a phone over MTP, a FileContents stream).</summary>
    public bool IsVirtual { get; set; }

    /// <summary>Opens a virtual file's content; not set for files on the file system.</summary>
    public Func<Stream>? OpenContent { get; set; }

    /// <summary>When the source file was last modified, regardless of whether it's kept on the target.</summary>
    public DateTime? SourceModified => _dateModified ?? UnixTime.FromUnixTime();

    public Stream OpenRead()
        => OpenContent?.Invoke() ?? new FileStream(FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);

    // Virtual trees with no shell folder to list them from (FileContents), by root path, while they're being pushed
    private static readonly ConcurrentDictionary<string, SyncFile> _virtualRoots = new(StringComparer.OrdinalIgnoreCase);

    public static void RegisterVirtualRoot(SyncFile root) => _virtualRoots[root.FullPath] = root;

    public static void UnregisterVirtualRoot(SyncFile root) => _virtualRoots.TryRemove(root.FullPath, out _);

    public static SyncFile? FindVirtualRoot(string path) => _virtualRoots.GetValueOrDefault(path);

    public SyncFile(string androidPath, FileType fileType = FileType.File)
        : base(androidPath, fileType: fileType)
    {

    }

    /// <summary>A local item an OS shell described; <paramref name="platformItem"/> is the shell object it came from.</summary>
    public SyncFile((string FullPath, string FullName, bool IsFolder) local, object platformItem, long? size, DateTime? modified)
        : base(local, platformItem)
    {
        Size = size;
        _dateModified = modified;
    }

    /// <summary>A file or folder described by the shell (e.g. in a FileGroupDescriptor) with no path on disk.</summary>
    public SyncFile(string windowsPath, bool isDirectory, long? size, DateTime? modified, Func<Stream>? openContent)
        : base(windowsPath, fileType: isDirectory ? FileType.Folder : FileType.File)
    {
        PathType = FilePathType.Windows;
        IsVirtual = true;
        Size = isDirectory ? null : size;
        _dateModified = modified;
        OpenContent = openContent;
        ProgressUpdates = [new AdbSyncProgressInfo(windowsPath, null, null, null)];
    }

    public SyncFile(FileClassBase fileClass, IEnumerable<FolderTree>? tree = null)
        : base(fileClass.FullPath, fileClass.FullName, fileClass.Type)
    {
        ShellLsSize = fileClass.ShellLsSize is > 0 ? fileClass.ShellLsSize : null;
        Size = ShellLsSize ?? fileClass.Size;
        UnixTime = fileClass.ModifiedTime.ToUnixTime();

        if (tree is not null && IsDirectory)
            Children = [.. GetFolderTree(tree, FullPath)];
    }

    public SyncFile(SyncFile other)
        : this(new FileClassBase(other.FullName,
                                 other.FullPath,
                                 other.IsDirectory ? FileType.Folder : FileType.File,
                                 other.SpecialType.HasFlag(SpecialFileType.LinkOverlay),
                                 other.Size,
                                 other.DateModified))
    { }

    /// <summary>A local file or folder, with the whole tree under a folder.</summary>
    public static SyncFile FromLocal(string path)
    {
        var isFolder = Directory.Exists(path);
        var info = isFolder ? (System.IO.FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path);
        var name = info.Name;

        long? size = info is FileInfo file ? file.Length : null;
        SyncFile item = new((info.FullName, name, isFolder), info, size, info.LastWriteTime);

        if (!isFolder)
            return item;

        foreach (var child in ((DirectoryInfo)info).EnumerateFileSystemInfos())
        {
            // A link to a folder could loop back into the tree
            if (child.LinkTarget is not null && child is DirectoryInfo)
                continue;

            item.Children.Add(FromLocal(child.FullName));
        }

        return item;
    }

    static IEnumerable<SyncFile> GetFolderTree(IEnumerable<FolderTree> tree, string parent)
    {
        // empty folder
        if (!tree.Any())
            yield break;

        var groups = tree.GroupBy(f => PathHelper.DirectChildPath(parent, f.Name));

        foreach (var group in groups.Where(g => g.Key is not null))
        {
            var fullPath = group.Key!;

            // Nested content under this path (or an explicit dir marker) means a folder — not an empty file.
            var isFolder = group.Any(g => g.IsFolder)
                || group.Any(g => g.Name.Length > fullPath.Length);

            if (isFolder)
            {
                var children = GetFolderTree(
                    group.Where(g => !g.Name.Equals(fullPath, StringComparison.Ordinal)),
                    fullPath);

                yield return new(fullPath, FileType.Folder)
                {
                    Children = [.. children],
                    ProgressUpdates = [new AdbSyncProgressInfo(fullPath, null, null, null)]
                };
            }
            else
            {
                yield return new(fullPath, FileType.File)
                {
                    Size = group.First().Size,
                    UnixTime = group.First().Date,
                    ProgressUpdates = [new AdbSyncProgressInfo(fullPath, null, null, null)]
                };
            }
        }
    }

    public void AddUpdates(params FileOpProgressInfo[] newUpdates)
        => AddUpdates(newUpdates.Where(o => o is not null));

    /// <param name="currentPath">
    /// For a transfer that knows which file it's on: gives updates without a path that file's path.
    /// Without it, they are dropped.
    /// </param>
    public void AddUpdates(IEnumerable<FileOpProgressInfo> newUpdates, Func<string>? currentPath = null)
    {
        if (!newUpdates.Any())
            return;

        if (!IsDirectory || newUpdates.All(u => u.AndroidPath is not null && u.AndroidPath.Equals(FullPath)))
        {
            var last = ProgressUpdates.LastOrDefault();
            var first = newUpdates.First();

            // A fresh list skips the UI dispatcher; sync progress arrives per chunk, and waiting on the UI stalls transfers
            if (last?.GetType() == first.GetType() || (last is null && first is AdbSyncProgressInfo))
                ProgressUpdates = new(newUpdates);
            else
                ProgressUpdates.AddRange(newUpdates);

            return;
        }

        if (currentPath is not null)
        {
            foreach (var update in newUpdates)
            {
                if (string.IsNullOrEmpty(update.AndroidPath))
                    update.SetPath(currentPath());
            }
        }
        else
            newUpdates = newUpdates.Where(u => !string.IsNullOrEmpty(u.AndroidPath));

        var groups = newUpdates.GroupBy(update => DirectChildPath(update.AndroidPath));

        foreach (var group in groups.Where(g => g.Key is not null))
        {
            var key = group.Key!;
            var file = Children.FirstOrDefault(child => child.FullPath.Equals(key));

            if (file is null)
            {
                bool isDir = !key.Equals(group.First().AndroidPath) || key[^1] is '/' or '\\';
                file = new(key, isDir ? FileType.Folder : FileType.File)
                {
                    PathType = PathType
                };

                Children.Add(file);
                OnPropertyChanged(nameof(Children));
            }

            file.AddUpdates(group);
        }
    }

    public string? DirectChildPath(string fullPath)
        => PathHelper.DirectChildPath(FullPath, fullPath);

    public IEnumerable<SyncFile> AllChildren()
    {
        foreach (var child in Children)
        {
            yield return child;

            foreach (var grandChild in child.AllChildren())
            {
                yield return grandChild;
            }
        }
    }

    /// <summary>
    /// Recursively clears progress updates for this file and all children,
    /// and disposes the shell objects they came from to free unmanaged memory.
    /// </summary>
    public void ClearAll()
    {
        ProgressUpdates.Clear();
        (PlatformItem as IDisposable)?.Dispose();
        PlatformItem = null;

        foreach (var child in Children)
        {
            child.ClearAll();
        }

        Children.Clear();
    }
}

using Vanara.PInvoke;
using Vanara.Windows.Shell;
using static ADB_Explorer.Models.AbstractFile;
using static ADB_Explorer.Models.AdbExplorerConst;

namespace ADB_Explorer.Helpers;

public static class FileHelper
{
    public static FileClass ListerFileManipulator(FileClass item)
    {
        if (Data.CopyPaste.Files.Length > 0
            && Data.CopyPaste.IsClipboard
            && Data.DirList is not null
            && NavigationTreeNode.PathsEqual(Data.CopyPaste.ParentFolder, Data.DirList.CurrentPath)
            && Data.CopyPaste.ContainsPath(item.FullPath))
        {
            var listingDevice = Data.Files.Device ?? Data.ActiveDevice;
            if (Data.CopyPaste.IsFromDevice(listingDevice))
                item.CutState = Data.CopyPaste.PasteState;
        }

        if (Data.FileActions.IsRecycleBin)
        {
            var indexer = Data.RecycleIndex.FirstOrDefault(index => index.MatchesRecycleFile(item.FullName));
            if (indexer is not null)
            {
                item.TrashIndex = indexer;
                item.UpdateType();
            }
        }

        return item;
    }

    public static Predicate<object> HideFiles() => file =>
    {
        if (file is not FileClass fileClass)
            return false;

        if (fileClass.IsHidden)
            return false;

        return !IsHiddenRecycleItem(fileClass);
    };

    public static bool IsSearchLocation(string? path) =>
        !string.IsNullOrEmpty(path)
        && AdbLocation.LocationFromString(path) is Navigation.SpecialLocation.SearchMode;

    public static string GetSearchTransferParent(IEnumerable<FileClass> files)
    {
        var fileList = files as IList<FileClass> ?? [.. files];
        if (fileList.Count < 1)
            return Data.SearchOriginPath ?? "";

        if (!Data.FileActions.IsSearchMode || string.IsNullOrEmpty(Data.SearchOriginPath))
            return fileList[0].ParentPath;

        var deviceId = Data.ActiveDevice?.ID;
        var parent = GetLowestCommonParent(fileList.Select(f => f.FullPath), deviceId);

        return RelationFrom(Data.SearchOriginPath, parent) is RelationType.Self or RelationType.Descendant
            ? parent
            : Data.SearchOriginPath;
    }

    public static string GetSearchTransferName(FileClass file)
    {
        if (!Data.FileActions.IsSearchMode || string.IsNullOrEmpty(Data.SearchOriginPath))
            return file.FullName;

        var parent = Data.SearchTransferParent
            ?? GetSearchTransferParent(Data.SelectedFiles.Any() ? Data.SelectedFiles : [file]);

        return ExtractRelativePath(file.FullPath, parent);
    }

    /// <summary>
    /// Deepest directory path that contains every supplied path.
    /// </summary>
    public static string GetLowestCommonParent(IEnumerable<string> paths, string? deviceId = null)
    {
        var list = paths.Where(p => !string.IsNullOrEmpty(p)).ToList();
        if (list.Count < 1)
            return "";

        if (list.Count == 1)
            return GetParentPath(list[0], deviceId);

        return list.Skip(1).Aggregate(list[0], GetCommonPathPrefix);
    }

    private static string GetCommonPathPrefix(string path1, string path2)
    {
        var sep = GetSeparator(path1.Length > 0 ? path1 : path2);
        var common = PathSegments(path1, sep)
            .Zip(PathSegments(path2, sep))
            .TakeWhile(pair => pair.First == pair.Second)
            .Select(pair => pair.First)
            .ToList();

        if (common.Count == 0)
        {
            if (path1.Length >= 2 && path1[1] == ':')
                return path1[..Math.Min(3, path1.Length)].TrimEnd('\\');

            return "/";
        }

        if (common[0].Length >= 2 && common[0][1] == ':')
            return string.Join(sep, common);

        return sep + string.Join(sep, common);
    }

    private static IEnumerable<string> PathSegments(string path, char sep)
    {
        if (string.IsNullOrEmpty(path))
            yield break;

        if (sep == '\0')
        {
            yield return path;
            yield break;
        }

        foreach (var segment in path.Split(sep, StringSplitOptions.RemoveEmptyEntries))
            yield return segment;
    }

    public static Predicate<object> PkgFilter() => pkg =>
    {
        if (pkg is not Package)
            return false;

        return string.IsNullOrEmpty(Data.FileActions.ExplorerFilter)
            || MatchesSearchQuery(pkg.ToString(), Data.FileActions.ExplorerFilter);
    };

    public static bool IsHiddenRecycleItem(FilePath file) => PathHelper.IsHiddenRecycleItem(file);

    /// <summary>What the explorer filter hides; Core's <see cref="CoreData.IsHiddenByFilter"/>.</summary>
    public static bool IsHiddenByFilter(FilePath file)
        => !string.IsNullOrEmpty(Data.FileActions.ExplorerFilter)
        && Data.Settings.SearchBox is SearchBoxMode.CurrentFolder
        && !MatchesSearchQuery(file.ToString(), Data.FileActions.ExplorerFilter)
        && Data.ContentSearchMatches?.Contains(file.FullPath) is not true;

    public static bool ContainsWildcard(string query) => PathHelper.ContainsWildcard(query);

    /// <summary>Core's <see cref="SearchQuery.Matches"/>, case-sensitive as the search setting says.</summary>
    public static bool MatchesSearchQuery(string text, string query)
        => SearchQuery.Matches(text, query, Data.Settings.SearchCaseSensitive);

    public static void RenameFile(FileClass file, string newName, LogicalDeviceViewModel? device = null)
    {
        var newPath = ConcatPaths(file.ParentPath, newName);
        if (!Data.Settings.ShowExtensions)
            newPath += file.Extension;

        ShellFileOperation.Rename(file, newPath, device ?? Data.Active.Device ?? Data.ActiveDevice);
    }

    public static string DisplayName(FilePath file) => Data.Settings.ShowExtensions ? file?.FullName : file?.NoExtName;

    public static FileClass GetFromCell(DataGridCellInfo cell) => DataGridHelper.GetDataGridCell(cell).DataContext as FileClass;

    public static string ConcatPaths(FilePath path1, string path2) => 
        ConcatPaths(path1.FullPath, path2, path1.PathType is FilePathType.Android ? '/' : '\\');

    public static string ConcatPaths(ShellItem path1, string path2) =>
        ConcatPaths(path1.FileSystemPath, path2, '\\');
    public static string ConcatPaths(string path1, string path2, char separator = '/') => PathHelper.ConcatPaths(path1, path2, separator);

    public static string ExtractRelativePath(string fullPath, string parent, bool includeSelf = true, bool isSearchMode = false)
    {
        if (isSearchMode)
            includeSelf = false;

        if (fullPath == parent)
        {
            if (includeSelf)
            {
                return GetFullName(fullPath);
            }
            else
            {
                return isSearchMode 
                    ? ""
                    : $"{GetSeparator(fullPath)}";
            }
        }

        var index = fullPath.IndexOf(parent);
        
        var result = index < 0
            ? fullPath
            : fullPath[parent.Length..];

        result = result.TrimStart('/', '\\');

        return isSearchMode
            ? $"./{result.TrimEnd('/')}"
            : result;
    }
    public static string GetParentPath(string fullPath, string? deviceId = null) => PathHelper.GetParentPath(fullPath, deviceId);

    public static string GetShortFileName(string fullName, int length = -1)
    {
        if (string.IsNullOrEmpty(fullName))
            return fullName;

        var name = GetFullName(fullName);
        if (length < 0)
            return name;

        return name.Length > length ? name[..length] + "…" : name;
    }
    public static string GetFullName(string fullPath) => PathHelper.GetFullName(fullPath);

    public static char GetSeparator(string path) => PathHelper.GetSeparator(path);

    public static Index LastSeparatorIndex(string path) => PathHelper.LastSeparatorIndex(path);

    public static Index NextSeparatorIndex(string parentPath, string childPath) => PathHelper.NextSeparatorIndex(parentPath, childPath);

    public static Index IndexAdjust(int originalIndex) => PathHelper.IndexAdjust(originalIndex);

    public static string DirectChildPath(string parentPath, string childPath) => PathHelper.DirectChildPath(parentPath, childPath);

    public static long TotalSize(IEnumerable<FileClass> files)
    {
        if (files.Any(f => f.Type is not FileType.File || f.IsLink))
            return 0;

        return files.Select(f => f.Size.GetValueOrDefault(0)).Sum();
    }

    public static string GetExtension(string fullName) => PathHelper.GetExtension(fullName);

    /// <summary>
    /// When the extension is a Unicode icon (emoji, symbol, private-use), returns the glyph
    /// after the dot (e.g. <c>.📷</c> → <c>📷</c>).
    /// </summary>
    public static bool TryGetUnicodeIconExtension(string? fullName, out string icon)
    {
        icon = "";
        var ext = GetExtension(fullName ?? "");
        if (ext.Length < 2)
            return false;

        var remainder = ext.AsSpan(1);
        if (Rune.DecodeFromUtf16(remainder, out var rune, out _) != System.Buffers.OperationStatus.Done)
            return false;

        if (Array.IndexOf(UNICODE_ICONS, Rune.GetUnicodeCategory(rune)) < 0)
            return false;

        icon = ext[1..];
        return true;
    }

    public static string DuplicateFile(ObservableList<FileClass> fileList, string fullName, DragDropEffects cutType = DragDropEffects.None)
        => DuplicateFile(fileList.Select(f => f.FullName), fullName, cutType);

    public static string DuplicateFile(IEnumerable<string> fileList, string fullName, DragDropEffects cutType = DragDropEffects.None)
        => PathHelper.DuplicateFile(fileList, fullName, cutType is not DragDropEffects.None);

    public static string ExistingIndexes(IEnumerable<string> suffixes, string copySuffix = "")
        => PathHelper.ExistingIndexes(suffixes, copySuffix);

    /// <summary>Whether names a target doesn't allow get lookalikes there (the app setting), rather than being refused.</summary>
    public static bool SubstitutesIllegalNames => Data.Settings?.SubstituteIllegalNames is true;

    /// <summary>The name a device item gets in Windows: lookalikes for what Windows refuses, when names are substituted.</summary>
    public static string WindowsTargetName(string deviceName)
        => SubstitutesIllegalNames ? FileNameEncoding.ForWindows(deviceName) : deviceName;

    /// <summary>A device path relative to a pulled folder, as it lands in Windows: <see cref="WindowsTargetName"/> for each name.</summary>
    public static string WindowsTargetRelativePath(string relativeDevicePath)
        => SubstitutesIllegalNames ? FileNameEncoding.ForPath(relativeDevicePath, '/', FileNameEncoding.ForWindows) : relativeDevicePath;

    /// <summary>The name an item gets on a device target: on one with restricted naming, lookalikes for what it refuses, when names are substituted.</summary>
    public static string DeviceTargetName(string name, bool restrictedNaming)
        => restrictedNaming && SubstitutesIllegalNames ? FileNameEncoding.ForRestrictedNaming(name) : name;

    /// <summary>A relative device path as it lands on a device target: <see cref="DeviceTargetName"/> for each name.</summary>
    public static string DeviceTargetRelativePath(string relativePath, bool restrictedNaming)
        => restrictedNaming && SubstitutesIllegalNames ? FileNameEncoding.ForPath(relativePath, '/', FileNameEncoding.ForRestrictedNaming) : relativePath;

    /// <summary>An incoming name or path that steps up a folder (".."), so it could land outside where it's put.</summary>
    public static bool HasParentReference(string path) => path.Split('\\', '/').Any(segment => segment == "..");

    public static bool FileNameLegal(string fileName, RenameTarget target)
        => PathHelper.FileNameLegal(fileName, target);

    public static bool FileNameLegal(IEnumerable<FilePath> files, RenameTarget target)
        => PathHelper.FileNameLegal(files, target);

    public static bool FileNameLegal(IEnumerable<string> names, RenameTarget target)
        => PathHelper.FileNameLegal(names, target);

    public static string[] ApkExtensions => [.. APK_NAMES.Select(n => n[1..])];

    public static bool AllFilesAreApks(string[] items) =>
        items.AnyAll(i => AppBackupHelper.IsApkBackup(i)
            || (i.Contains('.') && ApkExtensions.Any(n => n == i.Split('.').Last().ToUpper())));

    /// <summary>
    /// Returns the relation of <paramref name="other"/> to <paramref name="self"/>.<br />
    /// Example: RelationFrom(File, File.Parent) = Ancestor</summary>
    /// <param name="self"></param>
    /// <param name="other"></param>
    /// <returns></returns>
    public static RelationType RelationFrom(string self, string other) => PathHelper.RelationFrom(self, other);

    /// <summary>The path is the recycle bin or one of its subfolders.</summary>
    public static bool IsInTrash(string path)
        => RelationFrom(path, AdbExplorerConst.RECYCLE_PATH) is RelationType.Self or RelationType.Ancestor;

    public static IEnumerable<FileClass> GetFilesFromTree(FolderTree[] tree) => tree.Select(t => new FileClass(t));

    public static FolderTree[] GetFolderTree(IEnumerable<string> paths, bool isFolder = true, CancellationToken cancellationToken = default, string? deviceId = null)
        => GetFolderTree(paths, out _, isFolder, cancellationToken, deviceId);

    /// <inheritdoc cref="FolderTrees.Get"/>
    public static FolderTree[] GetFolderTree(IEnumerable<string> paths, out int otherCount, bool isFolder = true, CancellationToken cancellationToken = default, string? deviceId = null, long? modifiedAfter = null, bool includeOther = false)
    {
        otherCount = 0;
        deviceId ??= Data.ActiveDevice?.ID;
        if (string.IsNullOrEmpty(deviceId))
            return [];

        return FolderTrees.Get(deviceId, paths, out otherCount, isFolder, cancellationToken, modifiedAfter, includeOther);
    }

    public static (long? Size, DateTime? ModifiedTime) GetShellSizeDate(ShellItem shellItem, bool isDirectory)
    {
        long? size = null;
        DateTime? modifiedTime = null;

        try
        {
            size = isDirectory ? null : shellItem.FileInfo.Length;
            modifiedTime = shellItem.FileInfo.LastWriteTime;
        }
        catch (Exception)
        {
            if (!isDirectory
                && shellItem.Properties.TryGetValue<ulong>(Ole32.PROPERTYKEY.System.Size, out var sz))
            {
                size = (long)sz;
            }

            if (shellItem.Properties.TryGetValue<System.Runtime.InteropServices.ComTypes.FILETIME>(Ole32.PROPERTYKEY.System.DateModified, out var modified))
            {
                modifiedTime = new NativeMethods.FILETIME(modified).DateTimeLocal;
            }
        }

        return (size, modifiedTime);
    }

    public static bool IsSupportedImageFile(FileClass file) => PathHelper.IsSupportedImageFile(file);

    public static bool IsPhotoDir() => PathHelper.IsPhotoDir(Data.DirList.FileList, ThumbnailService.HasDeviceThumbnailType);

    public static string? ResolveExecutableFromPath(string fileName) => PathHelper.ResolveExecutableFromPath(fileName);

    /// <summary>Decodes text bytes, honoring a byte order mark when present.</summary>
    public static string DecodeText(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    public static bool IsPreviewTextReadOnly(FileClass file, LogicalDeviceViewModel? device)
    {
        var deviceId = device?.ID ?? "";
        if (ArchiveHelper.IsMemberPreviewReadOnly(file.FullPath, deviceId))
            return true;

        return DriveHelper.GetRestrictions(file.FullPath, device).ReadOnly;
    }
}

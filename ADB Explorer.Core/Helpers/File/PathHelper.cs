namespace ADB_Explorer.Helpers;

/// <summary>Which naming rules a new name must follow.</summary>
public enum RenameTarget
{
    Unix,
    RestrictedNaming,
    Windows,
    WinRoot,
}

/// <summary>Path string helpers for device and local paths. The Windows app's <c>FileHelper</c> forwards to these.</summary>
public static class PathHelper
{
    private static readonly char[] WildcardChars = ['*', '?', '['];

    /// <summary>Whether <paramref name="query"/> contains an unescaped wildcard char (<c>* ? [</c>).</summary>
    public static bool ContainsWildcard(string query)
    {
        for (int i = 0; i < query.Length; i++)
        {
            if (query[i] == '\\')
                i++;
            else if (WildcardChars.Contains(query[i]))
                return true;
        }

        return false;
    }

    public static string ConcatPaths(string path1, string path2, char separator = '/')
    {
        string result = $"{path1.TrimEnd('/', '\\')}{separator}{path2.TrimStart('/', '\\')}";

        return result.Replace(separator is '/' ? '\\' : '/', separator);
    }

    public static string ExtractRelativePath(string fullPath, string parent, bool includeSelf = true, bool isSearchMode = false)
    {
        if (isSearchMode)
            includeSelf = false;

        if (fullPath == parent)
        {
            if (includeSelf)
                return GetFullName(fullPath);

            return isSearchMode ? "" : $"{GetSeparator(fullPath)}";
        }

        var index = fullPath.IndexOf(parent, StringComparison.Ordinal);
        
        var result = index < 0
            ? fullPath
            : fullPath[parent.Length..];

        result = result.TrimStart('/', '\\');

        return isSearchMode
            ? $"./{result.TrimEnd('/')}"
            : result;
    }

    /// <summary>
    /// Returns the relation of <paramref name="other"/> to <paramref name="self"/>.<br />
    /// Example: RelationFrom(File, File.Parent) = Ancestor
    /// </summary>
    public static AbstractFile.RelationType RelationFrom(string self, string other)
    {
        var separator = GetSeparator(self);

        if (other == self)
            return AbstractFile.RelationType.Self;

        if (other.StartsWith(self) && other[self.Length..(self.Length + 1)][0] == separator)
            return AbstractFile.RelationType.Descendant;

        if (self.StartsWith(other))
            return AbstractFile.RelationType.Ancestor;

        return AbstractFile.RelationType.Unrelated;
    }

    /// <summary>Whether there are paths, and each is directly in <paramref name="folder"/>.</summary>
    public static bool AreAllIn(IEnumerable<string> paths, string folder)
        => paths.AnyAll(path => NavigationTreeNode.PathsEqual(GetParentPath(path), folder));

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

    public static string GetParentPath(string fullPath, string? deviceId = null)
    {
        if (ArchivePath.IsArchivePath(fullPath, deviceId))
            return ArchivePath.GetParent(fullPath, deviceId);

        var index = LastSeparatorIndex(fullPath);
        if (index.Value == 0)
            index = 1;

        return fullPath[..index];
    }

    public static string GetFullName(string fullPath)
    {
        if (string.IsNullOrEmpty(fullPath))
            return fullPath;

        var separator = GetSeparator(fullPath);
        if (fullPath.IndexOf(separator) == fullPath.Length - 1)
            return fullPath;

        fullPath = fullPath.TrimEnd(separator);
        var index = LastSeparatorIndex(fullPath);

        return index.IsFromEnd
            ? fullPath
            : fullPath[(index.Value + 1)..];
    }

    public static char GetSeparator(string path)
    {
        if (path.Contains('/'))
            return '/';

        return path.Contains('\\')
            ? '\\'
            : '\0';
    }

    public static Index LastSeparatorIndex(string path)
        => IndexAdjust(path.LastIndexOf(GetSeparator(path)));

    public static Index NextSeparatorIndex(string parentPath, string childPath)
        => IndexAdjust(childPath.IndexOf(GetSeparator(childPath), parentPath.Length + 1));

    /// <summary>The path of the item directly under <paramref name="parentPath"/> that leads to <paramref name="childPath"/>, or null.</summary>
    public static string? DirectChildPath(string parentPath, string? childPath)
    {
        if (childPath is null || !childPath.Contains(parentPath) || childPath.Length - parentPath.Length < 2)
            return null;

        var index = NextSeparatorIndex(parentPath, childPath);

        return childPath[..index];
    }

    public static Index IndexAdjust(int originalIndex) => originalIndex switch
    {
        < 0 => ^0,
        _ => originalIndex,
    };

    /// <summary>
    /// Returns the extension (including the period ".").<br />
    /// Returns an empty string if file has no extension.
    /// </summary>
    public static string GetExtension(string fullName)
    {
        if (string.IsNullOrEmpty(fullName))
            return "";

        var lastDot = fullName.LastIndexOf('.');
        if (lastDot < 1)
            return "";

        var secondLast = fullName[..lastDot].LastIndexOf('.');

        if (secondLast > 0 && fullName[(secondLast + 1)..lastDot] == "tar")
            return fullName[secondLast..];

        return fullName[lastDot..];
    }

    /// <summary>An app backup made by this app (<see cref="AdbExplorerConst.APK_BACKUP_EXTENSION"/>).</summary>
    public static bool IsApkBackup(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        return GetExtension(path).Equals(AdbExplorerConst.APK_BACKUP_EXTENSION, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A regular file with a common photo extension, which can be copied as an image.</summary>
    public static bool IsSupportedImageFile(FileClassBase file) =>
        file.Type is AbstractFile.FileType.File
        && !file.IsLink
        && AdbExplorerConst.COMMON_PHOTO_EXT.Contains(file.Extension, StringComparer.InvariantCultureIgnoreCase);

    /// <summary>
    /// A folder listing that is mostly photos, where thumbnails are worth loading up front.
    /// <paramref name="hasThumbnail"/> is the app's own media check by extension, added to the common photo types.
    /// </summary>
    public static bool IsPhotoDir(IEnumerable<FileClassBase> files, Func<string, bool>? hasThumbnail = null)
    {
        var total = 0;
        var photos = 0;
        foreach (var file in files)
        {
            total++;
            if (AdbExplorerConst.COMMON_PHOTO_EXT.Contains(file.Extension, StringComparer.InvariantCultureIgnoreCase)
                || (file.Type is AbstractFile.FileType.File && hasThumbnail?.Invoke(file.Extension) is true))
                photos++;
        }

        return total > 0 && (float)photos / total > AdbExplorerConst.PHOTO_DIR_THRESHOLD;
    }

    /// <summary>Recycle-bin internals, and items the app hides through <see cref="CoreData.IsHiddenByFilter"/>.</summary>
    public static bool IsHiddenRecycleItem(FilePath file)
    {
        if (AdbExplorerConst.POSSIBLE_RECYCLE_PATHS.Contains(file.FullPath) || file.Extension == AdbExplorerConst.RECYCLE_INDEX_SUFFIX)
            return true;

        return CoreData.IsHiddenByFilter(file);
    }

    /// <summary>
    /// The name an item gets among the <paramref name="taken"/> ones, which it joins: its own, or "name - Copy", "name - Copy 2"…
    /// where it doesn't go over what has it.
    /// </summary>
    public static string PlacedName(string name, bool keepsBoth, HashSet<string> taken)
    {
        if (keepsBoth && taken.Contains(name))
            name = DuplicateFile(taken, name, asCopy: true);

        taken.Add(name);

        return name;
    }

    /// <summary>A name not taken in <paramref name="names"/>: <paramref name="fullName"/>, or with an index (and a copy suffix when <paramref name="asCopy"/>).</summary>
    public static string DuplicateFile(IEnumerable<string> names, string fullName, bool asCopy = false)
    {
        // Not a copy - new file
        var copySuffix = asCopy ? $" - {Strings.Resources.S_COPY_NAME_SUFFIX}" : "";
        var extension = GetExtension(fullName);
        var noExtName = fullName[..^extension.Length];

        // Has the exact same name before the suffix, optionally has the suffix which is optionally iterated, and has the exact same extension
        Regex re = new($"^{Regex.Escape(noExtName)}(?:{Regex.Escape(copySuffix)}(?: (?<iter>\\d+))?)?{Regex.Escape(extension)}$");

        var items = from i in names
                    let match = re.Match(i)
                    where match.Success
                    select match.Groups["iter"].Value;

        return $"{noExtName}{ExistingIndexes(items, copySuffix)}{extension}";
    }

    public static string ExistingIndexes(IEnumerable<string> suffixes, string copySuffix = "")
    {
        var indexes = (from i in suffixes
                       where int.TryParse(i, out _)
                       select int.Parse(i)).ToList();
        if (suffixes.Any(s => s == ""))
            indexes.Add(0);

        indexes.Sort();
        if (indexes.Count == 0 || indexes[0] != 0)
            return "";

        var result = "";
        for (int i = 0; i < indexes.Count; i++)
        {
            if (indexes[i] <= i)
                continue;

            result = $"{copySuffix} {i}";
            break;
        }
        if (result == "")
            result = $"{copySuffix} {indexes.Count}";

        return result;
    }

    private static readonly Func<string, bool> FileNamePredicateWindows = (name) =>
        !AdbExplorerConst.INVALID_WINDOWS_FILENAMES.Contains(name)
        && !name.Any(c => AdbExplorerConst.INVALID_NTFS_CHARS.Any(chr => chr == c))
        && name.Length > 0
        && name[^1] is not ' ' and not '.'
        && name[0] is not ' ';

    private static readonly Func<string, bool> FileNamePredicateWinRoot = (name) =>
        !AdbExplorerConst.INVALID_WINDOWS_ROOT_PATHS.Contains(name)
        && !AdbExplorerConst.INVALID_WINDOWS_FILENAMES.Contains(name)
        && !name.Any(c => AdbExplorerConst.INVALID_NTFS_CHARS.Any(chr => chr == c))
        && name.Length > 0
        && name[^1] is not ' ' and not '.'
        && name[0] is not ' ';

    private static readonly Func<string, bool> FileNamePredicateRestrictedNaming = (name) =>
        !name.Any(c => AdbExplorerConst.INVALID_NTFS_CHARS.Contains(c))
        && name.Length > 0
        && name is not "." and not "..";

    private static readonly Func<string, bool> FileNamePredicateUnix = (name) =>
        name.Length > 0
        && name is not "." and not ".."
        && !name.Contains('/');

    /// <summary>Whether every item is an app package or app backup, by its extension.</summary>
    public static bool AllFilesAreApks(IReadOnlyCollection<string> items)
        => items.AnyAll(i => IsApkBackup(i) || AdbExplorerConst.APK_NAMES.Any(ext => i.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));

    public static bool FileNameLegal(string fileName, RenameTarget target)
        => FileNameLegal([fileName], target);

    public static bool FileNameLegal(IEnumerable<FilePath> files, RenameTarget target)
        => FileNameLegal(files.Select(f => f.FullName), target);

    public static bool FileNameLegal(IEnumerable<string> names, RenameTarget target)
    {
        var predicate = target switch
        {
            RenameTarget.Unix => FileNamePredicateUnix,
            RenameTarget.RestrictedNaming => FileNamePredicateRestrictedNaming,
            RenameTarget.Windows => FileNamePredicateWindows,
            RenameTarget.WinRoot => FileNamePredicateWinRoot,
            _ => throw new NotSupportedException(),
        };

        return names.AnyAll(predicate);
    }

    /// <summary>
    /// Resolves an executable name (e.g. "adb") to its full path by searching the system PATH directories.
    /// On Windows, a name without an extension also tries each PATHEXT extension.
    /// </summary>
    /// <returns>The full path to the executable if found; otherwise, <see langword="null"/>.</returns>
    public static string? ResolveExecutableFromPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");

        // The process keeps the PATH it started with: add the saved one, so a PATH edited since (or by an installer) counts
        if (OperatingSystem.IsWindows())
        {
            pathEnv = string.Join(Path.PathSeparator,
                pathEnv,
                Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine),
                Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User));
        }

        if (string.IsNullOrEmpty(pathEnv))
            return null;

        // PATHEXT defines executable extensions to try (e.g. ".EXE;.CMD"); other systems use the name as is
        string[] extensions = [""];
        if (OperatingSystem.IsWindows() && !Path.HasExtension(fileName))
        {
            extensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE")
                .Split(';', StringSplitOptions.RemoveEmptyEntries);
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var ext in extensions)
            {
                var candidate = Path.Combine(dir, fileName + ext);
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
            }
        }

        return null;
    }
}

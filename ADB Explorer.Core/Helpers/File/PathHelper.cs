namespace ADB_Explorer.Helpers;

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

    /// <summary>
    /// Resolves an executable name (e.g. "adb") to its full path by searching the system PATH directories.
    /// On Windows, a name without an extension also tries each PATHEXT extension.
    /// </summary>
    /// <returns>The full path to the executable if found; otherwise, <see langword="null"/>.</returns>
    public static string? ResolveExecutableFromPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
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

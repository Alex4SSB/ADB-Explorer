using System.Globalization;
using static ADB_Explorer.Models.AbstractFile;
using static ADB_Explorer.Models.AdbExplorerConst;

namespace ADB_Explorer.Helpers;

/// <summary>Reads what's under device folders, for sizes, merges and transfers in both apps.</summary>
public static class FolderTrees
{
    private const string FOLDER_TREE_OTHER = "o";

    /// <summary>The folders and files under <paramref name="paths"/> at any depth, with their sizes and dates.</summary>
    /// <param name="otherCount">Entries left out: unstatable ones, and others (links, sockets, devices…) unless <paramref name="includeOther"/>.</param>
    /// <param name="modifiedAfter">Lists only files modified after this device Unix time - where the device's find supports it, else all of them.</param>
    /// <param name="includeOther">Keeps entries that are neither folders nor regular files, as size-0 files.</param>
    public static FolderTree[] Get(string deviceId, IEnumerable<string> paths, out int otherCount, bool isFolder = true, CancellationToken cancellationToken = default, long? modifiedAfter = null, bool includeOther = false)
    {
        otherCount = 0;

        // Without find -printf, a folder-by-folder sync listing beats a shell stat per file many times over
        if (!ShellCommands.FindExists(deviceId) || !ShellCommands.FindPrintf(deviceId))
            return GetViaListing(deviceId, paths, out otherCount, isFolder, cancellationToken, modifiedAfter, includeOther);

        var files = string.Join(" ", paths.Select(p => AdbService.EscapeAdbShellString(p)));
        var depth = isFolder ? "-mindepth 1" : "";
        var newerThan = modifiedAfter is { } after ? $"-newermt @{after}" : "";

        // get absolute paths, sizes and dates of all files, directries are marked with 'd', anything else with 'o'.
        // Toybox's -mindepth is a test in place, so the alternatives are grouped under it - or the root falls through to 'o'
        string[] args =
        [
            files,
            depth,
            """\(""",
            $"""\( -type d -printf '%p{ADB_FIELD_SEP}d{ADB_FIELD_SEP}d{ADB_FIELD_SEP}\n' \)""",
            "-o",
            $"""\( -type f {newerThan} -printf '%p{ADB_FIELD_SEP}%s{ADB_FIELD_SEP}{(CoreData.Settings.KeepDateModified ? "%T@" : "d")}{ADB_FIELD_SEP}\n' \)""",
            "-o",
            $"""-printf '%p{ADB_FIELD_SEP}{FOLDER_TREE_OTHER}{ADB_FIELD_SEP}{FOLDER_TREE_OTHER}{ADB_FIELD_SEP}\n'""",
            """\)""",
        ];

        var exitCode = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "find", out var stdout, out var stderr, cancellationToken, args);

        if (exitCode != 0 && string.IsNullOrWhiteSpace(stdout) && !cancellationToken.IsCancellationRequested)
        {
            // A find without -newermt (older toybox) fails outright - list everything instead
            if (modifiedAfter is not null)
                return Get(deviceId, paths, out otherCount, isFolder, cancellationToken, includeOther: includeOther);

            // So does one without -printf, when the connection probe hasn't run or was wrong
            return GetViaListing(deviceId, paths, out otherCount, isFolder, cancellationToken, null, includeOther);
        }

        var lines = stdout.Split(AdbService.LINE_SEPARATORS, StringSplitOptions.RemoveEmptyEntries);
        otherCount = CountUnstatableEntries(stdout + '\n' + stderr, paths);
        if (!includeOther)
            otherCount += lines.Count(line => line.Split(ADB_FIELD_SEP) is [_, FOLDER_TREE_OTHER, ..]);

        return [.. lines
            .Select(line => ParseFolderTreeLine(line, includeOther))
            .Where(line => line.HasValue)
            .Select(line => line!.Value)];
    }

    /// <summary>
    /// Whether a moved item can be deleted at its source: every file now in it is among the <paramref name="transferred"/> paths.
    /// Links, skipped files and those a listing missed keep the folder.
    /// </summary>
    public static bool IsAllTransferred(string deviceId, FilePath item, IReadOnlySet<string> transferred)
    {
        if (!item.IsDirectory)
            return true;

        IEnumerable<string> present;
        if (ShellCommands.FindExists(deviceId))
        {
            // Not a listing over sync: older adbds leave out links they may not stat, such as under /data/local/tmp
            var exitCode = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "find", out var stdout, out _, default,
                AdbService.EscapeAdbShellString(item.FullPath), "! -type d");

            if (exitCode != 0)
                return false;

            present = stdout.Split(AdbService.LINE_SEPARATORS, StringSplitOptions.RemoveEmptyEntries);
        }
        else
        {
            present = Get(deviceId, [item.FullPath], out var others).Where(entry => !entry.IsFolder).Select(entry => entry.Name);
            if (others > 0)
                return false;
        }

        return present.All(path => transferred.Contains(path.Replace("//", "/")));
    }

    /// <summary>Whether every file now at a path on this computer, or under it, is among the <paramref name="transferred"/> ones.</summary>
    public static bool IsAllTransferred(string localPath, IEnumerable<string> transferred)
    {
        var paths = transferred.ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (!Directory.Exists(localPath))
            return paths.Contains(localPath);

        try
        {
            EnumerationOptions all = new() { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };

            return Directory.EnumerateFiles(localPath, "*", all).All(paths.Contains);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The paths of a tree's files, as <see cref="IsAllTransferred(string, FilePath, IReadOnlySet{string})"/> takes them.</summary>
    public static IEnumerable<string> FilePaths(SyncFile tree)
        => tree.AllChildren().Where(file => !file.IsDirectory).Select(file => file.FullPath.Replace("//", "/"));

    /// <summary>Entries find listed but couldn't stat (e.g. denied by SELinux) - reported only as errors, which may arrive on either stream.</summary>
    private static int CountUnstatableEntries(string output, IEnumerable<string> roots)
        => output.Split(AdbService.LINE_SEPARATORS, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => AdbRegEx.RE_FIND_STAT_ERROR().Match(line))
            .Count(match => match.Success && !roots.Contains(match.Groups["Path"].Value));

    /// <summary><see cref="Get"/> from one listing per folder, with find's semantics.</summary>
    private static FolderTree[] GetViaListing(string deviceId, IEnumerable<string> paths, out int otherCount, bool isFolder, CancellationToken cancellationToken, long? modifiedAfter, bool includeOther)
    {
        List<FolderTree> results = [];
        var leftOut = 0;

        void Add(FileStat stat)
        {
            if (stat.Type is FileType.Folder)
            {
                results.Add(new(stat.FullPath, null, null));
            }
            else if (stat.Type is FileType.File && !stat.IsLink)
            {
                var date = stat.ModifiedTime.ToUnixTime();
                if (modifiedAfter is { } after && date <= after)
                    return;

                results.Add(new(stat.FullPath, stat.Size ?? 0, CoreData.Settings.KeepDateModified ? date : null));
            }
            else if (includeOther)
            {
                results.Add(new(stat.FullPath, 0, null));
            }
            else
            {
                leftOut++;
            }
        }

        foreach (var path in paths)
        {
            if (!isFolder)
            {
                // find lists a missing root only as an error, which isn't counted
                if (AdbService.TryGetFileStat(deviceId, path) is not { } root)
                    continue;

                Add(root);
                if (root.Type is not FileType.Folder)
                    continue;
            }

            foreach (var entry in AdbService.ListDirectoryRecursive(deviceId, path, cancellationToken, () => leftOut++))
                Add(entry);
        }

        otherCount = leftOut;

        return [.. results];
    }

    private static FolderTree? ParseFolderTreeLine(string line, bool includeOther)
    {
        var parts = line.Split(ADB_FIELD_SEP, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
            return null;

        if (parts[1] == FOLDER_TREE_OTHER)
        {
            if (!includeOther)
                return null;

            return new FolderTree(parts[0], 0, null);
        }

        long? size = null;
        if (parts[1] != "d")
        {
            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSize))
                return null;
            size = parsedSize;
        }

        double? date = null;
        if (parts[2] != "d")
        {
            if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDate))
                return null;
            date = parsedDate;
        }

        return new FolderTree(parts[0], size, date);
    }


    /// <summary>The folders and files under a folder inside an archive.</summary>
    public static FolderTree[] InArchive(string deviceId, string archivePath, string internalPath, CancellationToken cancellationToken = default)
    {
        internalPath = ArchivePath.NormalizeInternal(internalPath);
        var toc = ArchiveListing.GetOrFetchToc(deviceId, archivePath, cancellationToken);

        return FromArchiveEntries(internalPath, ArchivePath.Join(archivePath, internalPath), toc.Entries);
    }

    /// <summary>The folders and files under <paramref name="internalPath"/> of an archive, as paths under <paramref name="extractedRoot"/>.</summary>
    public static FolderTree[] FromArchiveEntries(
        string internalPath,
        string extractedRoot,
        IReadOnlyList<ArchiveEntry> entries)
    {
        internalPath = ArchivePath.NormalizeInternal(internalPath);
        var prefix = string.IsNullOrEmpty(internalPath) ? "" : internalPath + "/";
        var result = new Dictionary<string, FolderTree>(StringComparer.Ordinal);

        foreach (var entry in ArchiveExtraction.GetDescendantEntries(entries, internalPath))
        {
            string? relative;
            if (string.IsNullOrEmpty(prefix))
                relative = entry.Path;
            else if (entry.Path.StartsWith(prefix, StringComparison.Ordinal))
                relative = entry.Path[prefix.Length..];
            else
                relative = null;

            if (string.IsNullOrEmpty(relative))
                continue;

            var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var accumulated = "";
            for (var i = 0; i < segments.Length; i++)
            {
                accumulated = i == 0 ? segments[0] : accumulated + "/" + segments[i];
                var absolute = PathHelper.ConcatPaths(extractedRoot, accumulated);
                var isLast = i == segments.Length - 1;
                var isFolder = !isLast || entry.IsDirectory;

                if (isFolder)
                    result.TryAdd(absolute, new FolderTree(absolute, null, entry.Modified.ToUnixTime()));
                else
                    result[absolute] = new FolderTree(absolute, entry.Size, entry.Modified.ToUnixTime());
            }
        }

        return [.. result.Values];
    }
}

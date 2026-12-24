using Vanara.Windows.Shell;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Helpers;

/// <summary>
/// The Windows app's side of <see cref="MergeConflicts"/>: its open listing as a target, and dropping files already there.
/// </summary>
public static class FileMergeHelper
{
    public static MergeConflicts.DestEntry GetAndroidDestEntry(
        string targetPath,
        string name,
        IReadOnlyDictionary<string, FileStat>? listingByName = null)
    {
        if (listingByName is not null)
            return MergeConflicts.GetDeviceDestEntry(name, listingByName);

        if (targetPath == Data.CurrentPath)
        {
            var file = Data.DirList?.FileList?.FirstOrDefault(f =>
                f.FullName.Equals(name, StringComparison.OrdinalIgnoreCase)
                || f.FullName.Equals(name, StringComparison.Ordinal));

            if (file is null)
                return new(false, false, null, null);

            DateTime? mtimeUtc = file.ModifiedTime?.ToUniversalTime();
            return new(true, file.IsDirectory, file.IsDirectory ? null : file.Size, mtimeUtc);
        }

        return new(false, false, null, null);
    }

    /// <summary>
    /// Removes leaves from <paramref name="source"/> that already match files under
    /// <paramref name="windowsRoot"/> (the Windows path of the transfer root).
    /// Returns whether anything remains to transfer.
    /// </summary>
    public static bool FilterIdenticalPullTree(SyncFile source, string windowsRoot)
    {
        if (source is null || string.IsNullOrEmpty(windowsRoot))
            return source is not null;

        if (!source.IsDirectory)
        {
            return !IsIdenticalToWindowsFile(source, windowsRoot);
        }

        // No pre-built child tree — adb pull transfers the whole folder.
        if (source.Children.Count == 0)
            return true;

        return FilterPullChildren(source, source.FullPath, windowsRoot);
    }

    private static bool FilterPullChildren(SyncFile folder, string androidRoot, string windowsRoot)
    {
        var kept = new List<SyncFile>();
        foreach (var child in folder.Children.ToList())
        {
            if (child.IsDirectory)
            {
                if (FilterPullChildren(child, androidRoot, windowsRoot))
                    kept.Add(child);
            }
            else
            {
                var relative = FileHelper.WindowsTargetRelativePath(FileHelper.ExtractRelativePath(child.FullPath, androidRoot));
                var winPath = FileHelper.ConcatPaths(windowsRoot, relative, '\\');
                if (!IsIdenticalToWindowsFile(child, winPath))
                    kept.Add(child);
            }
        }

        folder.Children.Clear();
        folder.Children.AddRange(kept);
        return kept.Count > 0;
    }

    private static bool IsIdenticalToWindowsFile(SyncFile source, string windowsPath)
    {
        if (!File.Exists(windowsPath))
            return false;

        var info = new FileInfo(windowsPath);
        DateTime? srcUtc = source.UnixTime.FromUnixTime(asLocal: false)
            ?? source.DateModified?.ToUniversalTime();

        return MergeConflicts.AreIdenticalForMerge(source.Size, srcUtc, info.Length, info.LastWriteTimeUtc);
    }

    /// <summary>
    /// Removes leaves from a Windows push tree that already match Android files under
    /// <paramref name="androidRoot"/> (device path of the transfer root).
    /// </summary>
    public static bool FilterIdenticalPushTree(SyncFile source, string androidRoot, string deviceId)
    {
        if (source is null || string.IsNullOrEmpty(androidRoot))
            return source is not null;

        Dictionary<string, (long? Size, DateTime? MtimeUtc)> destIndex;
        try
        {
            var tree = FileHelper.GetFolderTree([androidRoot], isFolder: source.IsDirectory, CancellationToken.None, deviceId);
            destIndex = tree
                .Where(t => !t.IsFolder)
                .GroupBy(t => t.Name, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => (g.First().Size, g.First().Date.FromUnixTime(asLocal: false)),
                    StringComparer.Ordinal);
        }
        catch
        {
            destIndex = [];
        }

        // Also index by relative path from androidRoot for nested files.
        var byRelative = destIndex.ToDictionary(
            kv => FileHelper.ExtractRelativePath(kv.Key, androidRoot),
            kv => kv.Value,
            StringComparer.Ordinal);

        if (!source.IsDirectory)
        {
            return !IsIdenticalPushLeaf(source, source.FullName, byRelative, destIndex, androidRoot);
        }

        return FilterPushChildren(source, source.FullPath, byRelative, destIndex, androidRoot);
    }

    private static bool FilterPushChildren(
        SyncFile folder,
        string windowsRoot,
        Dictionary<string, (long? Size, DateTime? MtimeUtc)> byRelative,
        Dictionary<string, (long? Size, DateTime? MtimeUtc)> byAbsolute,
        string androidRoot)
    {
        var kept = new List<SyncFile>();
        foreach (var child in folder.Children.ToList())
        {
            if (child.IsDirectory)
            {
                if (FilterPushChildren(child, windowsRoot, byRelative, byAbsolute, androidRoot))
                    kept.Add(child);
            }
            else
            {
                var relative = FileHelper.ExtractRelativePath(child.FullPath, windowsRoot);
                if (!IsIdenticalPushLeaf(child, relative, byRelative, byAbsolute, androidRoot))
                    kept.Add(child);
            }
        }

        folder.Children.Clear();
        folder.Children.AddRange(kept);
        return kept.Count > 0;
    }

    private static bool IsIdenticalPushLeaf(
        SyncFile source,
        string relativeOrName,
        Dictionary<string, (long? Size, DateTime? MtimeUtc)> byRelative,
        Dictionary<string, (long? Size, DateTime? MtimeUtc)> byAbsolute,
        string androidRoot)
    {
        (long? Size, DateTime? MtimeUtc) dest;
        if (!byRelative.TryGetValue(relativeOrName, out dest))
        {
            var absolute = FileHelper.ConcatPaths(androidRoot, relativeOrName, '/');
            if (!byAbsolute.TryGetValue(absolute, out dest))
                return false;
        }

        DateTime? srcUtc = null;
        try
        {
            if (File.Exists(source.FullPath))
                srcUtc = new FileInfo(source.FullPath).LastWriteTimeUtc;
        }
        catch
        { }

        // Not DateModified, which is null when dates aren't kept on the target
        srcUtc ??= source.SourceModified?.ToUniversalTime();

        return MergeConflicts.AreIdenticalForMerge(source.Size, srcUtc, dest.Size, dest.MtimeUtc);
    }

    /// <summary>A source folder with no path on disk: a FileContents tree, or a shell folder (in a zip, on a phone over MTP).</summary>
    public static SyncFile? OpenVirtualFolder(string folderPath)
    {
        if (SyncFile.FindVirtualRoot(folderPath) is { } registered)
            return registered;

        try
        {
            using var item = ShellItem.Open(folderPath);
            if (item.IsFileSystem || !item.IsFolder)
                return null;

            return SyncFile.FromShell(item, includeContent: true);
        }
        catch
        {
            return null;
        }
    }
}

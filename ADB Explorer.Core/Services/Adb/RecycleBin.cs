namespace ADB_Explorer.Services;

/// <summary>
/// The app's recycle bin on the device: items are moved into <see cref="AdbExplorerConst.RECYCLE_PATH"/>
/// under a timestamp name, with a hidden index file beside each that records where it came from.
/// </summary>
public static class RecycleBin
{
    /// <summary>A unique name in the bin, as the Windows app makes them: the Unix time in braces.</summary>
    public static string NewRecycleName() => $"{{{DateTimeOffset.Now.ToUnixTimeMilliseconds()}}}";

    /// <summary>Every index entry in the bin, with re-recycled originals resolved; empty when there is no bin.</summary>
    public static IReadOnlyList<TrashIndexer> ReadIndex(string deviceId)
    {
        string[] indexPaths;
        try
        {
            indexPaths = IndexFiles(deviceId);
        }
        catch
        {
            return [];
        }

        if (indexPaths.Length == 0)
            return [];

        var exitCode = AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                               "cat",
                                                               out var stdout,
                                                               out _,
                                                               CancellationToken.None,
                                                               [.. indexPaths.Select(path => AdbService.EscapeAdbShellString(path))]);

        return exitCode == 0 ? TrashIndexer.ParseLines(stdout) : [];
    }

    /// <summary>The bin's index files.</summary>
    public static string[] IndexFiles(string deviceId)
        => AdbService.FindFilesInPath(deviceId, AdbExplorerConst.RECYCLE_PATH, includeNames: ["*" + AdbExplorerConst.RECYCLE_INDEX_SUFFIX]);

    /// <summary>Moves an item into the bin and writes its index entry.</summary>
    /// <returns>The entry, or null with the shell's error when the move failed.</returns>
    public static TrashIndexer? Recycle(string deviceId, string path, out string error)
    {
        DeviceFileCommands.MakeDirs(deviceId, [AdbExplorerConst.RECYCLE_PATH]).GetAwaiter().GetResult();

        var indexer = new TrashIndexer(NewRecycleName(), path, DateTime.Now);
        if (!DeviceFileCommands.Move(deviceId, path, PathHelper.ConcatPaths(AdbExplorerConst.RECYCLE_PATH, indexer.RecycleName), out error))
            return null;

        WriteIndex(deviceId, indexer);

        return indexer;
    }

    /// <summary>Appends the entry to its index file; printf, as the device's echo would interpret backslashes in the path.</summary>
    public static void WriteIndex(string deviceId, TrashIndexer indexer)
    {
        AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                "printf",
                                                out _,
                                                out _,
                                                CancellationToken.None,
                                                """'%s\n'""",
                                                AdbService.EscapeAdbShellString(indexer.ToString()),
                                                ">>",
                                                AdbService.EscapeAdbShellString(indexer.IndexerPath));
    }

    /// <summary>Items whose original path is taken: by an existing item, or by an earlier item restored to the same path.</summary>
    /// <returns>The conflicting items, and whether any is a folder (so the choice is merge, not replace).</returns>
    public static (IReadOnlyList<T> Conflicting, bool Merge) FindRestoreConflicts<T>(string deviceId, IReadOnlyList<T> items, Func<T, TrashIndexer> index, Func<T, bool> isFolder)
    {
        var existing = AdbService.PathsExist(deviceId, items.Select(item => index(item).OriginalPath).Distinct()).ToHashSet();
        HashSet<string> claimed = [];
        List<T> conflicting = [];

        foreach (var item in items)
        {
            var original = index(item).OriginalPath;
            if (existing.Contains(original) || !claimed.Add(original))
                conflicting.Add(item);
        }

        return (conflicting, conflicting.Any(isFolder));
    }

    /// <summary>Moves an item back where it was deleted from, recreating that folder, and drops its index entry.</summary>
    /// <remarks>A folder restored over an existing one is merged into it, its files replacing those with the same name.</remarks>
    public static bool Restore(string deviceId, TrashIndexer indexer, out string error)
    {
        var source = PathHelper.ConcatPaths(AdbExplorerConst.RECYCLE_PATH, PathHelper.GetFullName(indexer.RecycleName));
        if (AdbService.ExecuteDeviceAdbShellCommand(deviceId, RestoreScript(source, indexer.OriginalPath), out _, out error, CancellationToken.None) != 0)
            return false;

        DeviceFileCommands.Delete(deviceId, [indexer.IndexerPath], out _);

        return true;
    }

    /// <summary>
    /// The shell script that moves a recycled item to <paramref name="targetPath"/>, creating its folder.
    /// A folder over an existing one is merged into it, as mv would put it inside instead.
    /// </summary>
    public static string RestoreScript(string recycledPath, string targetPath)
    {
        var source = AdbService.EscapeAdbShellString(recycledPath);
        var target = AdbService.EscapeAdbShellString(targetPath);
        var move = $"if [ -d {source} ] && [ -d {target} ]; then cp -af {source}/. {target}/ && rm -rf {source}; else mv -f {source} {target}; fi";

        var parent = PathHelper.GetParentPath(targetPath);
        if (string.IsNullOrEmpty(parent))
            return move;

        return $"mkdir -p {AdbService.EscapeAdbShellString(parent)} && {move}";
    }

    /// <summary>Deletes items in the bin permanently, with their index entries.</summary>
    public static bool Delete(string deviceId, IEnumerable<string> paths, IEnumerable<TrashIndexer> indexers, out string error)
        => DeviceFileCommands.Delete(deviceId, [.. paths, .. indexers.Select(i => i.IndexerPath)], out error);

    /// <summary>How many items the bin holds: 0 when it's empty, -1 when the device has no bin folder.</summary>
    public static long Count(string deviceId)
    {
        var count = AdbService.CountRecycle(deviceId);
        if (count >= 1)
            return count;

        try
        {
            AdbService.TranslateDevicePath(deviceId, AdbExplorerConst.RECYCLE_PATH);
            return 0;
        }
        catch
        {
            return -1;
        }
    }
}

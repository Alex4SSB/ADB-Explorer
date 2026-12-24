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

    /// <summary>Moves an item into the bin with its index entry.</summary>
    /// <returns>The entry, or null with the shell's error when the move failed.</returns>
    public static TrashIndexer? Recycle(string deviceId, string path, out string error)
    {
        DeviceFileCommands.MakeDirs(deviceId, [AdbExplorerConst.RECYCLE_PATH]).GetAwaiter().GetResult();

        var indexer = new TrashIndexer(NewRecycleName(), path, DateTime.Now);
        var script = RecycleScript(indexer, MayHoldLinks(path, deviceId));

        return AdbService.ExecuteDeviceAdbShellCommand(deviceId, script, out _, out error, CancellationToken.None) == 0 ? indexer : null;
    }

    /// <summary>Whether a folder can have symbolic links in it; shared storage can't.</summary>
    public static bool MayHoldLinks(string path, string deviceId) => !DrivePaths.GetRestrictions(path, deviceId).NoSymbolicLinks;

    /// <summary>Goes over the links listed in the index file <c>$x</c>, as <c>$l</c> (path inside the folder) and <c>$t</c> (target).</summary>
    private static string ForEachLink(string command)
        => $$"""while IFS=$(printf '\037') read -r e l t; do if [ -n "$t" ]; then {{command}}; fi; done < "$x"; """;

    /// <summary>
    /// The shell script that writes an item's index entry and moves it into the bin. The bin can't hold symbolic links,
    /// so they're listed in the entry instead. A move that fails halfway is put back.
    /// </summary>
    /// <param name="mayHoldLinks">Look for links in the folder, see <see cref="MayHoldLinks"/>.</param>
    public static string RecycleScript(TrashIndexer indexer, bool mayHoldLinks)
    {
        var readlink = ShellCommands.TranslateCommand("readlink");
        var find = ShellCommands.TranslateCommand("find");
        var recycled = PathHelper.ConcatPaths(AdbExplorerConst.RECYCLE_PATH, indexer.RecycleName);

        // printf, as the device's echo would interpret backslashes in the path
        StringBuilder script = new($$"""
            printf '%s\n' "$i" > "$x" || exit 1;
            fail() { rm -f "$x"; echo "$s: Can't read link" >&2; exit 1; };
            if [ -L "$s" ]; then
            t=$({{readlink}} "$s"); [ -n "$t" ] || fail;
            printf '\037\037%s\n' "$t" >> "$x" && : > "$b" && rm -f "$s" && exit 0;
            rm -f "$b" "$x"; exit 1;
            fi;

            """);

        if (mayHoldLinks)
        {
            script.AppendLine($$"""
                if [ -d "$s" ]; then
                {{find}} "$s" -type l | while IFS= read -r l; do
                t=$({{readlink}} "$l"); [ -n "$t" ] || exit 1;
                printf '\037%s\037%s\n' "${l#"$s"/}" "$t";
                done >> "$x" || fail;
                fi;
                """);
            script.AppendLine(ForEachLink("""rm -f "$s/$l" """));
        }

        // What was already moved is only in the bin, and what wasn't is still whole at the source, so that one is kept
        script.AppendLine("""
            mv "$s" "$b" && exit 0;
            k=0;
            if [ -d "$b" ]; then mkdir -p "$s"; cp -an "$b/." "$s/" && rm -rf "$b" || k=1;
            elif [ -e "$s" ]; then rm -f "$b";
            else k=1; fi;
            """);

        if (mayHoldLinks)
            script.AppendLine(ForEachLink("""[ -L "$s/$l" ] || ln -s "$t" "$s/$l" """));

        script.Append("""[ $k = 1 ] || rm -f "$x"; exit 1""");

        return Script([("s", indexer.OriginalPath), ("b", recycled), ("x", indexer.IndexerPath), ("i", indexer.ToString())], script);
    }

    /// <summary>One line for adb: the variables' values, then the script, its quotes escaped for adb's own command line.</summary>
    internal static string Script((string Name, string Value)[] variables, StringBuilder script)
    {
        var values = string.Concat(variables.Select(v => $"{v.Name}={AdbService.EscapeAdbShellString(v.Value)}; "));

        return values + script.Replace("\r", "").Replace("\n", " ").Replace("\"", "\\\"");
    }

    /// <summary>The path is the recycle bin or one of its subfolders.</summary>
    public static bool IsInTrash(string path)
        => PathHelper.RelationFrom(path, AdbExplorerConst.RECYCLE_PATH) is AbstractFile.RelationType.Self or AbstractFile.RelationType.Ancestor;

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
        if (AdbService.ExecuteDeviceAdbShellCommand(deviceId, RestoreScript(source, indexer.OriginalPath, indexer), out _, out error, CancellationToken.None) != 0)
            return false;

        DeviceFileCommands.Delete(deviceId, [indexer.IndexerPath], out _);

        return true;
    }

    /// <summary>
    /// The shell script that moves a recycled item to <paramref name="targetPath"/>, creating its folder, and makes its links again.
    /// A folder over an existing one is merged into it, as mv would put it inside instead.
    /// </summary>
    public static string RestoreScript(string recycledPath, string targetPath, TrashIndexer? indexer = null)
    {
        List<(string, string)> variables = [("s", recycledPath), ("d", targetPath)];
        StringBuilder script = new();

        var parent = PathHelper.GetParentPath(targetPath);
        if (!string.IsNullOrEmpty(parent))
        {
            variables.Add(("p", parent));
            script.Append("""mkdir -p "$p" && """);
        }

        if (indexer is { IsLink: true })
        {
            variables.Add(("t", indexer.LinkTarget!));
            script.Append("""rm -f "$d" && ln -s "$t" "$d" && rm -f "$s" """);

            return Script([.. variables], script);
        }

        script.Append("""if [ -d "$s" ] && [ -d "$d" ]; then cp -af "$s/." "$d/" && rm -rf "$s"; else mv -f "$s" "$d"; fi""");
        if (indexer is { HasInnerLinks: true })
        {
            variables.Add(("x", indexer.IndexerPath));
            script.Append(" || exit 1; k=0; ");
            script.Append(ForEachLink("""rm -f "$d/$l"; ln -s "$t" "$d/$l" || k=1"""));
            script.Append("exit $k");
        }

        return Script([.. variables], script);
    }

    /// <summary>Moves an item out of the bin to <paramref name="targetPath"/>, rather than back where it was, and drops its index entry.</summary>
    public static bool MoveOut(string deviceId, string recycledPath, string targetPath, TrashIndexer indexer, out string error)
    {
        if (AdbService.ExecuteDeviceAdbShellCommand(deviceId, RestoreScript(recycledPath, targetPath, indexer), out _, out error, CancellationToken.None) != 0)
            return false;

        DeviceFileCommands.Delete(deviceId, [indexer.IndexerPath], out _);

        return true;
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

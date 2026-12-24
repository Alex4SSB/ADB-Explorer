using System.Globalization;

namespace ADB_Explorer.Services;

/// <summary>Direct file commands on a device's shell, without the operation queue.</summary>
public static class DeviceFileCommands
{
    public static bool Delete(string deviceId, IEnumerable<string> paths, out string stderr)
    {
        string[] args = ["-rf", .. paths.Select(path => AdbService.EscapeAdbShellString(path))];

        return AdbService.ExecuteDeviceAdbShellCommand(deviceId, "rm", out _, out stderr, CancellationToken.None, args) == 0;
    }

    /// <summary>Deletes what's at the paths where something of another kind goes: a file in a folder's place, or a folder in a file's.</summary>
    /// <param name="isFolder">Whether a folder goes to the path.</param>
    public static bool ClearOtherKinds(string deviceId, IEnumerable<string> paths, Func<string, bool> isFolder, out string stderr)
    {
        stderr = "";
        foreach (var chunk in paths.Distinct(StringComparer.Ordinal).Chunk(100))
        {
            var commands = chunk.Select(path =>
            {
                var escaped = AdbService.EscapeAdbShellString(path);

                return isFolder(path)
                    ? $"{{ [ -d {escaped} ] || rm -f {escaped}; }}"
                    : $"{{ [ ! -d {escaped} ] || rm -rf {escaped}; }}";
            });

            if (AdbService.ExecuteDeviceAdbShellCommand(deviceId, string.Join(" && ", commands), out _, out stderr, CancellationToken.None) != 0)
                return false;
        }

        return true;
    }

    /// <param name="recursive">Required for folders; the target must then not exist yet.</param>
    public static bool Copy(string deviceId, string sourcePath, string targetPath, bool recursive, out string stderr)
    {
        var flags = recursive ? "-pr" : "-p";

        return AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                       "cp",
                                                       out _,
                                                       out stderr,
                                                       CancellationToken.None,
                                                       flags,
                                                       AdbService.EscapeAdbShellString(sourcePath),
                                                       AdbService.EscapeAdbShellString(targetPath)) == 0;
    }

    /// <summary>Creates a symbolic link at <paramref name="targetPath"/> to <paramref name="sourcePath"/>, as the Windows app's Paste link.</summary>
    public static bool Link(string deviceId, string sourcePath, string targetPath, out string stderr)
    {
        return AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                       "ln",
                                                       out _,
                                                       out stderr,
                                                       CancellationToken.None,
                                                       "-s",
                                                       AdbService.EscapeAdbShellString(sourcePath),
                                                       AdbService.EscapeAdbShellString(targetPath)) == 0;
    }

    /// <summary>Sets the modified time of <paramref name="path"/>, as the Windows app's Update modified.</summary>
    public static bool SetModified(string deviceId, string path, DateTime date, out string stderr)
    {
        return AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                       "touch",
                                                       out _,
                                                       out stderr,
                                                       CancellationToken.None,
                                                       "-m",
                                                       "-t",
                                                       date.ToString("yyyyMMddHHmm.ss", CultureInfo.InvariantCulture),
                                                       AdbService.EscapeAdbShellString(path)) == 0;
    }

    /// <summary>Those of the paths, archive members included, that aren't there anymore; none when the device can't tell.</summary>
    public static HashSet<string> FindGone(string deviceId, IEnumerable<string> paths)
    {
        const string root = "/";
        HashSet<string> gone = new(StringComparer.Ordinal);
        List<string> files = [];
        List<(string Path, string Archive, string Member)> members = [];
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            if (ArchivePath.TryParse(path, out var archive, out var member, deviceId) && member.Length > 0)
                members.Add((path, archive, ArchivePath.NormalizeInternal(member)));
            else
                files.Add(path);
        }

        foreach (var chunk in files.Chunk(100))
        {
            var existing = AdbService.PathsExist(deviceId, [root, .. chunk]).ToHashSet(StringComparer.Ordinal);
            if (existing.Contains(root))
                gone.UnionWith(chunk.Where(path => !existing.Contains(path)));
        }

        foreach (var group in members.GroupBy(m => m.Archive))
        {
            try
            {
                var entries = ArchiveListing.GetOrFetchToc(deviceId, group.Key, CancellationToken.None).Entries
                    .Select(e => ArchivePath.NormalizeInternal(e.Path))
                    .ToHashSet(StringComparer.Ordinal);

                gone.UnionWith(group
                    .Where(m => !entries.Contains(m.Member) && !entries.Any(e => e.StartsWith(m.Member + "/", StringComparison.Ordinal)))
                    .Select(m => m.Path));
            }
            catch (Exception)
            {
                // An archive that can't be read tells nothing
            }
        }

        return gone;
    }

    public static bool Move(string deviceId, string sourcePath, string targetPath, out string stderr)
    {
        return AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                       "mv",
                                                       out _,
                                                       out stderr,
                                                       CancellationToken.None,
                                                       AdbService.EscapeAdbShellString(sourcePath),
                                                       AdbService.EscapeAdbShellString(targetPath)) == 0;
    }

    /// <summary>
    /// The shell script that copies or moves an item to <paramref name="targetPath"/>. A folder over an existing one is merged
    /// into it, as cp and mv would put it inside instead.
    /// </summary>
    /// <param name="replace">Something is at the target, and may be replaced when it isn't a folder to merge into.</param>
    /// <param name="skipped">Files in the folder, relative to it, that are left as they are on both sides.</param>
    /// <param name="isShared">Another folder may be merged into the same target at the same time.</param>
    public static string PlaceScript(string sourcePath, string targetPath, bool isMove, bool replace = false, IReadOnlyCollection<string>? skipped = null, bool isShared = false)
    {
        var hasSkipped = skipped is { Count: > 0 };
        List<(string, string)> variables = [("s", sourcePath), ("d", targetPath)];
        StringBuilder script = new("""m=0; if [ -d "$s" ] && [ ! -L "$s" ] && [ -d "$d" ]; then m=1; fi; """);

        // The same item under another path (/sdcard and /storage/emulated/0), or one inside what it would replace
        script.Append("""if [ -e "$d" ]; then case "$(realpath "$s")/" in "$(realpath "$d")/"*) echo "$s: same as $d" >&2; exit 1 ;; esac; fi; """);

        // A file goes over a file as it is; a folder and a file can't take each other's place
        if (replace)
            script.Append("""if [ $m = 0 ] && [ -e "$d" ] && { [ -d "$s" ] || [ -d "$d" ]; }; then rm -rf "$d" || exit 1; fi; """);

        // A new folder is made first and then filled, when not everything goes into it or something else does too
        if (hasSkipped || isShared)
            script.Append("""if [ $m = 0 ] && [ -d "$s" ] && [ ! -L "$s" ] && [ ! -e "$d" ]; then mkdir -p "$d" || exit 1; m=1; fi; """);

        // Recursive for folders only: a link to a file is copied as the file, but a recursive cp copies the link itself
        var place = """if [ -d "$s" ]; then cp -pr "$s" "$d"; else cp -p "$s" "$d"; fi""";
        if (isMove)
            place = """mv -f "$s" "$d" """;

        script.Append($"if [ $m = 0 ]; then {place}; ");

        // In a merged folder too, a folder and a file can't take each other's place
        const string clearFile = """if [ ! -d "$d/$f" ] && { [ -e "$d/$f" ] || [ -L "$d/$f" ]; }; then rm -f "$d/$f"; fi; """;
        const string clearFolder = """if [ -d "$d/$f" ]; then rm -rf "$d/$f"; fi; """;

        if (!hasSkipped && !(isShared && isMove))
        {
            var clear = isMove ? """ && rm -rf "$s" """ : "";
            script.Append($"""else cd "$s" || exit 1; find . -type d | while IFS= read -r f; do {clearFile}done; """);
            script.Append($"""find . ! -type d | while IFS= read -r f; do {clearFolder}done; cd /; """);
            script.Append($"""cp -af "$s/." "$d/"{clear}; fi""");

            return RecycleBin.Script([.. variables], script);
        }

        // File by file, past the skipped ones, whose names are between separators no name holds
        variables.Add(("u", $"{AdbExplorerConst.ADB_FIELD_SEP}"));
        variables.Add(("x", $"{AdbExplorerConst.ADB_FIELD_SEP}{string.Join(AdbExplorerConst.ADB_FIELD_SEP, skipped ?? [])}{AdbExplorerConst.ADB_FIELD_SEP}"));
        var placeFile = isMove ? "mv -f" : "cp -af";

        script.Append($"""else cd "$s" || exit 1; find . -type d | while IFS= read -r f; do {clearFile}mkdir -p "$d/$f"; done; """);
        script.Append("""find . ! -type d | { k=0; while IFS= read -r f; do case "$x" in *"$u${f#./}$u"*) ;; """);
        script.Append($"""*) {clearFolder}{placeFile} "$f" "$d/$f" || k=1 ;; esac; done; exit $k; """);
        script.Append("""}; k=$?; """);

        // The folders a move emptied go; those that still hold a skipped file stay
        if (isMove)
            script.Append("""find . -depth -type d | while IFS= read -r f; do rmdir "$f" 2>/dev/null; done; cd /; rmdir "$s" 2>/dev/null; """);

        script.Append("exit $k; fi");

        return RecycleBin.Script([.. variables], script);
    }

    /// <inheritdoc cref="PlaceScript"/>
    public static bool Place(string deviceId, string sourcePath, string targetPath, bool isMove, out string stderr, bool replace = false, IReadOnlyCollection<string>? skipped = null, bool isShared = false)
        => AdbService.ExecuteDeviceAdbShellCommand(deviceId, PlaceScript(sourcePath, targetPath, isMove, replace, skipped, isShared), out _, out stderr, CancellationToken.None) == 0;

    /// <summary>Creates the folders and any missing parents; throws with the shell's error.</summary>
    public static async Task MakeDirs(string deviceId, IEnumerable<string> paths)
    {
        var result = await AdbService.ExecuteVoidShellCommand(deviceId,
                                                              CancellationToken.None,
                                                              "mkdir",
                                                              ["-p", .. paths.Select(path => AdbService.EscapeAdbShellString(path))]);

        if (!string.IsNullOrEmpty(result))
            throw new Exception(result);
    }

    /// <summary>Creates an empty file; throws with the shell's error.</summary>
    public static async Task MakeFile(string deviceId, string path)
    {
        var result = await AdbService.ExecuteVoidShellCommand(deviceId,
                                                              CancellationToken.None,
                                                              "touch",
                                                              AdbService.EscapeAdbShellString(path));

        if (!string.IsNullOrEmpty(result))
            throw new Exception(result);
    }
}

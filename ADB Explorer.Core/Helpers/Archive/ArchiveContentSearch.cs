namespace ADB_Explorer.Helpers;

/// <summary>The File contents search inside an archive: its members are extracted to a staging folder and grepped there.</summary>
public static class ArchiveContentSearch
{
    /// <summary>Content-searches the files directly inside the archive folder at <paramref name="compositePath"/>
    /// (an <see cref="ArchivePath"/>); returns matched entries' composite full paths.</summary>
    public static HashSet<string> SearchFolder(string deviceId, string compositePath, string query, bool caseSensitive, CancellationToken cancellationToken)
    {
        if (!ArchivePath.TryParse(compositePath, out var archivePath, out var internalPath, deviceId))
            return [];

        var family = ArchiveFormats.GetFamily(archivePath);
        if (family is ArchiveFamily.None)
            return [];

        var toc = ArchiveListing.GetOrFetchToc(deviceId, archivePath, cancellationToken);
        var candidates = DirectChildFiles(toc.Entries, internalPath);
        if (candidates.Count == 0)
            return [];

        var matched = SearchMembers(deviceId, family, archivePath, toc.UsesDotSlashPrefix, candidates, query, caseSensitive, cancellationToken);

        return [.. matched.Select(m => ArchivePath.Join(archivePath, m))];
    }

    private static List<string> DirectChildFiles(IReadOnlyList<ArchiveEntry> entries, string internalPath)
    {
        var prefix = string.IsNullOrEmpty(internalPath) ? "" : internalPath + "/";
        List<string> result = [];

        foreach (var entry in entries)
        {
            if (entry.IsDirectory)
                continue;

            var path = entry.Path;
            if (!string.IsNullOrEmpty(prefix))
            {
                if (!path.StartsWith(prefix, StringComparison.Ordinal))
                    continue;

                path = path[prefix.Length..];
            }

            if (string.IsNullOrEmpty(path) || path.Contains('/'))
                continue;

            result.Add(entry.Path);
        }

        return result;
    }

    /// <summary>Extracts <paramref name="members"/> to a staging folder and greps them for <paramref name="query"/> (literal);
    /// returns the internal paths of members whose content matched.</summary>
    private static List<string> SearchMembers(string deviceId,
                                              ArchiveFamily family,
                                              string archivePath,
                                              bool usesDotSlashPrefix,
                                              IReadOnlyList<string> members,
                                              string query,
                                              bool caseSensitive,
                                              CancellationToken cancellationToken)
    {
        var stagingRoot = ArchiveStaging.CreateStagingRoot(deviceId, cancellationToken);
        var contentRoot = PathHelper.ConcatPaths(stagingRoot, "content");

        try
        {
            DeviceFileCommands.MakeDirs(deviceId, [contentRoot]).GetAwaiter().GetResult();

            if (family is ArchiveFamily.Zip)
                ArchiveStaging.ExtractZipMembersInto(deviceId, archivePath, contentRoot, members, cancellationToken, allowMissingMembers: true);
            else
                ExtractTarMembers(deviceId, archivePath, contentRoot, usesDotSlashPrefix, members, cancellationToken);

            var grep = ShellCommands.TranslateCommand("grep");
            string[] caseArg = caseSensitive ? [] : ["-i"];
            string[] grepArgs =
            [
                "-r", "-l", "-I", "-F",
                .. caseArg,
                "--", AdbService.EscapeAdbShellString(query),
                AdbService.EscapeAdbShellString(contentRoot),
                "2>/dev/null",
                // grep exits 1 when nothing matches, which isn't a failure here
                "|| true",
            ];

            var prefix = contentRoot.TrimEnd('/') + "/";
            List<string> matched = [];

            foreach (var line in AdbService.ExecuteDeviceAdbCommandAsync(deviceId, "shell", cancellationToken, [grep, .. grepArgs]))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var staged = line.Trim();
                if (staged.StartsWith(prefix, StringComparison.Ordinal))
                    matched.Add(ArchivePath.NormalizeInternal(staged[prefix.Length..]));
            }

            return matched;
        }
        finally
        {
            ArchiveStaging.CleanupStaging(deviceId, stagingRoot, CancellationToken.None);
        }
    }

    private static void ExtractTarMembers(string deviceId,
                                          string archivePath,
                                          string contentRoot,
                                          bool usesDotSlashPrefix,
                                          IReadOnlyList<string> members,
                                          CancellationToken cancellationToken)
    {
        // The archive stores its names as ./name, which tar matches only as written
        if (usesDotSlashPrefix)
            members = [.. members.Select(m => m.StartsWith("./", StringComparison.Ordinal) ? m : "./" + m)];

        var (command, args) = ArchiveExtraction.ExtractCommand(ArchiveFamily.Tar, archivePath, contentRoot, members, false);
        // Members that failed to extract just don't match; a cancelled command returns -1 instead of throwing
        AdbService.ExecuteDeviceAdbShellCommand(deviceId, command, out _, out _, cancellationToken, [.. args]);
        cancellationToken.ThrowIfCancellationRequested();
    }
}

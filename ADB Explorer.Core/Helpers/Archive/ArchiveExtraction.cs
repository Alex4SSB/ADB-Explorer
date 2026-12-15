namespace ADB_Explorer.Helpers;

/// <summary>Extracts archive members to a device folder, through a staging folder.</summary>
public static class ArchiveExtraction
{
    public static IEnumerable<ArchiveEntry> GetDescendantEntries(IReadOnlyList<ArchiveEntry> entries, string internalDirectory)
    {
        internalDirectory = ArchivePath.NormalizeInternal(internalDirectory);
        if (string.IsNullOrEmpty(internalDirectory))
            return entries;

        var prefix = internalDirectory + "/";

        return entries.Where(e => e.Path.StartsWith(prefix, StringComparison.Ordinal));
    }

    public static IReadOnlyList<string> GetMemberPathsToExtract(IReadOnlyList<ArchiveEntry> entries, string internalPath, bool isDirectory)
    {
        internalPath = ArchivePath.NormalizeInternal(internalPath);

        if (!isDirectory)
            return [internalPath];

        var members = new List<string>();
        if (entries.Any(e => e.Path.Equals(internalPath, StringComparison.Ordinal) && e.IsDirectory))
            members.Add(internalPath);

        members.AddRange(GetDescendantEntries(entries, internalPath).Select(e => e.IsDirectory ? e.Path + "/" : e.Path));

        // A folder with only implicit children has no entry of its own
        if (members.Count == 0)
            members.Add(internalPath + "/");

        return members;
    }

    /// <summary>
    /// Extracts one archive member so <paramref name="destinationPath"/> becomes that file or folder,
    /// replacing what's there (the caller has resolved conflicts).
    /// </summary>
    public static void ExtractSelection(
        string deviceId,
        string archivePath,
        string internalPath,
        bool isDirectory,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        internalPath = ArchivePath.NormalizeInternal(internalPath);
        if (string.IsNullOrEmpty(internalPath))
            throw new InvalidOperationException("Cannot extract the archive root as a selection.");

        var family = ArchiveFormats.GetFamily(archivePath);
        if (family is ArchiveFamily.None)
            throw new InvalidOperationException($"Unsupported archive: {archivePath}");

        var stagingRoot = ArchiveStaging.CreateStagingRoot(deviceId, cancellationToken);
        try
        {
            var contentRoot = PathHelper.ConcatPaths(stagingRoot, "content");
            var destParent = PathHelper.GetParentPath(destinationPath);
            DeviceFileCommands.MakeDirs(deviceId, [contentRoot, destParent]).GetAwaiter().GetResult();

            var toc = ArchiveListing.GetOrFetchToc(deviceId, archivePath, cancellationToken);
            var members = GetMemberPathsToExtract(toc.Entries, internalPath, isDirectory);
            if (family is ArchiveFamily.Tar && toc.UsesDotSlashPrefix)
                members = [.. members.Select(m => m.TrimEnd('/')).Select(m => m.StartsWith("./", StringComparison.Ordinal) ? m : "./" + m)];

            var (command, args) = ExtractCommand(family, archivePath, contentRoot, members, verbose: false);
            var exitCode = AdbService.ExecuteDeviceAdbShellCommand(deviceId, command, out var stdout, out var stderr, cancellationToken, [.. args]);
            if (exitCode != 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var detail = AdbService.ErrorOutput(stdout, stderr);
                throw new IOException(string.IsNullOrWhiteSpace(detail)
                    ? $"Failed to extract from {archivePath}"
                    : $"Failed to extract from {archivePath}: {detail.Trim()}");
            }

            var extractedPath = PathHelper.ConcatPaths(contentRoot, internalPath);
            ArchiveStaging.RemoveDeviceTree(deviceId, destinationPath);

            var moveResult = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "mv", out stdout, out stderr, cancellationToken,
                AdbService.EscapeAdbShellString(extractedPath), AdbService.EscapeAdbShellString(destinationPath));

            AdbService.ThrowIfFailed(moveResult, stdout, stderr);
        }
        finally
        {
            ArchiveStaging.CleanupStaging(deviceId, stagingRoot, CancellationToken.None);
        }
    }

    /// <summary>Extracts named tar members into <paramref name="destDir"/>, which is created if needed.</summary>
    /// <param name="onVerbose">Given each member tar extracts, for progress.</param>
    public static void ExtractTarMembers(
        string deviceId,
        string archivePath,
        string destDir,
        IReadOnlyList<string> members,
        CancellationToken cancellationToken = default,
        Action<string>? onVerbose = null)
    {
        if (members is null || members.Count == 0)
            throw new ArgumentException("At least one member is required.", nameof(members));

        DeviceFileCommands.MakeDirs(deviceId, [destDir]).GetAwaiter().GetResult();

        var (command, args) = ExtractCommand(ArchiveFamily.Tar, archivePath, destDir, members, onVerbose is not null);
        ArchiveEditing.RunTar(deviceId, command, args, cancellationToken, onVerbose);
    }

    /// <summary>The tar or unzip command and arguments that extract <paramref name="members"/> into <paramref name="contentRoot"/>.</summary>
    public static (string Command, List<string> Args) ExtractCommand(ArchiveFamily family, string archivePath, string contentRoot, IReadOnlyList<string> members, bool verbose)
    {
        if (family is ArchiveFamily.Zip)
            return (ShellCommands.TranslateCommand("unzip"), ArchiveStaging.ZipExtractArgs(archivePath, contentRoot, members, quiet: !verbose));

        // -o skips restoring uid/gid, which fails as "Operation not permitted" on rooted adb
        List<string> args =
        [
            verbose ? "-xvof" : "-xof",
            AdbService.EscapeAdbShellString(archivePath),
            "-C",
            AdbService.EscapeAdbShellString(contentRoot),
        ];
        args.AddRange(members.Select(m => AdbService.EscapeAdbShellString(m.TrimEnd('/'))));

        return (ShellCommands.TranslateCommand("tar"), args);
    }
}

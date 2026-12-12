namespace ADB_Explorer.Helpers;

/// <summary>Temporary folders on the device that archive members are extracted into, and zip extraction into them.</summary>
public static class ArchiveStaging
{
    public const string StagingFolderName = ".adb-explorer-extract";

    /// <summary>The staging folders made by this run and not cleaned up yet.</summary>
    public static ConcurrentDictionary<string, byte> ActiveRoots { get; } = new(StringComparer.Ordinal);

    public static string CreateStagingRoot(string deviceId, CancellationToken cancellationToken = default)
    {
        // mkdir -p on nested paths (via MakeDirs) creates this root; no need to mkdir here.
        var root = $"{AdbExplorerConst.TEMP_PATH}/{StagingFolderName}-{Guid.NewGuid():N}";
        ActiveRoots.TryAdd(root, 0);
        return root;
    }

    public static void CleanupStaging(string deviceId, string stagingRoot, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(stagingRoot)
            || !stagingRoot.StartsWith($"{AdbExplorerConst.TEMP_PATH}/{StagingFolderName}-", StringComparison.Ordinal))
            return;

        // Never cancel cleanup — a cancelled extract/pull token must not leave temp dirs behind.
        _ = cancellationToken;
#if DEBUG
        CoreData.MarkLoadStep($"CleanupStaging: {stagingRoot}");
#endif
        RemoveDeviceTree(deviceId, stagingRoot);
        ActiveRoots.TryRemove(stagingRoot, out _);
    }

    public static void RemoveDeviceTree(string deviceId, string path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        AdbService.ExecuteDeviceAdbShellCommand(
            deviceId,
            "rm",
            out _,
            out _,
            CancellationToken.None,
            "-rf",
            AdbService.EscapeAdbShellString(path));
    }

    /// <summary>
    /// Extracts named zip members into a new staging root's <c>content</c> folder, paths preserved.
    /// Caller must <see cref="CleanupStaging"/> the returned root.
    /// </summary>
    public static (string StagingRoot, string ContentRoot) ExtractZipMembersToStaging(
        string deviceId,
        string archivePath,
        IReadOnlyList<string> members,
        CancellationToken cancellationToken = default,
        bool allowMissingMembers = false)
    {
        if (ArchiveFormats.GetFamily(archivePath) is not ArchiveFamily.Zip)
            throw new InvalidOperationException($"Not a zip archive: {archivePath}");

        if (members is null || members.Count == 0)
            throw new ArgumentException("At least one member is required.", nameof(members));

#if DEBUG
        CoreData.MarkLoadStep(
            $"ExtractZipMembersToStaging start ({members.Count}): {string.Join(',', members)}");
        var sw = Stopwatch.StartNew();
#endif

        var stagingRoot = CreateStagingRoot(deviceId, cancellationToken);
        try
        {
            var contentRoot = PathHelper.ConcatPaths(stagingRoot, "content");
            DeviceFileCommands.MakeDirs(deviceId, [contentRoot]).GetAwaiter().GetResult();

            ExtractZipMembersInto(
                deviceId, archivePath, contentRoot, members, cancellationToken, allowMissingMembers);

#if DEBUG
            CoreData.MarkLoadStep(
                $"ExtractZipMembersToStaging done ({sw.ElapsedMilliseconds}ms)");
#endif
            return (stagingRoot, contentRoot);
        }
        catch
        {
#if DEBUG
            CoreData.MarkLoadStep(
                $"ExtractZipMembersToStaging failed ({sw.ElapsedMilliseconds}ms)");
#endif
            CleanupStaging(deviceId, stagingRoot, CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// Extracts named zip members into an existing content root (paths preserved).
    /// When <paramref name="allowMissingMembers"/> is true, a non-zero unzip exit is tolerated
    /// (Android/Info-ZIP still extract matches; absent names do not roll back prior files).
    /// </summary>
    public static void ExtractZipMembersInto(
        string deviceId,
        string archivePath,
        string contentRoot,
        IReadOnlyList<string> members,
        CancellationToken cancellationToken = default,
        bool allowMissingMembers = false)
    {
        if (ArchiveFormats.GetFamily(archivePath) is not ArchiveFamily.Zip)
            throw new InvalidOperationException($"Not a zip archive: {archivePath}");

        if (string.IsNullOrEmpty(contentRoot))
            throw new ArgumentException("Content root is required.", nameof(contentRoot));

        if (members is null || members.Count == 0)
            throw new ArgumentException("At least one member is required.", nameof(members));

#if DEBUG
        CoreData.MarkLoadStep(
            $"ExtractZipMembersInto ({members.Count}, allowMissing={allowMissingMembers}): {string.Join(',', members)}");
#endif

        var args = ZipExtractArgs(archivePath, contentRoot, members, quiet: true);
        var exitCode = AdbService.ExecuteDeviceAdbShellCommand(deviceId, ShellCommands.TranslateCommand("unzip"), out var stdout, out var stderr, cancellationToken, [.. args]);
        if (exitCode == 0)
            return;

        cancellationToken.ThrowIfCancellationRequested();
        if (allowMissingMembers)
        {
#if DEBUG
            CoreData.MarkLoadStep(
                $"ExtractZipMembersInto non-zero exit={exitCode} (tolerated); stderr={stderr}");
#endif
            return;
        }

        throw new IOException(AdbService.ErrorOutput(stdout, stderr));
    }

    /// <summary>unzip's arguments that extract <paramref name="members"/> into <paramref name="contentRoot"/>, overwriting.</summary>
    public static List<string> ZipExtractArgs(string archivePath, string contentRoot, IReadOnlyList<string> members, bool quiet)
    {
        List<string> args = ["-o"];
        if (quiet)
            args.Add("-q");

        args.Add(AdbService.EscapeAdbShellString(archivePath));
        args.Add("-d");
        args.Add(AdbService.EscapeAdbShellString(contentRoot));
        args.AddRange(members.Select(m => AdbService.EscapeAdbShellString(m)));

        return args;
    }
}

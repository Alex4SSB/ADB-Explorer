namespace ADB_Explorer.Helpers;

/// <summary>Creates tar archives on the device, and changes them by extracting, editing and repacking.</summary>
public static class ArchiveEditing
{
    /// <summary>One lock per device archive: two changes repacking it at once would lose one of them.</summary>
    private static readonly ConcurrentDictionary<(string DeviceId, string Archive), object> EditLocks = new();
    /// <summary>
    /// Explicit <c>tar -c</c> compression option (with a leading space) for <paramref name="fileName"/>,
    /// so a <c>tar</c> that doesn't know the suffix fails instead of writing a mislabeled archive.
    /// </summary>
    public static string TarCreateCompressionOption(string fileName) => ArchiveFormats.GetTarCompression(fileName) switch
    {
        TarCompression.Gzip => " -z",
        TarCompression.Bzip2 => " -j",
        TarCompression.Xz => " -J",
        // -Z is LZW compress in GNU/busybox tar; the long form is unambiguous
        TarCompression.Zstd => " --zstd",
        _ => "",
    };

    /// <summary>Whether the device can create a tar archive named <paramref name="fileName"/>.</summary>
    public static bool CanCreateTar(string fileName, string deviceId)
        => ShellCommands.CanCreateTar(deviceId, ArchiveFormats.GetTarCompression(fileName));

    /// <summary>Only tar is changed: it's extracted and repacked, so it needs both directions of its compression. No phone ships zip.</summary>
    public static bool CanModify(string fileName, string deviceId)
        => ArchiveFormats.GetFamily(fileName) is ArchiveFamily.Tar
        && ShellCommands.CanReadTar(deviceId, ArchiveFormats.GetTarCompression(fileName))
        && CanCreateTar(fileName, deviceId);

    /// <summary>Whether items can be pasted, created, renamed or deleted at a path inside an archive: tar only.</summary>
    public static bool CanEditInside(string path, string deviceId)
    {
        if (!ArchivePath.TryParse(path, out var archivePath, out _, deviceId))
            return false;

        return ArchiveFormats.GetFamily(archivePath) is ArchiveFamily.Tar && CanModify(PathHelper.GetFullName(archivePath), deviceId);
    }

    /// <summary>
    /// The <c>sh -c</c> script that creates a tar archive from <paramref name="sourceFullPaths"/>, which share one folder,
    /// or an empty archive when there are none. Compression follows the archive's extension.
    /// </summary>
    public static string BuildCreateTarArchiveScript(string archivePath, IReadOnlyList<string> sourceFullPaths, bool verbose = false)
    {
        var tar = ShellCommands.TranslateCommand("tar");
        var archiveEsc = AdbService.EscapeAdbShellString(archivePath);
        var verboseFlag = verbose ? " -v" : "";
        var compression = TarCreateCompressionOption(archivePath);

        if (sourceFullPaths.Count == 0)
            return $"{tar} -cf {archiveEsc}{compression}{verboseFlag} -T /dev/null";

        var parent = PathHelper.GetParentPath(sourceFullPaths[0]);
        if (sourceFullPaths.Any(p => !string.Equals(PathHelper.GetParentPath(p), parent, StringComparison.Ordinal)))
            throw new InvalidOperationException("All items to compress must be in the same folder.");

        var parentEsc = AdbService.EscapeAdbShellString(parent);
        var printfArgs = string.Join(" ", sourceFullPaths.Select(p => AdbService.EscapeAdbShellString(PathHelper.GetFullName(p))));

        // Named members via -T keep spaces and avoid "./name" members
        return $"cd {parentEsc} && printf '%s\\n' {printfArgs} | {tar} -cf {archiveEsc}{compression}{verboseFlag} -T -";
    }

    /// <summary>The script that packs everything in <paramref name="contentRoot"/> into <paramref name="tempArchive"/>.</summary>
    public static string BuildRepackScript(string contentRoot, string tempArchive, string archivePath, bool verbose)
    {
        var tar = ShellCommands.TranslateCommand("tar");
        var verboseFlag = verbose ? " -v" : "";

        // Top-level names via -T (not ".") store "path", not "./path", which toybox can't extract by name
        return $"cd {AdbService.EscapeAdbShellString(contentRoot)} && ls -A1 | {tar} -cf {AdbService.EscapeAdbShellString(tempArchive)}{TarCreateCompressionOption(archivePath)}{verboseFlag} -T -";
    }

    /// <summary>Creates a tar archive; a failed one is removed.</summary>
    public static void CreateTarArchive(string deviceId, string archivePath, IReadOnlyList<string> sourceFullPaths, CancellationToken cancellationToken = default)
        => RunCreateScript(deviceId, archivePath, BuildCreateTarArchiveScript(archivePath, sourceFullPaths), cancellationToken);

    private static void RunCreateScript(string deviceId, string archivePath, string script, CancellationToken cancellationToken)
    {
        if (!ShellCommands.TarExists(deviceId))
            throw new InvalidOperationException("tar is not available on this device.");

        var exit = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "sh", out var stdout, out var stderr, cancellationToken, "-c", AdbService.EscapeAdbShellString(script));
        if (exit == 0)
            return;

        cancellationToken.ThrowIfCancellationRequested();
        ArchiveStaging.RemoveDeviceTree(deviceId, archivePath);

        throw new IOException(AdbService.ErrorOutput(stdout, stderr));
    }

    /// <summary>Extracts the whole tar into a staging folder, lets <paramref name="edit"/> change it, then repacks it in place.</summary>
    public static void EditTar(string deviceId, string archivePath, Action<string> edit, CancellationToken cancellationToken = default)
    {
        if (ArchiveFormats.GetFamily(archivePath) is not ArchiveFamily.Tar || !CanModify(PathHelper.GetFullName(archivePath), deviceId))
            throw new InvalidOperationException($"Archive is read-only: {archivePath}");

        lock (EditLocks.GetOrAdd((deviceId, archivePath), _ => new()))
            EditTarLocked(deviceId, archivePath, edit, cancellationToken);
    }

    private static void EditTarLocked(string deviceId, string archivePath, Action<string> edit, CancellationToken cancellationToken)
    {
        var stagingRoot = ArchiveStaging.CreateStagingRoot(deviceId, cancellationToken);
        try
        {
            var contentRoot = PathHelper.ConcatPaths(stagingRoot, "content");
            DeviceFileCommands.MakeDirs(deviceId, [contentRoot]).GetAwaiter().GetResult();

            var (command, args) = ArchiveExtraction.ExtractCommand(ArchiveFamily.Tar, archivePath, contentRoot, [], verbose: false);
            var exit = AdbService.ExecuteDeviceAdbShellCommand(deviceId, command, out var stdout, out var stderr, cancellationToken, [.. args]);
            AdbService.ThrowIfFailed(exit, stdout, stderr, cancellationToken);

            edit(contentRoot);

            var extension = PathHelper.GetExtension(PathHelper.GetFullName(archivePath));
            var tempArchive = PathHelper.ConcatPaths(stagingRoot, $"repack-{Guid.NewGuid():N}{extension}");
            RunCreateScript(deviceId, tempArchive, BuildRepackScript(contentRoot, tempArchive, archivePath, verbose: false), cancellationToken);

            exit = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "mv", out stdout, out stderr, cancellationToken, "-f",
                AdbService.EscapeAdbShellString(tempArchive), AdbService.EscapeAdbShellString(archivePath));
            AdbService.ThrowIfFailed(exit, stdout, stderr, cancellationToken);
        }
        finally
        {
            ArchiveListing.InvalidateToc(archivePath);
            ArchiveStaging.CleanupStaging(deviceId, stagingRoot, CancellationToken.None);
        }
    }

    public static void DeleteTarMembers(string deviceId, string archivePath, IEnumerable<string> internalPaths, CancellationToken cancellationToken = default)
    {
        List<string> members = [.. internalPaths.Select(ArchivePath.NormalizeInternal).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal)];
        if (members.Count == 0)
            throw new InvalidOperationException("No archive members to delete.");

        EditTar(deviceId, archivePath, root =>
        {
            var targets = members.Select(m => AdbService.EscapeAdbShellString(PathHelper.ConcatPaths(root, m)));
            var exit = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "rm", out var stdout, out var stderr, cancellationToken, ["-rf", .. targets]);
            AdbService.ThrowIfFailed(exit, stdout, stderr, cancellationToken);
        }, cancellationToken);
    }

    public static void RenameTarMember(string deviceId, string archivePath, string oldInternalPath, string newInternalPath, CancellationToken cancellationToken = default)
    {
        oldInternalPath = ArchivePath.NormalizeInternal(oldInternalPath);
        newInternalPath = ArchivePath.NormalizeInternal(newInternalPath);
        if (oldInternalPath.Length == 0 || newInternalPath.Length == 0)
            throw new InvalidOperationException("Cannot rename the archive root.");

        if (oldInternalPath == newInternalPath)
            return;

        EditTar(deviceId, archivePath, root =>
        {
            var exit = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "mv", out var stdout, out var stderr, cancellationToken,
                AdbService.EscapeAdbShellString(PathHelper.ConcatPaths(root, oldInternalPath)),
                AdbService.EscapeAdbShellString(PathHelper.ConcatPaths(root, newInternalPath)));
            AdbService.ThrowIfFailed(exit, stdout, stderr, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Creates an empty file or folder inside a tar archive.</summary>
    public static void CreateTarMember(string deviceId, string archivePath, string internalPath, bool isDirectory, CancellationToken cancellationToken = default)
    {
        internalPath = ArchivePath.NormalizeInternal(internalPath);
        if (internalPath.Length == 0)
            throw new InvalidOperationException("Cannot create the archive root.");

        EditTar(deviceId, archivePath, root =>
        {
            var target = PathHelper.ConcatPaths(root, internalPath);
            if (isDirectory)
                DeviceFileCommands.MakeDirs(deviceId, [target]).GetAwaiter().GetResult();
            else
                DeviceFileCommands.MakeFile(deviceId, target).GetAwaiter().GetResult();
        }, cancellationToken);
    }

    /// <summary>
    /// Adds items inside a tar archive: <paramref name="populate"/> copies them into the given folder
    /// of the extracted tree (<paramref name="internalDestDir"/>, created first).
    /// </summary>
    public static void AddTarMembers(string deviceId, string archivePath, string internalDestDir, Action<string> populate, CancellationToken cancellationToken = default)
    {
        internalDestDir = ArchivePath.NormalizeInternal(internalDestDir);

        EditTar(deviceId, archivePath, root =>
        {
            var dest = internalDestDir.Length == 0 ? root : PathHelper.ConcatPaths(root, internalDestDir);
            DeviceFileCommands.MakeDirs(deviceId, [dest]).GetAwaiter().GetResult();

            populate(dest);
        }, cancellationToken);
    }
}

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

    /// <summary>Whether <paramref name="path"/> is an archive file, not an item inside one, that can take a paste or push at its root.</summary>
    public static bool CanEditFile(string path, string deviceId)
        => !string.IsNullOrEmpty(path)
        && !ArchivePath.IsArchivePath(path, deviceId)
        && ArchivePath.IsBrowsableArchiveFile(path, deviceId)
        && CanEditInside(ArchivePath.Join(path, ""), deviceId);

    /// <summary>Whether the item takes a paste, drop or push: a folder, or an archive that can be changed.</summary>
    public static bool IsPasteTarget(FileClassBase item, string deviceId)
        => item.IsDirectory || CanEditFile(item.IsLink ? item.LinkTarget : item.FullPath, deviceId);

    /// <summary>The archive's root for the path of an archive that can be changed, else the path as it is.</summary>
    public static string ResolvePasteTarget(string path, string deviceId)
        => CanEditFile(path, deviceId) ? ArchivePath.Join(path, "") : path;

    /// <summary>Whether the path is outside an archive, or inside one that can be changed.</summary>
    public static bool IsModificationAllowedAt(string path, string deviceId)
        => !ArchivePath.IsArchivePath(path, deviceId)
        || CanModify(PathHelper.GetFullName(ArchivePath.GetArchivePath(path, deviceId)), deviceId);

    /// <summary>
    /// An empty archive holds only the folder it's made in, without its contents: toybox refuses one with no members,
    /// and can't read one made elsewhere.
    /// </summary>
    private const string EMPTY_TAR_MEMBERS = " --no-recursion .";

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
            return $"cd {AdbService.EscapeAdbShellString(PathHelper.GetParentPath(archivePath))} && {tar} -cf {archiveEsc}{compression}{EMPTY_TAR_MEMBERS}";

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

        var create = $"{tar} -cf {AdbService.EscapeAdbShellString(tempArchive)}{TarCreateCompressionOption(archivePath)}";

        // Top-level names via -T (not ".") store "path", not "./path", which toybox can't extract by name
        return $"cd {AdbService.EscapeAdbShellString(contentRoot)} && if [ -n \"$(ls -A)\" ]; then ls -A1 | {create}{verboseFlag} -T -; else {create}{EMPTY_TAR_MEMBERS}; fi";
    }

    /// <summary>Creates a tar archive; a failed one is removed.</summary>
    public static void CreateTarArchive(string deviceId, string archivePath, IReadOnlyList<string> sourceFullPaths, CancellationToken cancellationToken = default)
        => RunCreateScript(deviceId, archivePath, BuildCreateTarArchiveScript(archivePath, sourceFullPaths), cancellationToken);

    /// <param name="onVerbose">Given each member tar packs, for progress; null runs tar quietly.</param>
    internal static void RunCreateScript(string deviceId, string archivePath, string script, CancellationToken cancellationToken, Action<string>? onVerbose = null)
    {
        if (!ShellCommands.TarExists(deviceId))
            throw new InvalidOperationException("tar is not available on this device.");

        var sh = onVerbose is null ? "sh" : ShellCommands.TranslateCommand("sh");
        try
        {
            RunTar(deviceId, sh, ["-c", AdbService.EscapeAdbShellString(script)], cancellationToken, onVerbose);
        }
        catch
        {
            ArchiveStaging.RemoveDeviceTree(deviceId, archivePath);
            throw;
        }
    }

    /// <summary>Runs a tar command; with <paramref name="onVerbose"/>, streams its member lines there as they come.</summary>
    /// <exception cref="IOException">tar failed; the message is its error.</exception>
    internal static void RunTar(string deviceId, string command, IReadOnlyList<string> args, CancellationToken cancellationToken, Action<string>? onVerbose)
    {
        if (onVerbose is null)
        {
            var exit = AdbService.ExecuteDeviceAdbShellCommand(deviceId, command, out var stdout, out var stderr, cancellationToken, [.. args]);
            if (exit == 0)
                return;

            cancellationToken.ThrowIfCancellationRequested();

            throw new IOException(AdbService.ErrorOutput(stdout, stderr));
        }

        var lastError = "";
        try
        {
            foreach (var line in AdbService.ExecuteDeviceAdbCommandAsync(deviceId, "shell", cancellationToken, [command, .. args]))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                // tar's own messages are errors, not members
                if (line.StartsWith("tar:", StringComparison.OrdinalIgnoreCase))
                {
                    lastError = line;
                    continue;
                }

                onVerbose(line);
            }
        }
        catch (AdbService.ProcessFailedException e)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var detail = e.StandardError?.Trim();
            if (string.IsNullOrEmpty(detail))
                detail = lastError.Length > 0 ? lastError : e.Message;

            throw new IOException(detail);
        }
    }

    /// <summary>Extracts the whole tar into a staging folder, lets <paramref name="edit"/> change it, then repacks it in place.</summary>
    /// <param name="onVerbose">Given each member tar extracts and packs, for progress.</param>
    /// <param name="onExtractComplete">Called once the archive is extracted, before <paramref name="edit"/>.</param>
    public static void EditTar(string deviceId, string archivePath, Action<string> edit, CancellationToken cancellationToken = default,
                               Action<string>? onVerbose = null, Action? onExtractComplete = null)
    {
        if (ArchiveFormats.GetFamily(archivePath) is not ArchiveFamily.Tar || !CanModify(PathHelper.GetFullName(archivePath), deviceId))
            throw new InvalidOperationException($"Archive is read-only: {archivePath}");

        lock (EditLocks.GetOrAdd((deviceId, archivePath), _ => new()))
            EditTarLocked(deviceId, archivePath, edit, cancellationToken, onVerbose, onExtractComplete);
    }

    private static void EditTarLocked(string deviceId, string archivePath, Action<string> edit, CancellationToken cancellationToken,
                                      Action<string>? onVerbose, Action? onExtractComplete)
    {
        var stagingRoot = ArchiveStaging.CreateStagingRoot(deviceId, cancellationToken);
        try
        {
            var contentRoot = PathHelper.ConcatPaths(stagingRoot, "content");
            DeviceFileCommands.MakeDirs(deviceId, [contentRoot]).GetAwaiter().GetResult();

            var verbose = onVerbose is not null;
            var (command, args) = ArchiveExtraction.ExtractCommand(ArchiveFamily.Tar, archivePath, contentRoot, [], verbose);
            RunTar(deviceId, command, args, cancellationToken, onVerbose);
            onExtractComplete?.Invoke();

            edit(contentRoot);

            // The temp name keeps the extension, which picks the compression
            var extension = PathHelper.GetExtension(PathHelper.GetFullName(archivePath));
            if (extension.Length == 0)
                extension = ".tar";

            var tempArchive = PathHelper.ConcatPaths(stagingRoot, $"repack-{Guid.NewGuid():N}{extension}");
            RunCreateScript(deviceId, tempArchive, BuildRepackScript(contentRoot, tempArchive, archivePath, verbose), cancellationToken, onVerbose);

            var exit = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "mv", out var stdout, out var stderr, cancellationToken, "-f",
                AdbService.EscapeAdbShellString(tempArchive), AdbService.EscapeAdbShellString(archivePath));
            AdbService.ThrowIfFailed(exit, stdout, stderr, cancellationToken);
        }
        finally
        {
            ArchiveListing.InvalidateToc(archivePath);
            ArchiveStaging.CleanupStaging(deviceId, stagingRoot, CancellationToken.None);
        }
    }

    public static void DeleteTarMembers(string deviceId, string archivePath, IEnumerable<string> internalPaths, CancellationToken cancellationToken = default,
                                        Action<string>? onVerbose = null, Action? onExtractComplete = null)
    {
        List<string> members = [.. internalPaths.Select(ArchivePath.NormalizeInternal).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal)];
        if (members.Count == 0)
            throw new InvalidOperationException("No archive members to delete.");

        EditTar(deviceId, archivePath, root =>
        {
            var targets = members.Select(m => AdbService.EscapeAdbShellString(PathHelper.ConcatPaths(root, m)));
            var exit = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "rm", out var stdout, out var stderr, cancellationToken, ["-rf", .. targets]);
            AdbService.ThrowIfFailed(exit, stdout, stderr, cancellationToken);
        }, cancellationToken, onVerbose, onExtractComplete);
    }

    /// <summary>Renames or moves a member (a file or a folder tree) inside a tar archive.</summary>
    public static void RenameTarMember(string deviceId, string archivePath, string oldInternalPath, string newInternalPath, CancellationToken cancellationToken = default,
                                       Action<string>? onVerbose = null, Action? onExtractComplete = null)
    {
        oldInternalPath = ArchivePath.NormalizeInternal(oldInternalPath);
        newInternalPath = ArchivePath.NormalizeInternal(newInternalPath);
        if (oldInternalPath.Length == 0 || newInternalPath.Length == 0)
            throw new InvalidOperationException("Cannot rename the archive root.");

        if (oldInternalPath == newInternalPath)
            return;

        EditTar(deviceId, archivePath, root =>
        {
            var target = PathHelper.ConcatPaths(root, newInternalPath);

            // A move into another folder of the archive may need that folder
            DeviceFileCommands.MakeDirs(deviceId, [PathHelper.GetParentPath(target)]).GetAwaiter().GetResult();

            var exit = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "mv", out var stdout, out var stderr, cancellationToken,
                AdbService.EscapeAdbShellString(PathHelper.ConcatPaths(root, oldInternalPath)),
                AdbService.EscapeAdbShellString(target));
            AdbService.ThrowIfFailed(exit, stdout, stderr, cancellationToken);
        }, cancellationToken, onVerbose, onExtractComplete);
    }

    /// <summary>Creates an empty file or folder inside a tar archive.</summary>
    public static void CreateTarMember(string deviceId, string archivePath, string internalPath, bool isDirectory, CancellationToken cancellationToken = default,
                                       Action<string>? onVerbose = null, Action? onExtractComplete = null)
    {
        internalPath = ArchivePath.NormalizeInternal(internalPath);
        if (internalPath.Length == 0)
            throw new InvalidOperationException("Cannot create the archive root.");

        EditTar(deviceId, archivePath, root =>
        {
            var target = PathHelper.ConcatPaths(root, internalPath);
            if (isDirectory)
            {
                DeviceFileCommands.MakeDirs(deviceId, [target]).GetAwaiter().GetResult();
                return;
            }

            DeviceFileCommands.MakeDirs(deviceId, [PathHelper.GetParentPath(target)]).GetAwaiter().GetResult();
            DeviceFileCommands.MakeFile(deviceId, target).GetAwaiter().GetResult();
        }, cancellationToken, onVerbose, onExtractComplete);
    }

    /// <summary>
    /// Adds items inside a tar archive: <paramref name="populate"/> copies them into the given folder
    /// of the extracted tree (<paramref name="internalDestDir"/>, created first).
    /// </summary>
    public static void AddTarMembers(string deviceId, string archivePath, string internalDestDir, Action<string> populate, CancellationToken cancellationToken = default,
                                     Action<string>? onVerbose = null, Action? onExtractComplete = null)
    {
        internalDestDir = ArchivePath.NormalizeInternal(internalDestDir);

        EditTar(deviceId, archivePath, root =>
        {
            var dest = internalDestDir.Length == 0 ? root : PathHelper.ConcatPaths(root, internalDestDir);
            DeviceFileCommands.MakeDirs(deviceId, [dest]).GetAwaiter().GetResult();

            populate(dest);
        }, cancellationToken, onVerbose, onExtractComplete);
    }
}

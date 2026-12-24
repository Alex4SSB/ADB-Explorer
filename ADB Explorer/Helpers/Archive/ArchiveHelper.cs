namespace ADB_Explorer.Helpers;

public static class ArchiveHelper
{
    public static ArchiveFamily GetFamily(string fileName) => ArchiveFormats.GetFamily(fileName);

    public static IEnumerable<string> ArchiveExcludeGlobs => ArchiveFormats.ArchiveExcludeGlobs;

    /// <summary>The folder a file sits in, shown with archive separators as arrows when it's inside an archive.</summary>
    public static string FormatParentLocation(FileClass file)
        => ArchiveDetails.ParentLocation(file.ParentPath, Data.ActiveDevice?.ID);

    public static bool IsTarFamily(string fileName) => GetFamily(fileName) is ArchiveFamily.Tar;

    public static bool IsZipFamily(string fileName) => GetFamily(fileName) is ArchiveFamily.Zip;

    /// <summary>Compression implied by a tar-family file name (same suffixes toybox autodetects).</summary>
    public static TarCompression GetTarCompression(string fileName) => ArchiveFormats.GetTarCompression(fileName);

    /// <summary>
    /// Explicit <c>tar -c</c> compression option (with a leading space) for <paramref name="fileName"/>,
    /// so a <c>tar</c> that doesn't know the suffix fails instead of writing a mislabeled archive.
    /// </summary>
    public static string GetTarCreateCompressionOption(string fileName) => ArchiveEditing.TarCreateCompressionOption(fileName);

    /// <summary>Whether the device can create a tar archive named <paramref name="fileName"/> (Compress to).</summary>
    public static bool CanCreateTar(string fileName, string deviceId) => ArchiveEditing.CanCreateTar(fileName, deviceId);

    public static bool IsCompressedTar(string fileName)
    {
        if (!IsTarFamily(fileName))
            return false;

        return !FileHelper.GetExtension(fileName).Equals(".tar", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Filename used for Windows Shell type/icon association.
    /// Plain <c>.tar</c> is mapped to <c>.tar.gz</c> so it shares the same Shell treatment
    /// as compressed tar (Path.GetExtension of <c>.tar.gz</c> is <c>.gz</c>).
    /// </summary>
    public static string GetShellAssociationName(string fileName)
    {
        var ext = FileHelper.GetExtension(fileName);
        if (!ext.Equals(".tar", StringComparison.OrdinalIgnoreCase))
            return fileName;

        return $"{fileName[..^ext.Length]}.tar.gz";
    }

    public static bool CanBrowse(string fileName, string deviceId) => ArchiveFormats.CanBrowse(fileName, deviceId);

    public static bool CanModify(string fileName, string deviceId) => ArchiveEditing.CanModify(fileName, deviceId);

    /// <summary>
    /// Throws if <paramref name="archivePath"/> is not a tar-family archive that this device can modify
    /// (extract+repack). Used by tar write paths in <see cref="ArchiveExtract"/>.
    /// </summary>
    public static void EnsureModifiableTar(string archivePath, string deviceId)
    {
        if (GetFamily(archivePath) is not ArchiveFamily.Tar)
            throw new InvalidOperationException($"Cannot modify non-tar archive: {archivePath}");

        if (!CanModify(FileHelper.GetFullName(archivePath), deviceId))
            throw new InvalidOperationException($"Archive is read-only: {archivePath}");
    }

    public static bool IsModificationAllowedAt(string path, string deviceId)
        => ArchiveEditing.IsModificationAllowedAt(path, deviceId);

    /// <summary>
    /// Whether paste/drop/push into <paramref name="path"/> is supported.
    /// Tar-family only (extract+repack); zip is never modified.
    /// Accepts composite archive paths (<c>archive/</c> or <c>archive/member</c>).
    /// </summary>
    public static bool CanPasteIntoArchive(string path, string deviceId) => ArchiveEditing.CanEditInside(path, deviceId);

    /// <summary>
    /// Whether <paramref name="path"/> is a tar archive <em>file</em> (not a composite member path)
    /// that can receive paste/push at its root via extract+repack.
    /// </summary>
    public static bool CanPasteIntoArchiveFile(string path, string deviceId) => ArchiveEditing.CanEditFile(path, deviceId);

    /// <summary>
    /// Maps an archive file path to its pasteable archive-root composite path; otherwise returns <paramref name="path"/>.
    /// </summary>
    public static string ResolvePasteTargetPath(string path, string deviceId)
        => ArchiveEditing.ResolvePasteTarget(path, deviceId);

    /// <summary>
    /// Whether <paramref name="file"/> can be a paste/drop container (directory or modifiable tar archive).
    /// </summary>
    public static bool IsPasteTargetContainer(FileClass file, string deviceId)
        => ArchiveEditing.IsPasteTarget(file, deviceId);

    /// <summary>
    /// Whether delete of archive members at <paramref name="path"/> is supported.
    /// Same capability as paste: modifiable tar via extract+repack.
    /// </summary>
    public static bool CanDeleteFromArchive(string path, string deviceId)
        => CanPasteIntoArchive(path, deviceId);

    /// <summary>
    /// Whether preview of an archive member should be read-only.
    /// True when the archive/drive is read-only, or when member update is unsupported.
    /// Non-archive paths always return <see langword="false"/>.
    /// </summary>
    public static bool IsMemberPreviewReadOnly(string path, string deviceId)
    {
        if (!ArchivePath.TryParse(path, out _, out var internalPath, deviceId)
            || string.IsNullOrEmpty(internalPath))
            return false;

        return !DriveHelper.IsModificationAllowedAt(path, deviceId);
    }

    public static bool IsNavigableArchive(string fileName, string deviceId) => ArchiveFormats.IsNavigableArchive(fileName, deviceId);

    public static bool CanNavigateIntoArchive(string fileFullPath, string fileName, string deviceId, bool isInsideArchive)
        => ArchiveFormats.CanNavigateIntoArchive(fileFullPath, fileName, deviceId, isInsideArchive);

    public static string GetArchiveModificationTooltip(string fileName, string deviceId) => ArchiveDetails.ModificationTooltip(fileName, deviceId);

    /// <summary>
    /// Whether archive members can be validated with the device's preferred hash mode
    /// (IEEE CRC-32 via <c>cksum -HNPL</c> if available, otherwise MD5).
    /// Zip uses TOC CRC-32 (needs shell <c>cksum</c> on Android dest); tar uses <c>--to-command</c> or <c>-O</c>.
    /// </summary>
    public static bool SupportsHashValidation(string archivePath, string deviceId)
        => SupportsHashValidation(archivePath, deviceId, androidDestination: true);

    /// <param name="androidDestination">
    /// When <see langword="false"/> (pull to Windows), zip TOC CRC can be checked without shell <c>cksum</c>.
    /// </param>
    public static bool SupportsHashValidation(string archivePath, string deviceId, bool androidDestination)
    {
        var mode = ShellCommands.GetValidationHashMode(deviceId);

        return GetFamily(archivePath) switch
        {
            ArchiveFamily.Zip when !ShellCommands.UnzipExists(deviceId) => false,
            // Zip TOC is CRC-32; Windows dest can CRC locally; Android dest needs shell cksum.
            ArchiveFamily.Zip => !androidDestination || mode is ValidationHashMode.Crc32,
            ArchiveFamily.Tar => mode is not ValidationHashMode.None
                && ShellCommands.TarExists(deviceId)
                && ShellCommands.TarHashPipelineSupported(deviceId),
            _ => false,
        };
    }

    /// <summary>Whether validation should use CRC-32 (device preference or zip TOC / Windows pull).</summary>
    public static bool UsesCrc32Validation(string archivePath, string deviceId, bool androidDestination = true)
    {
        if (ShellCommands.GetValidationHashMode(deviceId) is ValidationHashMode.Crc32)
            return true;

        // Zip pull to Windows: TOC CRC vs local CRC without shell cksum.
        return GetFamily(archivePath) is ArchiveFamily.Zip && !androidDestination;
    }

    /// <inheritdoc cref="ArchiveDetails.ZipMethodName"/>
    public static string GetZipMethodDisplayName(string method) => ArchiveDetails.ZipMethodName(method);

    /// <inheritdoc cref="ArchiveDetails.SummaryPath"/>
    public static string? GetSummaryPath(FileClass file) => ArchiveDetails.SummaryPath(file, Data.ActiveDevice?.ID);
}

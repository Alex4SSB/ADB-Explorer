namespace ADB_Explorer.Helpers;

public enum ArchiveFamily
{
    None,
    Tar,
    Zip,
}

public enum TarCompression
{
    None,
    Gzip,
    Bzip2,
    Xz,
    Zstd,
    /// <summary>Unrecognized <c>.tar.*</c> suffix; left to the device <c>tar</c> as before.</summary>
    Other,
}

/// <summary>Archive kinds recognized by name. The Windows app's <c>ArchiveHelper</c> forwards to these.</summary>
public static class ArchiveFormats
{
    private static readonly HashSet<string> TarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".TAR", ".TGZ", ".TPZ", ".TZST", ".TBZ", ".TBZ2", ".TXZ",
    };

    public static ArchiveFamily GetFamily(string fileName)
    {
        var ext = PathHelper.GetExtension(fileName);
        if (string.IsNullOrEmpty(ext))
            return ArchiveFamily.None;

        var extUpper = ext.ToUpperInvariant();

        if (AdbExplorerConst.APK_NAMES.Contains(extUpper) || extUpper == ".ZIP")
            return ArchiveFamily.Zip;

        if (TarExtensions.Contains(extUpper) || extUpper.StartsWith(".TAR.", StringComparison.Ordinal))
            return ArchiveFamily.Tar;

        return ArchiveFamily.None;
    }

    public static TarCompression GetTarCompression(string fileName) => PathHelper.GetExtension(fileName).ToUpperInvariant() switch
    {
        ".TAR" => TarCompression.None,
        ".TGZ" or ".TAR.GZ" => TarCompression.Gzip,
        ".TBZ" or ".TBZ2" or ".TAR.BZ" or ".TAR.BZ2" => TarCompression.Bzip2,
        ".TXZ" or ".TAR.XZ" => TarCompression.Xz,
        ".TZST" or ".TAR.ZST" => TarCompression.Zstd,
        _ => TarCompression.Other,
    };

    /// <summary>Whether the device has the tools to list this archive.</summary>
    public static bool CanBrowse(string fileName, string deviceId) => GetFamily(fileName) switch
    {
        ArchiveFamily.Tar => ShellCommands.CanReadTar(deviceId, GetTarCompression(fileName)),
        ArchiveFamily.Zip => ShellCommands.UnzipExists(deviceId),
        _ => false,
    };

    public static bool IsNavigableArchive(string fileName, string deviceId)
        => GetFamily(fileName) is not ArchiveFamily.None && CanBrowse(fileName, deviceId);

    public static bool CanNavigateIntoArchive(string fileFullPath, string fileName, string deviceId, bool isInsideArchive)
        => !isInsideArchive
        && !ArchivePath.IsArchivePath(fileFullPath, deviceId)
        && IsNavigableArchive(fileName, deviceId)
        && ArchivePath.IsBrowsableArchiveFile(fileFullPath, deviceId);

    /// <summary>Where a typed path leads: an archive file's own root when it can be browsed, else the path as it is.</summary>
    public static string ResolveTypedPath(string path, string deviceId)
        => CanNavigateIntoArchive(path, PathHelper.GetFullName(path), deviceId, isInsideArchive: false) ? ArchivePath.Join(path, "") : path;

    /// <summary>Glob patterns (for <c>grep -S</c>/<c>--exclude</c>) covering every extension <see cref="GetFamily"/> recognizes.</summary>
    public static IEnumerable<string> ArchiveExcludeGlobs =>
        AdbExplorerConst.APK_NAMES.Select(ext => $"*{ext.ToLowerInvariant()}")
            .Append("*.zip")
            .Concat(TarExtensions.Select(ext => $"*{ext.ToLowerInvariant()}"))
            .Append("*.tar.*");
}

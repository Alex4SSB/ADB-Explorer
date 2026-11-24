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

    /// <summary>Glob patterns (for <c>grep -S</c>/<c>--exclude</c>) covering every extension <see cref="GetFamily"/> recognizes.</summary>
    public static IEnumerable<string> ArchiveExcludeGlobs =>
        AdbExplorerConst.APK_NAMES.Select(ext => $"*{ext.ToLowerInvariant()}")
            .Append("*.zip")
            .Concat(TarExtensions.Select(ext => $"*{ext.ToLowerInvariant()}"))
            .Append("*.tar.*");
}

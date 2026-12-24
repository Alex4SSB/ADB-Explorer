namespace ADB_Explorer.Helpers;

/// <summary>How an archive and its members are described, in both apps' details panes and path boxes.</summary>
public static class ArchiveDetails
{
    /// <summary>An item's folder: for an archive's member, the archive and the folder inside it on a line of its own.</summary>
    public static string ParentLocation(string parentPath, string? deviceId)
        => ArchivePath.IsArchivePath(parentPath, deviceId) ? ArchivePath.FormatDetailsLocation(parentPath, deviceId) : parentPath;

    /// <summary>Whether the archive can be changed on the device, as shown on its icon in the path box.</summary>
    public static string ModificationTooltip(string fileName, string deviceId)
        => ArchiveEditing.CanModify(fileName, deviceId) ? Strings.Resources.S_ARCHIVE_CAN_MODIFY : Strings.Resources.S_ARCHIVE_READ_ONLY;

    /// <summary>Maps Info-ZIP <c>unzip -lv</c> method codes to readable labels.</summary>
    public static string ZipMethodName(string method)
    {
        if (string.IsNullOrWhiteSpace(method))
            return method ?? "";

        var raw = method.Trim();

        if (raw.Equals("Stored", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("Stor", StringComparison.OrdinalIgnoreCase))
            return "Stored";

        if (raw.StartsWith("Defl:", StringComparison.OrdinalIgnoreCase))
            return FormatDeflateLevel(raw.AsSpan(5));

        if (raw.Length == 4 && raw.StartsWith("def", StringComparison.OrdinalIgnoreCase))
            return FormatDeflateLevel(raw.AsSpan(3));

        if (raw.Equals("Shrunk", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("Shrk", StringComparison.OrdinalIgnoreCase))
            return "Shrunk";

        if (raw.Length >= 3 && raw.StartsWith("Re:", StringComparison.OrdinalIgnoreCase))
            return $"Reduced (level {raw[3..]})";

        if (raw.Length >= 4 && raw.StartsWith("i", StringComparison.OrdinalIgnoreCase)
            && char.IsDigit(raw[1]) && raw[2] == ':')
            return "Imploded";

        if (raw.Equals("Tokn", StringComparison.OrdinalIgnoreCase))
            return "Tokenized";

        if (raw.StartsWith("BZip", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("Bz", StringComparison.OrdinalIgnoreCase))
            return "BZip2";

        if (raw.StartsWith("LZMA", StringComparison.OrdinalIgnoreCase))
            return "LZMA";

        if (raw.StartsWith("Zstd", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("ZStd", StringComparison.OrdinalIgnoreCase))
            return "Zstandard";

        return raw;
    }

    private static string FormatDeflateLevel(ReadOnlySpan<char> level) => level switch
    {
        "N" or "n" => "Deflate (normal)",
        "X" or "x" => "Deflate (maximum)",
        "F" or "f" => "Deflate (fast)",
        "S" or "s" => "Deflate (super fast)",
        _ => level.Length > 0 ? $"Deflate ({level})" : "Deflate",
    };

    /// <summary>The archive a summary can be shown for: the archive itself, or its root when browsing inside it.</summary>
    public static string? SummaryPath(FileClassBase file, string? deviceId)
    {
        if (ArchivePath.TryParse(file.FullPath, out var archivePath, out var internalPath, deviceId)
            && string.IsNullOrEmpty(internalPath))
        {
            return archivePath;
        }

        if (file.Type is AbstractFile.FileType.File
            && file.SpecialType.HasFlag(AbstractFile.SpecialFileType.Archive)
            && !ArchivePath.IsArchivePath(file.FullPath, deviceId))
        {
            return file.FullPath;
        }

        return null;
    }
}

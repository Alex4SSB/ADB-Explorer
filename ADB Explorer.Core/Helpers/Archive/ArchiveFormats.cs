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

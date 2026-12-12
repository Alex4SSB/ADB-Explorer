namespace ADB_Explorer.Helpers;

/// <summary>Well-known Android folders that get their own icon, as file managers show them.</summary>
public enum SpecialFolderKind
{
    None,
    Music,
    Documents,
    Downloads,
    Videos,
    Pictures,

    /// <summary>The camera folder (DCIM).</summary>
    Gallery,
}

public static class SpecialFolders
{
    /// <summary>
    /// Which special folder <paramref name="name"/> is: only on internal storage, and only while the
    /// Special Folder Icons setting is on.
    /// </summary>
    public static SpecialFolderKind Kind(string? name, string? path, LogicalDeviceViewModel? device = null)
    {
        if (!CoreData.Settings.SpecialFolderIcons || !IsOnInternalStorage(path, device))
            return SpecialFolderKind.None;

        return name switch
        {
            "Music" => SpecialFolderKind.Music,
            "Documents" => SpecialFolderKind.Documents,
            "Downloads" or "Download" => SpecialFolderKind.Downloads,
            "Videos" or "Movies" => SpecialFolderKind.Videos,
            "Pictures" => SpecialFolderKind.Pictures,
            "DCIM" => SpecialFolderKind.Gallery,
            _ => SpecialFolderKind.None,
        };
    }

    public static bool IsOnInternalStorage(string? path, LogicalDeviceViewModel? device = null)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        // A drive whose type isn't known yet falls back to the path
        if (DrivePaths.GetCurrentDrive(path, device) is { Type: not AbstractDrive.DriveType.Unknown } drive)
            return drive.Type is AbstractDrive.DriveType.Internal;

        return AdbExplorerConst.IsInternalStoragePath(path);
    }
}

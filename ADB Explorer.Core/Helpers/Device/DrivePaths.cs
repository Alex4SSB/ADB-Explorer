namespace ADB_Explorer.Helpers;

/// <summary>Which drive a device path is on, and its restrictions. The Windows app's <c>DriveHelper</c> forwards to these.</summary>
public static class DrivePaths
{
    private static LogicalDeviceViewModel? DefaultDevice => CoreData.GetActiveTab()?.Files.Device ?? CoreData.GetActiveDevice();

    public static DriveViewModel? GetCurrentDrive(string path, LogicalDeviceViewModel? device = null)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        if (AdbLocation.LocationFromString(path) is not Navigation.SpecialLocation.None)
            return null;

        device ??= DefaultDevice;
        var drives = device?.Drives;
        if (drives is null)
            return null;

        // First search for a non-root drive that matches the path
        var nonRoot = drives.FirstOrDefault(d =>
            d.Type is not AbstractDrive.DriveType.Root && IsOnDrive(path, d));

        if (nonRoot is null)
            return drives.FirstOrDefault(d => d.Type is AbstractDrive.DriveType.Root);

        return nonRoot;
    }

    private static bool IsOnDrive(string path, DriveViewModel drive)
    {
        if (path == drive.Path || path.StartsWith($"{drive.Path.TrimEnd('/')}/", StringComparison.Ordinal))
            return true;

        return drive.Type is AbstractDrive.DriveType.Internal && AdbExplorerConst.IsInternalStoragePath(path);
    }

    public static DriveRestrictions GetRestrictions(string path, LogicalDeviceViewModel? device = null)
    {
        if (string.IsNullOrEmpty(path))
            return DriveRestrictions.None;

        device ??= DefaultDevice;
        var drive = GetCurrentDrive(path, device);

        // Overlay/submount writability (e.g. rw /vendor vs ro /) only matters with a root shell.
        if (device is not { HasRootShell: true })
            return drive?.Restrictions ?? DriveRestrictions.None;

        var lookupPath = GetMountLookupPath(path, device, drive);
        var includeRoot = drive is null || drive.Type is AbstractDrive.DriveType.Root;
        var mount = device.Mounts.Find(lookupPath, includeRoot);
        if (mount is not null)
            return DriveRestrictions.From(mount.Value.Options);

        return drive?.Restrictions ?? DriveRestrictions.None;
    }

    public static DriveRestrictions GetRestrictions(string path, string? deviceId)
    {
        LogicalDeviceViewModel? device = null;
        if (!string.IsNullOrEmpty(deviceId))
            device = CoreData.Devices?.LogicalDeviceViewModels?.FirstOrDefault(d => d.ID == deviceId);

        return GetRestrictions(path, device);
    }

    /// <summary>Whether items can be added at a path: its drive isn't read-only, and an archive it's in can be changed.</summary>
    public static bool IsModificationAllowedAt(string path, string deviceId)
        => !GetRestrictions(path, deviceId).ReadOnly && ArchiveEditing.IsModificationAllowedAt(path, deviceId);

    /// <summary>
    /// Whether the mount holding <paramref name="path"/> is noatime. Unlike <see cref="GetRestrictions(string, LogicalDeviceViewModel?)"/>
    /// this reads the full mount table without a root shell too, as a submount like /asdf differs from the drive it sits under.
    /// </summary>
    public static bool HasNoAccessTime(string path, LogicalDeviceViewModel? device = null)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        device ??= DefaultDevice;
        var drive = GetCurrentDrive(path, device);
        var includeRoot = drive is null || drive.Type is AbstractDrive.DriveType.Root;

        var mount = device?.Mounts.Find(GetMountLookupPath(path, device, drive), includeRoot);
        if (mount is not null)
            return DriveRestrictions.From(mount.Value.Options).NoAccessTime;

        return drive?.Restrictions.NoAccessTime is true;
    }

    /// <summary>
    /// The path below a drive alias such as <c>/sdcard</c> written under the alias' target, as the device's
    /// media database names it; other paths come back unchanged.
    /// </summary>
    public static string ToLinkTarget(string path, LogicalDeviceViewModel? device)
    {
        if (device is null || GetCurrentDrive(path, device) is not { LinkTargetPath: { Length: > 0 } target } drive)
            return path;

        var drivePath = drive.Path.TrimEnd('/');
        if (path == drive.Path || path == drivePath)
            return target;

        if (path.StartsWith(drivePath + "/", StringComparison.Ordinal))
            return PathHelper.ConcatPaths(target, path[(drivePath.Length + 1)..]);

        return path;
    }

    /// <summary>
    /// Translate a drive alias such as <c>/sdcard</c> to the path <c>mount</c> actually lists.
    /// </summary>
    private static string GetMountLookupPath(string path, LogicalDeviceViewModel? device, DriveViewModel? drive)
    {
        var deviceId = device?.ID;
        if (!string.IsNullOrEmpty(deviceId) && ArchivePath.IsArchivePath(path, deviceId))
            path = ArchivePath.GetArchivePath(path, deviceId);

        drive ??= GetCurrentDrive(path, device);
        if (drive is null || string.IsNullOrEmpty(drive.LinkTargetPath))
            return path;

        var drivePath = drive.Path.TrimEnd('/');
        if (path == drive.Path || path == drivePath)
            return drive.LinkTargetPath;

        if (path.StartsWith(drivePath + "/", StringComparison.Ordinal))
            return PathHelper.ConcatPaths(drive.LinkTargetPath, path[(drivePath.Length + 1)..]);

        return path;
    }
}

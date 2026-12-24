namespace ADB_Explorer.Helpers;

public static class FolderPaths
{
    /// <summary>
    /// Where a typed or remembered path leads, as the device names it: a folder, an archive's root, or a special location.
    /// </summary>
    /// <param name="error">The device's reason when the folder can't be opened, such as one that doesn't exist.</param>
    /// <returns>The path to open, or null when there is nothing to open there.</returns>
    public static string? Resolve(string path, LogicalDeviceViewModel? device, out string error)
    {
        error = "";

        if (path == AdbLocation.StringFromLocation(Navigation.SpecialLocation.PackageDrive))
            return path;

        if (path == AdbLocation.StringFromLocation(Navigation.SpecialLocation.RecycleBin))
            return AdbExplorerConst.RECYCLE_PATH;

        if (device is not null)
            path = ArchiveFormats.ResolveTypedPath(path, device.ID);

        if (ArchivePath.IsArchivePath(path, device?.ID))
            return path;

        if (device is null)
            return null;

        try
        {
            return AdbService.TranslateDevicePath(device.ID, path);
        }
        catch (Exception e)
        {
            error = e.Message;
            return null;
        }
    }
}

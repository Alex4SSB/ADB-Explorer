namespace ADB_Explorer.Helpers;

/// <summary>Fills <see cref="CoreData.CurrentDisplayNames"/>, which breadcrumbs and location names read.</summary>
public static class DisplayNames
{
    /// <summary>Names the drive view, the device's drives and the known drive paths for <paramref name="device"/>.</summary>
    public static void Combine(LogicalDeviceViewModel device)
    {
        var names = CoreData.CurrentDisplayNames;
        var deviceId = device.ID;
        var driveView = Navigation.StringFromLocation(Navigation.SpecialLocation.DriveView);

        names[(deviceId, driveView)] = device.Name;

        // Index USB/OTG drives only while more than one is connected, so DisplayName can tell them apart.
        var externalDrives = device.Drives.OfType<LogicalDriveViewModel>().Where(d => d.Type is AbstractDrive.DriveType.External).ToList();
        for (var i = 0; i < externalDrives.Count; i++)
            externalDrives[i].SetDriveIndex(externalDrives.Count > 1 ? i + 1 : null);

        foreach (var drive in device.Drives.OfType<LogicalDriveViewModel>().Where(d => d.Type
            is not AbstractDrive.DriveType.Root
            and not AbstractDrive.DriveType.Internal))
        {
            names[(deviceId, drive.Path)] = drive.DisplayName;
        }

        foreach (var item in AdbExplorerConst.DRIVE_TYPES)
        {
            names.TryAdd((deviceId, item.Key), AbstractDrive.GetDriveDisplayName(item.Value));
        }
    }

    /// <summary>The name a drive shows for <paramref name="path"/>, else its folder name.</summary>
    public static string Of(string path, string? deviceId)
    {
        var trimmed = path.Length > 1 ? path.TrimEnd('/') : path;
        if (CoreData.CurrentDisplayNames.TryGetValue((deviceId, trimmed), out var name))
            return name;

        return ViewModels.NavigationTreeNode.FolderDisplayName(trimmed, deviceId);
    }
}

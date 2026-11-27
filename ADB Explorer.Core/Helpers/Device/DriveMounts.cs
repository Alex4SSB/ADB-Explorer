using ADB_Explorer.Platform;
using ADB_Explorer.Services;

namespace ADB_Explorer.Helpers;

/// <summary>Reads a device's mount table and gives each drive its mount options, the source of drive restrictions.</summary>
public static class DriveMounts
{
    public static bool NeedsMountInfo(LogicalDeviceViewModel? device)
    {
        if (device is null)
            return false;

        if (device.HasRootShell && device.Mounts.IsEmpty)
            return true;

        var root = device.Drives.FirstOrDefault(d => d.Type is AbstractDrive.DriveType.Root);

        return root?.FSInfo is null;
    }

    /// <summary>Runs <c>mount</c> on the device; call it off the UI thread.</summary>
    /// <param name="onApplied">Runs on the UI thread once the drives have their mount info.</param>
    public static void Apply(LogicalDeviceViewModel device, CancellationToken cancellationToken, Action? onApplied = null)
    {
        AdbService.ExecuteDeviceAdbShellCommand(device.ID, "mount", out string stdout, out _, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
            return;

        var table = MountTable.Parse(stdout);
        device.GetOrLoadShellIdentity();

        DriveViewModel[] drives = [];
        PlatformServices.Dispatcher.Invoke(() => drives = [.. device.Drives]);

        List<(DriveViewModel Drive, Models.FileSystemInfo? Info)> assignments = [];

        foreach (var drive in drives.OfType<LogicalDriveViewModel>())
        {
            if (cancellationToken.IsCancellationRequested)
                return;

            Models.FileSystemInfo? info;
            if (drive.Type is AbstractDrive.DriveType.Root)
            {
                info = table.Find("/", includeRoot: true);
            }
            else
            {
                var path = string.IsNullOrEmpty(drive.LinkTargetPath)
                    ? drive.Path
                    : drive.LinkTargetPath;
                info = table.Find(path, includeRoot: false);
            }

            assignments.Add((drive, info));
        }

        foreach (var drive in drives.OfType<VirtualDriveViewModel>().Where(d => d.Type is AbstractDrive.DriveType.Temp))
        {
            if (cancellationToken.IsCancellationRequested)
                return;

            Models.FileSystemInfo? info = null;
            var mountPoint = drive.DfMountPoint;
            if (!string.IsNullOrEmpty(mountPoint))
                info = table.Find(mountPoint, includeRoot: false);

            assignments.Add((drive, info));
        }

        PlatformServices.Dispatcher.Invoke(() =>
        {
            device.Mounts = table;
            foreach (var (drive, info) in assignments)
            {
                drive.FSInfo = info;
            }

            onApplied?.Invoke();
        });
    }
}

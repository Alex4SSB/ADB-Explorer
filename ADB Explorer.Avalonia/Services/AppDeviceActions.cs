using ADB_Explorer.Helpers;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>The device view-models' requests to the UI, forwarded to the main window's view-model.</summary>
public sealed class AppDeviceActions : DeviceUiActions
{
    public event Action<LogicalDeviceViewModel>? DeviceBrowseRequested;

    public event Action<DriveViewModel>? DriveBrowseRequested;

    public override void OpenDevice(LogicalDeviceViewModel device) => DeviceBrowseRequested?.Invoke(device);

    public override void BrowseDevice(LogicalDeviceViewModel device) => DeviceBrowseRequested?.Invoke(device);

    public override void BrowseDrive(DriveViewModel drive) => DriveBrowseRequested?.Invoke(drive);

    public override void ApplyMountInfo(LogicalDeviceViewModel device)
        => _ = Task.Run(() => DriveMounts.Apply(device, CancellationToken.None));
}

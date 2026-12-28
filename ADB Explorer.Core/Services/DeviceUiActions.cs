namespace ADB_Explorer.Services;

/// <summary>
/// What device and drive view-models ask of the UI: navigation, dialogs, and app state such as file operations.
/// Each app derives from this; the defaults do nothing.
/// </summary>
public class DeviceUiActions
{
    public virtual void OpenDevice(LogicalDeviceViewModel device) { }

    public virtual void ConnectDevice(NewDeviceViewModel device) { }

    public virtual void BrowseDevice(LogicalDeviceViewModel device) { }

    public virtual void BrowseDrive(DriveViewModel drive) { }

    public virtual void SideloadDevice(LogicalDeviceViewModel device) { }

    /// <summary>Whether a device can be shown in the OS file manager (the Windows app mounts it).</summary>
    public virtual bool CanOpenInFileManager => false;

    public virtual void OpenInFileManager(LogicalDeviceViewModel device) { }

    public virtual void UnmountDevice(string deviceId) { }

    /// <summary>Reads the device's mount table for the drive restrictions; called when its root status changes.</summary>
    public virtual void ApplyMountInfo(LogicalDeviceViewModel device) { }

    /// <summary>The USB link version of a device connected by USB, e.g. "3.2", or <see langword="null"/>.</summary>
    public virtual string? GetUsbLinkVersion(string serial) => null;

    /// <summary>The device's MTP connection state; only the Windows app uses MTP as a transfer lane.</summary>
    public virtual MtpState RefreshMtp(LogicalDeviceViewModel device) => MtpState.None;

    public virtual void OnDeviceOffline(DeviceViewModel device) { }

    public virtual void OnDriveItemsCountChanged(VirtualDriveViewModel drive, bool emptyChanged) { }

    public virtual DeviceAction RemoveDeviceCommand(DeviceViewModel device) => Unavailable();

    public virtual DeviceAction ToggleRootDeviceCommand(LogicalDeviceViewModel device) => Unavailable();

    public virtual DeviceAction ConnectDeviceCommand(NewDeviceViewModel device) => Unavailable();

    public virtual DeviceAction LaunchWsaCommand(WsaPkgDeviceViewModel device) => Unavailable();

    public virtual DeviceAction LaunchEmulatorCommand(EmulatorPackageDeviceViewModel device) => Unavailable();

    public virtual Task<bool> PairService(ServiceDeviceViewModel service, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>Shows why a phone that was just paired didn't connect.</summary>
    public virtual void ShowConnectError(string error) { }

    protected static DeviceAction Unavailable() => new(() => false, () => { });
}

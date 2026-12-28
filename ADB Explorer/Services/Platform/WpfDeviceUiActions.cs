namespace ADB_Explorer.Services;

/// <summary>The Windows app's answers to what device and drive view-models ask of the UI.</summary>
public sealed class WpfDeviceUiActions : DeviceUiActions
{
    public override void OpenDevice(LogicalDeviceViewModel device) => DeviceHelper.OpenDevice(device);

    public override void ConnectDevice(NewDeviceViewModel device) => DeviceHelper.ConnectDevice(device);

    public override void BrowseDevice(LogicalDeviceViewModel device) => DeviceHelper.BrowseDeviceAction(device);

    public override void BrowseDrive(DriveViewModel drive) => Data.RequestBrowseDrive(drive);

    public override void SideloadDevice(LogicalDeviceViewModel device) => DeviceHelper.SideloadDeviceAction(device);

    public override bool CanOpenInFileManager => true;

    public override void OpenInFileManager(LogicalDeviceViewModel device) => DeviceMount.OpenInFileExplorer(device, "");

    public override void UnmountDevice(string deviceId) => DeviceMount.Unmount(deviceId);

    public override void ApplyMountInfo(LogicalDeviceViewModel device) => AdbHelper.ApplyMountInfo(device, Data.DeviceCts.Token);

    public override string? GetUsbLinkVersion(string serial) => NativeMethods.GetUsbLinkVersion(serial);

    public override MtpState RefreshMtp(LogicalDeviceViewModel device) => MtpConnections.ReadState(device);

    public override void OnDeviceOffline(DeviceViewModel device) => Data.FileOpQ?.MoveOperationsToPast(true, device);

    public override void OnDriveItemsCountChanged(VirtualDriveViewModel drive, bool emptyChanged)
    {
        if (Data.RuntimeSettings.SelectedDrive == drive && Data.FileActions.IsDriveViewVisible)
            FileActionLogic.UpdateFileActions();

        if (emptyChanged && drive.Type is AbstractDrive.DriveType.Trash)
            NavHistory.RefreshMenuHistory();
    }

    public override DeviceAction RemoveDeviceCommand(DeviceViewModel device) => DeviceHelper.RemoveDeviceCommand(device);

    public override DeviceAction ToggleRootDeviceCommand(LogicalDeviceViewModel device) => DeviceHelper.ToggleRootDeviceCommand(device);

    public override DeviceAction ConnectDeviceCommand(NewDeviceViewModel device) => DeviceHelper.ConnectDeviceCommand(device);

    public override DeviceAction LaunchWsaCommand(WsaPkgDeviceViewModel device) => DeviceHelper.LaunchWsa(device);

    public override DeviceAction LaunchEmulatorCommand(EmulatorPackageDeviceViewModel device) => DeviceHelper.LaunchEmulator(device);

    public override Task<bool> PairService(ServiceDeviceViewModel service, CancellationToken cancellationToken)
        => DeviceHelper.PairService(service, cancellationToken);

    public override void ShowConnectError(string error)
        => DialogService.ShowMessage(error,
                                     Strings.Resources.S_FAILED_CONN_TITLE,
                                     DialogService.DialogIcon.Critical,
                                     copyToClipboard: true,
                                     error: DialogError.ConnectionFailed);
}

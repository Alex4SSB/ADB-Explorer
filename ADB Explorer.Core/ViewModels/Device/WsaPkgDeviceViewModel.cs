namespace ADB_Explorer.ViewModels;

public class WsaPkgDeviceViewModel : DeviceViewModel
{
    private WsaPkgDevice _device = null!;
    protected new WsaPkgDevice Device
    {
        get => _device;
        set => SetProperty(ref _device, value);
    }

    public DateTime LastLaunch => Device.LastLaunch;

    public DeviceAction LaunchWsaCommand { get; }

    public override string Tooltip => Strings.Resources.S_WSA_PKG_TIP;

    public override bool DeviceExists => false;

    public WsaPkgDeviceViewModel(WsaPkgDevice device, Devices? devicesObject = null) : base(device, devicesObject)
    {
        Device = device;

        LaunchWsaCommand = CoreData.DeviceActions.LaunchWsaCommand(this);
    }

    public void SetLastLaunch(DateTime? newDate = null)
    {
        Device.LastLaunch = newDate is null ? DateTime.Now : newDate.Value;
    }

}

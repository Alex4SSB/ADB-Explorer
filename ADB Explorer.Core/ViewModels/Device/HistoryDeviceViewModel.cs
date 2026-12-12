namespace ADB_Explorer.ViewModels;

public class HistoryDeviceViewModel : NewDeviceViewModel
{
    private HistoryDevice _device = null!;
    protected new HistoryDevice Device
    {
        get => _device;
        set => SetProperty(ref _device, value);
    }

    #region Read only properties

    public string DeviceName => Device.DeviceName;

    public override string Tooltip => Strings.Resources.S_DEVICE_SAVED;

    public override bool DeviceExists => false;

    public bool IsDeviceNameValid => !string.IsNullOrEmpty(DeviceName);

    /// <summary>The saved IP address, or the host name when it isn't one.</summary>
    public string DisplayAddress => IsIpAddressValid ? IpAddress : HostName;

    #endregion

    public DeviceAction RemoveCommand { get; }

    public HistoryDeviceViewModel(HistoryDevice device, Devices? devicesObject = null) : base(device, devicesObject)
    {
        Device = device;

        RemoveCommand = CoreData.DeviceActions.RemoveDeviceCommand(this);
    }

    public static HistoryDeviceViewModel FromNewDevice(NewDeviceViewModel device) => new(new()
    {
        IpAddress = device.IsIpAddressValid ? device.IpAddress : null,
        HostName = device.IsIpAddressValid ? null : device.HostName,
        ConnectPort = device.ConnectPort
    });

    public static HistoryDeviceViewModel FromStorage(StorageDevice device, Devices? devicesObject = null)
    {
        HistoryDeviceViewModel historyDevice = new(new HistoryDevice()
        {
            DeviceName = device.DeviceName,
            IpAddress = device.IpAddress,
            ConnectPort = device.ConnectPort
        }, devicesObject);

        if (!historyDevice.IsIpAddressValid)
        {
            historyDevice.HostName = historyDevice.IpAddress;
        }

        return historyDevice;
    }

    public StorageDevice GetStorage() => new()
    {
        DeviceName = DeviceName,
        IpAddress = IsIpAddressValid ? IpAddress : HostName,
        ConnectPort = ConnectPort
    };

    public bool SetDeviceName(string name)
    {
        if (DeviceName != name)
        {
            Device.DeviceName = name;

            return true;
        }

        return false;
    }
}

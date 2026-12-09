namespace ADB_Explorer.ViewModels;

public class NewDeviceViewModel : PairingDeviceViewModel
{
    #region Full properties

    private NewDevice _device = null!;
    protected new NewDevice Device
    {
        get => _device;
        set => SetProperty(ref _device, value);
    }

    private bool _isPairingEnabled = false;
    public bool IsPairingEnabled
    {
        get => _isPairingEnabled;
        set => SetProperty(ref _isPairingEnabled, value);
    }

    private string _uiPairingCode = "";
    public string UIPairingCode
    {
        get => _uiPairingCode;
        set
        {
            if (SetProperty(ref _uiPairingCode, value))
                SetPairingCode(_uiPairingCode?.Replace("-", ""));
        }
    }

    #endregion

    #region Read only properties

    public string ConnectPort
    {
        get => Device.ConnectPort;
        set => SetConnectPort(value);
    }

    public string HostName
    {
        get => Device.HostName;
        set => SetHostName(value);
    }

    public bool IsHostNameValid => !string.IsNullOrWhiteSpace(HostName);

    public string ConnectAddress => $"{(string.IsNullOrEmpty(HostName) ? IpAddress : HostName)}:{ConnectPort}";

    public override string PairingAddress => $"{(string.IsNullOrEmpty(HostName) ? IpAddress : HostName)}:{PairingPort}";

    public bool IsConnectPortValid => !string.IsNullOrWhiteSpace(ConnectPort)
                                      && ushort.TryParse(ConnectPort, out ushort res)
                                      && res > 0;

    public override string Tooltip => Strings.Resources.S_NEW_DEVICE_TIP;

    public override bool DeviceExists => false;

    #endregion

    public DeviceAction ConnectCommand { get; }

    public DeviceAction ClearCommand { get; }

    public NewDeviceViewModel(NewDevice device, Devices? devicesObject = null) : base(device, devicesObject)
    {
        Device = device;
        
        ConnectCommand = CoreData.DeviceActions.ConnectDeviceCommand(this);

        ClearCommand = new(() =>
        {
            return !(string.IsNullOrEmpty(device.IpAddress)
                    && string.IsNullOrEmpty(device.ConnectPort)
                    && string.IsNullOrEmpty(device.PairingPort)
                    && string.IsNullOrEmpty(device.PairingCode)
                    && string.IsNullOrEmpty(device.HostName));
        },
        ClearDevice);

        PropertyChanged += NewDeviceViewModel_PropertyChanged;
    }

    private void NewDeviceViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IpAddress))
            HostName = IsIpAddressValid ? null : IpAddress;

        // Apps without a command requery (Avalonia) refresh the buttons from here
        ConnectCommand.NotifyIsEnabledChanged();
        ClearCommand.NotifyIsEnabledChanged();
    }

    public void ClearDevice()
    {
        SetIpAddress();
        SetConnectPort();
        SetPairingPort();
        SetHostName();

        UIPairingCode = "";
        IsPairingEnabled = false;
    }

    public void EnablePairing()
    {
        SetPairingPort();
        UIPairingCode = "";
        IsPairingEnabled = true;
    }

    public bool SetConnectPort(string port = "")
    {
        if (ConnectPort != port)
        {
            Device.ConnectPort = port;
            OnPropertyChanged(nameof(ConnectPort));
            OnPropertyChanged(nameof(IsConnectPortValid));

            return true;
        }

        return false;
    }

    public bool SetHostName(string name = "")
    {
        if (HostName != name)
        {
            Device.HostName = name; 
            OnPropertyChanged(nameof(HostName));
            OnPropertyChanged(nameof(IsHostNameValid));
        }

        return false;
    }
}

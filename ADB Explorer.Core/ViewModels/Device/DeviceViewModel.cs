using ADB_Explorer.Models.Icons;

namespace ADB_Explorer.ViewModels;

public abstract class DeviceViewModel : ObservableObject
{
    #region Full properties

    private Device _device = null!;
    protected Device Device
    {
        get => _device;
        set => SetProperty(ref _device, value);
    }

    private bool _deviceSelected;
    public bool DeviceSelected
    {
        get => _deviceSelected;
        set => SetProperty(ref _deviceSelected, value);
    }

    public string IpAddress
    {
        get => Device.IpAddress;
        set => SetIpAddress(value);
    }

    #endregion

    #region Read only properties

    public string ID => Device.ID;

    public DeviceType Type => Device.Type;

    public bool IsRecovery => Device.Type is DeviceType.Recovery;

    public DeviceStatus Status => Device.Status;

    /// <summary>The device type's icon; null where the UI draws its own (WSA keeps a Windows-only glyph).</summary>
    public AppIcon? TypeIcon => Type switch
    {
        DeviceType.Local => null,
        DeviceType.Remote => AppIcon.RemoteDevice,
        DeviceType.Emulator => AppIcon.Robot,
        DeviceType.EmulatorPackage => AppIcon.Robot,
        DeviceType.Service when Device is ServiceDevice service && service.MdnsType is ServiceDevice.PairingMode.QrCode => AppIcon.QrCode,
        DeviceType.Service => AppIcon.PairingService,
        DeviceType.Recovery => AppIcon.RecoveryDevice,
        DeviceType.Sideload => AppIcon.Firmware,
        DeviceType.New => null,
        DeviceType.History => null,
        DeviceType.WSA => null,
        _ => throw new NotImplementedException(),
    };

    /// <summary>A pairing service that pairs by QR code; its type icon differs from code pairing.</summary>
    public bool IsQrCodeService => Device is ServiceDevice { MdnsType: ServiceDevice.PairingMode.QrCode };

    /// <summary>
    /// Specifies whether the <see cref="Device"/> is (still) a real device - not offline, and not New or History
    /// </summary>
    public virtual bool DeviceExists => Status is not DeviceStatus.Offline;

    public bool IsTestDevice { get; init; }

    public bool IsIpAddressValid => !string.IsNullOrWhiteSpace(IpAddress)
                                    && IpAddress.Count(c => c == '.') == 3
                                    && IpAddress.Split('.').Count(i => byte.TryParse(i, out _)) == 4;

    public bool IsDeviceConnectionInProgress => CoreData.Devices?.DeviceToConnect?.Equals(this) is true;

    public void NotifyConnectionProgress() => OnPropertyChanged(nameof(IsDeviceConnectionInProgress));

    #endregion

    public virtual string Tooltip { get; } = "";

    private DeviceViewModel(Devices? devicesObject = null)
    {
        devicesObject ??= CoreData.Devices;
        if (devicesObject is null)
            return;

        devicesObject.PropertyChanged += DevicesObject_PropertyChanged;
    }

    protected DeviceViewModel(Device? device, Devices? devicesObject = null) : this(devicesObject)
    {
        Device = device!;
    }

    private void DevicesObject_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Devices.DeviceToConnect))
        {
            OnPropertyChanged(nameof(IsDeviceConnectionInProgress));
        }
    }

    #region Public setters

    public bool SetIpAddress(string ipAddress = "")
    {
        if (IpAddress != ipAddress)
        {
            Device.IpAddress = ipAddress;
            OnPropertyChanged(nameof(IpAddress));
            OnPropertyChanged(nameof(IsIpAddressValid));

            return true;
        }

        return false;
    }

    public bool SetStatus(DeviceStatus status)
    {
        if (Status == status)
            return false;

        var previous = Status;
        Device.Status = status;

        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Tooltip));

        if (this is LogicalDeviceViewModel logical)
        {
            ShellCommands.DeviceCommands.Remove(ID);
            if (status is DeviceStatus.Ok)
                Task.Run(() => ShellCommands.FindCommands(ID));

            if (previous is DeviceStatus.Ok
                && logical.IsOpen
                && logical.Root is RootStatus.Enabled
                && CoreData.Settings.UnrootOnDisconnect is true)
                AdbService.Unroot(ID);

            logical.InvalidateRootStatus();
            logical.NotifyStatusCommands();
        }

        if (status is DeviceStatus.Offline)
            CoreData.DeviceActions.OnDeviceOffline(this);

        return true;
    }

    #endregion

    public static implicit operator bool(DeviceViewModel obj) => obj?.Device;
}

public abstract class PairingDeviceViewModel : DeviceViewModel
{
    #region Full properties

    private PairingDevice _device = null!;
    protected new PairingDevice Device
    {
        get => _device;
        set => SetProperty(ref _device, value);
    }

    public string PairingPort
    {
        get => Device.PairingPort;
        set => SetPairingPort(value);
    }

    public string PairingCode
    {
        get => Device.PairingCode;
        set => SetPairingCode(value);
    }

    #endregion

    #region Read only properties

    public bool IsPairingPortValid => !string.IsNullOrWhiteSpace(PairingPort)
                                  && ushort.TryParse(PairingPort, out ushort res)
                                  && res > 0;

    public bool IsPairingCodeValid => !string.IsNullOrWhiteSpace(PairingCode) && PairingCode.Length == 6;

    public virtual string PairingAddress => $"{IpAddress}:{PairingPort}";

    #endregion

    protected PairingDeviceViewModel(PairingDevice device, Devices? devicesObject) : base(device, devicesObject)
    {
        Device = device;
    }

    #region Public setters

    public bool SetPairingPort(string port = "")
    {
        if (Device.PairingPort != port)
        {
            Device.PairingPort = port;
            OnPropertyChanged(nameof(PairingPort));
            OnPropertyChanged(nameof(IsPairingPortValid));

            return true;
        }

        return false;
    }

    public bool SetPairingCode(string code = "")
    {
        if (Device.PairingCode != code)
        {
            Device.PairingCode = code;
            OnPropertyChanged(nameof(IsPairingCodeValid));

            return true;
        }

        return false;
    }

    #endregion
}

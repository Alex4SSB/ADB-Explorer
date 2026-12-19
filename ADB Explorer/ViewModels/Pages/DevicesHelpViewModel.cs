namespace ADB_Explorer.ViewModels.Pages;

/// <summary>A tip on the Devices page, shown until the user closes it.</summary>
public enum AppTip
{
    UsbAndWifi,
    Tour,
}

/// <summary>
/// The Devices page's help: a phone on USB that adb can't see, setting up a first phone, and tips.
/// </summary>
public partial class DevicesHelpViewModel : ObservableObject
{
    private const int WirelessDebuggingAndroidVersion = 11;

    private readonly HashSet<LogicalDeviceViewModel> _watched = [];
    private bool _attached;

    [ObservableProperty]
    public partial bool ShowsUnlistedPhone { get; private set; }

    [ObservableProperty]
    public partial string UnlistedTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string UnlistedMessage { get; private set; } = "";

    /// <summary>No phone at all: the page offers the setup guide.</summary>
    [ObservableProperty]
    public partial bool ShowsSetupCard { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTip))]
    public partial AppTip? Tip { get; private set; }

    [ObservableProperty]
    public partial string TipMessage { get; private set; } = "";

    [ObservableProperty]
    public partial string TipAction { get; private set; } = "";

    public bool ShowsTip => Tip is not null;

    public DevicesHelpViewModel()
    {
        UsbPhoneWatcher.Instance.PropertyChanged += (_, _) => App.SafeInvoke(Update);
        Data.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.ShowTips) or nameof(AppSettings.DismissedTips))
                App.SafeInvoke(Update);
        };

        Data.DevicesObjectCreated += (_, _) => App.SafeInvoke(AttachToDevices);
        AttachToDevices();
    }

    private void AttachToDevices()
    {
        if (_attached || Data.DevicesObject is null)
            return;

        _attached = true;
        Data.DevicesObject.UIList.CollectionChanged += (_, _) => App.SafeInvoke(Update);
        Update();
    }

    private void Update()
    {
        var devices = Data.DevicesObject?.LogicalDeviceViewModels.ToList() ?? [];
        WatchDevices(devices);

        var phone = UsbPhoneWatcher.Instance.Phone;
        ShowsUnlistedPhone = phone is not null;
        if (phone is not null)
        {
            UnlistedTitle = string.Format(Strings.Resources.S_UNLISTED_TITLE, phone.Name);
            UnlistedMessage = phone.Problem switch
            {
                UnlistedPhoneProblem.DebuggingOff => Strings.Resources.S_SETUP_USB_DEBUGGING_OFF,
                UnlistedPhoneProblem.DriverMissing => Strings.Resources.S_SETUP_USB_DRIVER_MISSING,
                _ => Strings.Resources.S_SETUP_USB_NOT_LISTED,
            };
        }

        ShowsSetupCard = phone is null && devices.Count == 0;

        UpdateTip(devices);
    }

    // A device's connections change without the list changing
    private void WatchDevices(List<LogicalDeviceViewModel> devices)
    {
        foreach (var device in devices.Where(_watched.Add))
        {
            device.PropertyChanged += Device_PropertyChanged;
        }

        foreach (var gone in _watched.Except(devices).ToList())
        {
            gone.PropertyChanged -= Device_PropertyChanged;
            _watched.Remove(gone);
        }
    }

    private void Device_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LogicalDeviceViewModel.HasUsbConnection)
            or nameof(LogicalDeviceViewModel.HasWifiConnection)
            or nameof(LogicalDeviceViewModel.Status)
            or nameof(LogicalDeviceViewModel.AndroidVersion))
        {
            App.SafeBeginInvoke(Update);
        }
    }

    private void UpdateTip(List<LogicalDeviceViewModel> devices)
    {
        Tip = null;

        // With no phone, the setup notice is the only one
        if (!Data.Settings.ShowTips || ShowsSetupCard)
            return;

        var single = SingleConnectionDevice(devices);
        if (single is not null && !IsDismissed(AppTip.UsbAndWifi))
        {
            Tip = AppTip.UsbAndWifi;
            TipMessage = string.Format(single.HasUsbConnection ? Strings.Resources.S_TIP_ADD_WIFI : Strings.Resources.S_TIP_ADD_USB, single.Name);
            TipAction = Strings.Resources.S_SETUP_FIX;
        }
        else if (Data.Settings.HasConnectedDevice && !Data.Settings.TourShown && !IsDismissed(AppTip.Tour))
        {
            Tip = AppTip.Tour;
            TipMessage = Strings.Resources.S_TIP_TOUR;
            TipAction = Strings.Resources.S_TOUR_START;
        }
    }

    // A phone on one connection only: the other one lets transfers use both.
    // Wireless debugging needs Android 11, so older phones on USB aren't told to add Wi-Fi.
    private static LogicalDeviceViewModel? SingleConnectionDevice(IEnumerable<LogicalDeviceViewModel> devices)
        => devices.FirstOrDefault(d => d.Status is DeviceStatus.Ok
                                       && d.ShowsConnectionIcons
                                       && (d.HasWifiConnection && !d.HasUsbConnection
                                           || d.HasUsbConnection && !d.HasWifiConnection && d.AndroidVersion >= WirelessDebuggingAndroidVersion));

    private static bool IsDismissed(AppTip tip) => Data.Settings.DismissedTips.Contains(tip.ToString());

    [RelayCommand]
    private void OpenSetupGuide() => NewUserHelp.ShowSetupGuide();

    [RelayCommand]
    private void TipAct()
    {
        if (Tip is AppTip.UsbAndWifi)
        {
            var device = SingleConnectionDevice(Data.DevicesObject?.LogicalDeviceViewModels ?? []);

            // Wireless debugging needs turning on first; USB debugging already is
            if (device?.HasUsbConnection is true)
                NewUserHelp.ShowSetupGuide(SetupStep.Debugging, SetupConnection.Wifi);
            else
                NewUserHelp.ShowSetupGuide(SetupStep.ConnectUsb, SetupConnection.Usb);
        }
        else if (Tip is AppTip.Tour)
        {
            NewUserHelp.StartTour();
            Update();
        }
    }

    [RelayCommand]
    private void DismissTip()
    {
        if (Tip is not { } tip)
            return;

        // A new list, so the setting raises its change
        Data.Settings.DismissedTips = [.. Data.Settings.DismissedTips, tip.ToString()];
    }
}

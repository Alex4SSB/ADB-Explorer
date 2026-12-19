using Wpf.Ui.Controls;

namespace ADB_Explorer.Controls;

public enum SetupStep
{
    Connection,
    DeveloperOptions,
    Debugging,
    ConnectUsb,
    ConnectWifi,
    Done,
}

public enum SetupConnection
{
    Both,
    Usb,
    Wifi,
}

public sealed record PhoneMakerItem(PhoneMaker Maker, string Name);

/// <summary>
/// Walks a new user through Developer options, USB / wireless debugging and the first connection.
/// The connect steps watch the device list and move on once the phone shows up.
/// </summary>
[ObservableObject]
public partial class SetupGuidePanel : UserControl
{
    private static readonly Uri GoogleUsbDriverUrl = new("https://developer.android.com/studio/run/win-usb");
    private static readonly Uri OemUsbDriversUrl = new("https://developer.android.com/studio/run/oem-usb");

    private ContentDialog? _host;
    private bool _isMakerChosen;
    private bool _isDetectingMaker;

    public static List<PhoneMakerItem> Makers { get; } =
        [.. Enum.GetValues<PhoneMaker>().Select(m => new PhoneMakerItem(m, PhoneMakers.DisplayName(m)))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepNumber), nameof(CanGoBack), nameof(IsLastStep), nameof(ShowsNext),
        nameof(IsConnectionStep), nameof(IsDeveloperOptionsStep), nameof(IsDebuggingStep),
        nameof(IsConnectUsbStep), nameof(IsConnectWifiStep))]
    public partial SetupStep CurrentStep { get; private set; }

    public bool IsConnectionStep => CurrentStep is SetupStep.Connection;

    public bool IsDeveloperOptionsStep => CurrentStep is SetupStep.DeveloperOptions;

    public bool IsDebuggingStep => CurrentStep is SetupStep.Debugging;

    public bool IsConnectUsbStep => CurrentStep is SetupStep.ConnectUsb;

    public bool IsConnectWifiStep => CurrentStep is SetupStep.ConnectWifi;

    /// <summary>The first step moves on by picking a connection.</summary>
    public bool ShowsNext => CurrentStep is not SetupStep.Connection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesUsb), nameof(UsesWifi), nameof(StepCount), nameof(StepNumber))]
    public partial SetupConnection Connection { get; set; } = SetupConnection.Both;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BuildNumberPath), nameof(DeveloperOptionsPath), nameof(IsXiaomi))]
    public partial PhoneMakerItem SelectedMaker { get; set; } = Makers[0];

    /// <summary>The adb-related state of a phone on USB, shown on the USB step.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDriverHelp), nameof(ShowsRestartAdb))]
    public partial string UsbStatus { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsUsbConnected { get; private set; }

    [ObservableProperty]
    public partial bool IsWifiConnected { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DoneText))]
    public partial string ConnectedName { get; private set; } = "";

    public string DoneText => string.IsNullOrEmpty(ConnectedName)
        ? Strings.Resources.S_SETUP_DONE_PENDING
        : string.Format(Strings.Resources.S_SETUP_DONE_TEXT, ConnectedName);

    /// <summary>The connection the phone doesn't use yet, suggested on the last step.</summary>
    [ObservableProperty]
    public partial string OtherConnectionTip { get; private set; } = "";

    /// <summary>Set when the user picked Take the tour, for the caller to start it once the dialog is gone.</summary>
    public bool StartTourRequested { get; private set; }

    public bool UsesUsb => Connection is not SetupConnection.Wifi;

    public bool UsesWifi => Connection is not SetupConnection.Usb;

    public string BuildNumberPath => PhoneMakers.BuildNumberPath(SelectedMaker.Maker);

    public string DeveloperOptionsPath => PhoneMakers.DeveloperOptionsPath(SelectedMaker.Maker);

    public bool IsXiaomi => SelectedMaker.Maker is PhoneMaker.Xiaomi;

    public bool ShowsDriverHelp => UsbPhoneWatcher.Instance.Phone?.Problem is UnlistedPhoneProblem.DriverMissing;

    public bool ShowsRestartAdb => UsbPhoneWatcher.Instance.Phone?.Problem is UnlistedPhoneProblem.NotListed;

    public int StepCount => Steps.Count;

    public int StepNumber => Steps.IndexOf(CurrentStep) + 1;

    public bool CanGoBack => CurrentStep is not SetupStep.Connection and not SetupStep.Done;

    public bool IsLastStep => CurrentStep is SetupStep.Done;

    private List<SetupStep> Steps
    {
        get
        {
            List<SetupStep> steps = [SetupStep.Connection, SetupStep.DeveloperOptions, SetupStep.Debugging];
            if (UsesUsb)
                steps.Add(SetupStep.ConnectUsb);

            if (UsesWifi)
                steps.Add(SetupStep.ConnectWifi);

            steps.Add(SetupStep.Done);
            return steps;
        }
    }

    public SetupGuidePanel(SetupStep startStep = SetupStep.Connection, SetupConnection connection = SetupConnection.Both)
    {
        DetectMaker();
        Connection = connection;
        CurrentStep = startStep;

        InitializeComponent();
        DataContext = this;

        UsbPhoneWatcher.Instance.PropertyChanged += Watcher_PropertyChanged;
        if (Data.DevicesObject is not null)
            Data.DevicesObject.UIList.CollectionChanged += Devices_Changed;

        Unloaded += (_, _) =>
        {
            UsbPhoneWatcher.Instance.PropertyChanged -= Watcher_PropertyChanged;
            if (Data.DevicesObject is not null)
                Data.DevicesObject.UIList.CollectionChanged -= Devices_Changed;
        };

        UpdateConnectionState();
    }

    public void Attach(ContentDialog host) => _host = host;

#if DEBUG
    /// <summary>For the debug pipe: shows a step without going through the ones before it.</summary>
    internal void ShowStep(SetupStep step) => CurrentStep = step;
#endif

    private void Watcher_PropertyChanged(object? sender, PropertyChangedEventArgs e) => App.SafeInvoke(() =>
    {
        DetectMaker();
        UpdateConnectionState();
    });

    // The phone on USB picks the maker, until the user picks one
    private void DetectMaker()
    {
        if (_isMakerChosen)
            return;

        var maker = UsbPhoneWatcher.Instance.Phone?.Maker ?? UsbPhoneWatcher.Instance.PluggedInMaker ?? PhoneMaker.Other;

        _isDetectingMaker = true;
        SelectedMaker = Makers.First(m => m.Maker == maker);
        _isDetectingMaker = false;
    }

    partial void OnSelectedMakerChanged(PhoneMakerItem value)
    {
        if (!_isDetectingMaker)
            _isMakerChosen = true;
    }

    private void Devices_Changed(object? sender, NotifyCollectionChangedEventArgs e) => App.SafeInvoke(UpdateConnectionState);

    private void UpdateConnectionState()
    {
        var online = Data.DevicesObject?.LogicalDeviceViewModels
            .Where(d => d.Status is DeviceStatus.Ok)
            .ToList() ?? [];

        var usbDevice = online.FirstOrDefault(d => d.HasUsbConnection);
        var wifiDevice = online.FirstOrDefault(d => d.HasWifiConnection);
        IsUsbConnected = usbDevice is not null;
        IsWifiConnected = wifiDevice is not null;
        ConnectedName = (usbDevice ?? wifiDevice)?.Name ?? "";

        UsbStatus = DescribeUsb();

        // Wireless debugging needs Android 11
        if (IsUsbConnected && !IsWifiConnected && usbDevice?.AndroidVersion >= 11)
            OtherConnectionTip = string.Format(Strings.Resources.S_TIP_ADD_WIFI, ConnectedName);
        else if (IsWifiConnected && !IsUsbConnected)
            OtherConnectionTip = string.Format(Strings.Resources.S_TIP_ADD_USB, ConnectedName);
        else
            OtherConnectionTip = "";

        // The phone showing up is the step's goal, so the guide moves on by itself
        if (CurrentStep is SetupStep.ConnectUsb && IsUsbConnected
            || CurrentStep is SetupStep.ConnectWifi && IsWifiConnected)
        {
            GoNext();
        }
    }

    private string DescribeUsb()
    {
        if (IsUsbConnected)
            return Strings.Resources.S_SETUP_USB_CONNECTED;

        if (Data.DevicesObject?.LogicalDeviceViewModels.Any(d => d.HasUsbConnection && d.Status is DeviceStatus.Unauthorized) is true)
            return Strings.Resources.S_HINT_UNAUTHORIZED;

        return UsbPhoneWatcher.Instance.Phone?.Problem switch
        {
            UnlistedPhoneProblem.DebuggingOff => Strings.Resources.S_SETUP_USB_DEBUGGING_OFF,
            UnlistedPhoneProblem.DriverMissing => Strings.Resources.S_SETUP_USB_DRIVER_MISSING,
            UnlistedPhoneProblem.NotListed => Strings.Resources.S_SETUP_USB_NOT_LISTED,
            _ => Strings.Resources.S_SETUP_USB_WAITING,
        };
    }

    private void GoNext()
    {
        var steps = Steps;
        var index = steps.IndexOf(CurrentStep);

        // A step that's already done (the phone is connected) is skipped
        do
        {
            index++;
        }
        while (index < steps.Count - 1
               && (steps[index] is SetupStep.ConnectUsb && IsUsbConnected
                   || steps[index] is SetupStep.ConnectWifi && IsWifiConnected));

        if (index < steps.Count)
            CurrentStep = steps[index];
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (IsLastStep)
            _host?.Hide(ContentDialogResult.Primary);
        else
            GoNext();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        var steps = Steps;
        var index = steps.IndexOf(CurrentStep);
        if (index > 0)
            CurrentStep = steps[index - 1];
    }

    private void Connection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ButtonBase { CommandParameter: SetupConnection connection })
        {
            Connection = connection;
            GoNext();
        }
    }

    private void Tour_Click(object sender, RoutedEventArgs e)
    {
        StartTourRequested = true;
        _host?.Hide(ContentDialogResult.Primary);
    }

    // The pairing cards are on the Devices page, which the dialog covers
    private void PairNow_Click(object sender, RoutedEventArgs e)
    {
        _host?.Hide(ContentDialogResult.Secondary);
        Data.RequestNavigation(new(Navigation.SpecialLocation.Devices));
    }

    private void DriverLink_Click(object sender, RoutedEventArgs e)
    {
        var url = SelectedMaker.Maker is PhoneMaker.Google ? GoogleUsbDriverUrl : OemUsbDriversUrl;
        Network.OpenUrl(url.ToString(), Data.RuntimeSettings.DefaultBrowserPath);
    }

    private void RestartAdb_Click(object sender, RoutedEventArgs e) => Task.Run(() => AdbService.KillAdbServer(restart: true));
}

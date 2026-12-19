using Wpf.Ui;
using Wpf.Ui.Controls;

namespace ADB_Explorer.Services;

/// <summary>
/// The phone setup guide and the tour: offers the guide once on a fresh install that finds no phone,
/// and remembers whether a phone has ever connected.
/// </summary>
public static class NewUserHelp
{
    // How long a fresh install waits for a phone before offering the guide
    private static readonly TimeSpan FirstRunGrace = TimeSpan.FromSeconds(6);

    private static bool _isFreshInstall;
    private static bool _attached;
    private static bool _isGuideOpen;

    /// <summary>Raised when the tour should start; the main window runs it.</summary>
    public static event EventHandler? TourRequested;

    public static void Start()
    {
        _isFreshInstall = Data.Settings.LastVersion == "0.0.0";

        Data.DevicesObjectCreated += (_, _) => App.SafeInvoke(AttachToDevices);
        AttachToDevices();
    }

    private static void AttachToDevices()
    {
        if (_attached || Data.DevicesObject is null)
            return;

        _attached = true;
        Data.DevicesObject.UIList.CollectionChanged += (_, _) => App.SafeBeginInvoke(TrackConnection);
        TrackConnection();

        if (_isFreshInstall && !Data.Settings.SetupGuideOffered)
            _ = OfferOnFirstRunAsync();
    }

    private static void TrackConnection()
    {
        if (Data.Settings.HasConnectedDevice || Data.DevicesObject is null)
            return;

        if (Data.DevicesObject.LogicalDeviceViewModels.Any(d => d.Status is DeviceStatus.Ok))
            Data.Settings.HasConnectedDevice = true;
    }

    private static async Task OfferOnFirstRunAsync()
    {
        await Task.Delay(FirstRunGrace);

        App.SafeInvoke(() =>
        {
            if (Data.Settings.SetupGuideOffered)
                return;

            Data.Settings.SetupGuideOffered = true;

            var anyDevice = Data.DevicesObject?.LogicalDeviceViewModels.Any() is true
                            || Data.DevicesObject?.HistoryDeviceViewModels.Any() is true;

            if (!Data.Settings.HasConnectedDevice && !anyDevice)
                ShowSetupGuide();
        });
    }

    /// <summary>Opens the guide, at the step that fits a phone adb can't see, if there is one.</summary>
    public static async void ShowSetupGuide(SetupStep? step = null, SetupConnection connection = SetupConnection.Both)
    {
        if (_isGuideOpen)
            return;

        _isGuideOpen = true;
        Data.Settings.SetupGuideOffered = true;

        try
        {
            step ??= UsbPhoneWatcher.Instance.Phone?.Problem switch
            {
                UnlistedPhoneProblem.DebuggingOff => SetupStep.DeveloperOptions,
                UnlistedPhoneProblem.DriverMissing or UnlistedPhoneProblem.NotListed => SetupStep.ConnectUsb,
                _ => SetupStep.Connection,
            };

            var panel = new SetupGuidePanel(step.Value, connection);
            var dialog = new ContentDialog
            {
                Title = Strings.Resources.S_SETUP_TITLE,
                Content = panel,
                PrimaryButtonText = "",
                SecondaryButtonText = "",
                CloseButtonText = Strings.Resources.S_BUTTON_CLOSE,
                DialogMaxWidth = 560,
                FlowDirection = Data.RuntimeSettings.IsRTL ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            };

            panel.Attach(dialog);

            await App.Services
                .GetRequiredService<IContentDialogService>()
                .ShowAsync(dialog, CancellationToken.None);

            if (panel.StartTourRequested)
                StartTour();
        }
        finally
        {
            _isGuideOpen = false;
        }
    }

    public static void StartTour()
    {
        Data.Settings.TourShown = true;
        TourRequested?.Invoke(null, EventArgs.Empty);
    }
}

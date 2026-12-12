using Microsoft.Extensions.Hosting;

namespace ADB_Explorer.Services;

/// <summary>Runs Core's <see cref="DevicePoller"/> for the Windows app while it's up.</summary>
public class DevicePollingService : BackgroundService
{
    // The app opens on the Devices page
    private static readonly WpfDevicePoller Poller = new() { IsDevicesPage = true };

    public DevicePollingService()
    {
        Data.CurrentPage.PropertyChanged += (s, e) =>
        {
            Poller.IsDevicesPage = Data.CurrentPage.Value == typeof(DevicesPage);
        };
    }

    // The host starts on the UI thread, which the polls must not run on
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(() => Poller.RunAsync(stoppingToken), stoppingToken);

    /// <inheritdoc cref="DevicePoller.RefreshDevices"/>
    public static void RefreshDevices(CancellationToken cancellationToken)
    {
        if (Data.DevicesObject is not null)
            Poller.RefreshDevices(cancellationToken);
    }

    /// <summary>What only the Windows app does around the shared poll: WSA, its device list setup and drive refresh.</summary>
    private sealed class WpfDevicePoller() : DevicePoller(null!)
    {
        // The devices object is made only once ADB is valid, after the poller
        protected override Devices Devices => Data.DevicesObject;

        protected override MdnsService? Mdns => Data.MdnsService;

        protected override LogicalDeviceViewModel? ActiveDevice => Data.ActiveDevice;

        protected override bool CanPoll => !App.IsShuttingDown
            && !Data.RuntimeSettings.IsPollingStopped
            && AdbHelper.CurrentAdbState.Status is AdbStatus.Valid
            && Data.DevicesObject is not null;

        protected override void ShowDevices(List<LogicalDeviceViewModel> devices) => DeviceHelper.DeviceListSetup(devices);

        protected override void OnDevicesPolled(IReadOnlyList<DeviceSnapshot> snapshots)
        {
            DeviceHelper.RefreshEmulatorPackageVisibility();

            if (Data.Settings.EnableWsa)
                DeviceHelper.ConnectWsaDevice();
        }

        protected override void OnDevicesPagePolled() => DeviceHelper.UpdateWsaPkgStatus();

        protected override void PollDrives(CancellationToken cancellationToken)
        {
            if (Data.FileActions.IsDriveViewVisible)
                FileActionLogic.RefreshDrives(true, cancellationToken);
        }

        protected override void OnPollFailed(Exception e)
        {
#if !DEPLOY
            DebugLog.PrintLine($"Device polling failed: {e.Message}");
#endif
        }
    }
}

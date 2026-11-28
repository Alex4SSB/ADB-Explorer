using Microsoft.Extensions.Hosting;

namespace ADB_Explorer.Services;

public class DevicePollingService : BackgroundService
{
    private static bool _isDevicesPage = true;

    private static int pollingInterval => _isDevicesPage ? 500 : 2000;

    public DevicePollingService()
    {
        Data.CurrentPage.PropertyChanged += (s, e) =>
        {
            _isDevicesPage = Data.CurrentPage.Value == typeof(DevicesPage);
        };
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested && !App.IsShuttingDown)
        {
            try
            {
                if (!Data.RuntimeSettings.IsPollingStopped
                    && AdbHelper.CurrentAdbState.Status is AdbHelper.AdbStatus.Valid
                    && Data.DevicesObject is not null)
                {
                    await PollAsync(stoppingToken);
                }

                await Task.Delay(pollingInterval, stoppingToken);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                // A single failed poll must not fault the background service, which would stop polling permanently
#if !DEPLOY
                DebugLog.PrintLine($"Device polling failed: {e.Message}");
#endif
                try
                {
                    await Task.Delay(pollingInterval, stoppingToken);
                }
                catch (OperationCanceledException) { }
            }
        }
    }

    private static Task PollAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || App.IsShuttingDown)
            return Task.CompletedTask;

        if (Data.Settings.PollDevices)
        {
            RefreshDevices(cancellationToken);
        }

        if (Data.Settings.PollBattery)
        {
            DeviceHelper.UpdateDevicesBatInfo(cancellationToken);
        }

        if (Data.FileActions.IsDriveViewVisible && Data.Settings.PollDrives)
        {
            FileActionLogic.RefreshDrives(true, cancellationToken);
        }

        return Task.CompletedTask;
    }

    public static void RefreshDevices(CancellationToken cancellationToken)
    {
        if (Data.DevicesObject is null)
            return;

        var snapshots = AdbService.GetDevices(cancellationToken)?.ToList();
        if (snapshots is null)
            return;

        ListDevices(snapshots);
        DeviceHelper.HandleEmulatorPostPoll(snapshots);

        if (Data.Settings.EnableWsa)
            DeviceHelper.ConnectWsaDevice();

        DeviceHelper.UpdateDevicesRootAccess();
        DeviceHelper.RecoverWifiTransports();

        if (!_isDevicesPage)
            return;

        Data.DevicesObject.UpdateLogicalIp();
        DeviceHelper.UpdateDevicesLinks();

        if (Data.MdnsService?.State is MdnsService.MdnsState.Running)
            DeviceHelper.ListServices(WiFiPairingService.GetServices(cancellationToken), cancellationToken);

        DeviceHelper.UpdateWsaPkgStatus();

        if (Data.Settings.EnableEmulatorDiscovery)
        {
            DeviceHelper.UpdateEmulatorPackages();
            DeviceHelper.UpdateEmulatorPackageStatus();
        }
    }

    private static void ListDevices(IEnumerable<DeviceSnapshot> snapshots)
    {
        if (snapshots is null)
            return;

        var list = snapshots.ToList();

        // A serial read late (its first read failed) regroups the devices even if the list itself is unchanged
        var serialsResolved = AdbService.ResolveRemoteSerials(list, CancellationToken.None);
        list = AdbService.ApplyLockStates(list, CancellationToken.None);
        if (!serialsResolved && !Data.DevicesObject.DevicesChanged(list))
            return;

        // Construct device VMs on the UI thread so InitDeviceDrives / CollectionViews stay dispatcher-affine.
        App.SafeInvoke(() =>
        {
            var deviceVMs = list.Select(s => new LogicalDeviceViewModel(LogicalDevice.From(s))).ToList();
            DeviceHelper.DeviceListSetup(deviceVMs);

            if (!Data.Settings.AutoRoot)
                return;

            foreach (var item in Data.DevicesObject.LogicalDeviceViewModels.Where(device => device.Root is RootStatus.Unchecked).ToList())
            {
                item.EnableRoot(true);
            }
        });
    }
}


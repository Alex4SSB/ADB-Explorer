namespace ADB_Explorer.Services;

/// <summary>
/// The device poll both apps run: devices, emulators, root and Wi-Fi state, battery and drives.
/// Each app shows the results through the abstract and virtual members.
/// </summary>
public abstract class DevicePoller(Devices devices)
{
    protected virtual Devices Devices { get; } = devices;

    /// <summary>Set while the Devices page shows: it polls faster, and lists pairing services, AVDs and link rates.</summary>
    public bool IsDevicesPage { get; set; }

    /// <summary>The service that finds pairing devices; null until it's set up.</summary>
    protected abstract MdnsService? Mdns { get; }

    /// <summary>The device whose battery is read every poll; the others' less often.</summary>
    protected virtual LogicalDeviceViewModel? ActiveDevice => Devices.Current;

    /// <summary>Whether to poll now; the loop keeps running while this is false.</summary>
    protected virtual bool CanPoll => true;

    private TimeSpan Interval => TimeSpan.FromMilliseconds(IsDevicesPage ? 500 : 2000);

    /// <summary>Polls until <paramref name="cancellationToken"/> is cancelled; one failed poll doesn't end it.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (CanPoll)
                    Poll(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                OnPollFailed(e);
            }

            try
            {
                // Never back on a UI thread that started the loop: polls block on adb
                await Task.Delay(Interval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Poll(CancellationToken cancellationToken)
    {
        if (CoreData.Settings.PollDevices)
            RefreshDevices(cancellationToken);

        if (CoreData.Settings.PollBattery)
            UpdateBattery(cancellationToken);

        if (CoreData.Settings.PollDrives)
            PollDrives(cancellationToken);
    }

    /// <summary>Lists devices and emulators, and on the Devices page pairing services; also what the page's refresh button runs.</summary>
    public void RefreshDevices(CancellationToken cancellationToken)
    {
        if (AdbService.GetDevices(cancellationToken)?.ToList() is not { } snapshots)
            return;

        ListDevices(snapshots, cancellationToken);

        EmulatorDiscovery.HandlePostPoll(Devices, snapshots);
        OnDevicesPolled(snapshots);

        UpdateRootAccess();
        RecoverWifiTransports();

        if (!IsDevicesPage)
        {
            Mdns?.StopFollowingServices();
            return;
        }

        Devices.UpdateLogicalIp();
        UpdateLinks();

        if (Mdns is { State: MdnsService.MdnsState.Running } mdns)
            _ = ServicePairing.ListServicesAsync(Devices, mdns, mdns.GetServices(cancellationToken), cancellationToken);

        if (CoreData.Settings.EnableEmulatorDiscovery)
        {
            EmulatorDiscovery.UpdatePackages(Devices);
            EmulatorDiscovery.UpdatePackageStatus(Devices);
        }

        OnDevicesPagePolled();
    }

    private void ListDevices(List<DeviceSnapshot> snapshots, CancellationToken cancellationToken)
    {
        // A serial read late (its first read failed) regroups the devices even if the list itself is unchanged
        var serialsResolved = AdbService.ResolveRemoteSerials(snapshots, cancellationToken);
        snapshots = AdbService.ApplyLockStates(snapshots, cancellationToken);
        if (!serialsResolved && !Devices.DevicesChanged(snapshots))
            return;

        // The view-models are made on the UI thread, where their collections live
        PlatformServices.Dispatcher.Invoke(() =>
        {
            ShowDevices([.. snapshots.Select(s => new LogicalDeviceViewModel(LogicalDevice.From(s)))]);

            if (!CoreData.Settings.AutoRoot)
                return;

            foreach (var device in Devices.LogicalDeviceViewModels.Where(device => device.Root is RootStatus.Unchecked).ToList())
                device.EnableRoot(true);
        });
    }

    /// <summary>Puts a changed device list in place, on the UI thread.</summary>
    protected abstract void ShowDevices(List<LogicalDeviceViewModel> devices);

    /// <summary>Called after each device poll, once emulators were matched to their AVDs.</summary>
    protected virtual void OnDevicesPolled(IReadOnlyList<DeviceSnapshot> snapshots) { }

    /// <summary>Called after a poll on the Devices page, once AVD packages were updated.</summary>
    protected virtual void OnDevicesPagePolled() { }

    /// <summary>Refreshes the open device's drives, when the app shows them.</summary>
    protected abstract void PollDrives(CancellationToken cancellationToken);

    protected virtual void OnPollFailed(Exception e) { }

    private DateTime _lastBatteryUpdate;

    /// <summary>The active device's battery every poll; the others' every few seconds, or every poll on the Devices page.</summary>
    private void UpdateBattery(CancellationToken cancellationToken)
    {
        var active = ActiveDevice;
        active?.UpdateBattery(cancellationToken);

        if (DateTime.Now - _lastBatteryUpdate <= AdbExplorerConst.BATTERY_UPDATE_INTERVAL && !IsDevicesPage)
            return;

        List<LogicalDeviceViewModel> others = [];
        PlatformServices.Dispatcher.Invoke(() => others = [.. Devices.LogicalDeviceViewModels.Where(device => device.ID != active?.ID)]);

        foreach (var device in others)
            device.UpdateBattery(cancellationToken);

        _lastBatteryUpdate = DateTime.Now;
    }

    /// <summary>Reads whether each device's shell is root, for devices not checked yet.</summary>
    private void UpdateRootAccess()
    {
        var toCheck = Devices.LogicalDeviceViewModels
            .Where(d => d.Status is DeviceStatus.Ok && d.Root is RootStatus.Unchecked && d.IsShellIdentityStale())
            .ToList();

        foreach (var device in toCheck)
        {
            var identity = AdbService.GetShellIdentity(device.ID);

            RootStatus status;
            if (identity?.IsRoot is true)
                status = RootStatus.Enabled;
            else if (Devices.RootDevices.Contains(device.ID))
                status = RootStatus.Disabled;
            else
                status = RootStatus.Unchecked;

            PlatformServices.Dispatcher.Invoke(() =>
            {
                device.SetShellIdentity(identity);
                device.SetRootStatus(status);
            });
        }
    }

    private int _linksRefreshing;

    /// <summary>Reads all devices' Wi-Fi rates and MTP state at once, off the poll; skipped while the previous round still runs.</summary>
    private void UpdateLinks()
    {
        if (Interlocked.Exchange(ref _linksRefreshing, 1) == 1)
            return;

        List<LogicalDeviceViewModel> devices = [];
        PlatformServices.Dispatcher.Invoke(() => devices = [.. Devices.LogicalDeviceViewModels]);

        Task.Run(() =>
        {
            try
            {
                Parallel.ForEach(devices, device =>
                {
                    device.RefreshWifiSpeeds();
                    device.RefreshMtp();
                });
            }
            finally
            {
                Volatile.Write(ref _linksRefreshing, 0);
            }
        });
    }

    /// <summary>Polls in a row a device has been on USB without the Wi-Fi transport it had, by serial.</summary>
    private readonly ConcurrentDictionary<string, int> _wifiMissedPolls = new();

    private readonly ConcurrentDictionary<string, DateTime> _wifiLastRecovery = new();

    // A transport can drop for a moment (roaming, sleep), so it gets a few polls to come back by itself
    private const int WifiPollsBeforeRecovery = 3;

    private static readonly TimeSpan WifiRecoveryRetryDelay = TimeSpan.FromMinutes(1);

    private int _wifiRecovering;

    /// <summary>
    /// Brings back Wi-Fi transports that vanished while the phone still has wireless debugging on: adb's mDNS discovery
    /// can stall and never report the service again. Connects by IP and port read over USB, so transfers keep running.
    /// </summary>
    private void RecoverWifiTransports()
    {
        if (Interlocked.Exchange(ref _wifiRecovering, 1) == 1)
            return;

        List<LogicalDeviceViewModel> devices = [];
        PlatformServices.Dispatcher.Invoke(() => devices = [.. Devices.LogicalDeviceViewModels]);

        Task.Run(() =>
        {
            try
            {
                foreach (var device in devices)
                    RecoverWifiTransport(device);
            }
            finally
            {
                Volatile.Write(ref _wifiRecovering, 0);
            }
        });
    }

    private void RecoverWifiTransport(LogicalDeviceViewModel device)
    {
        var key = device.SerialNumber;
        var usb = device.Connections.FirstOrDefault(c => c.Type is DeviceType.Local && c.Status is DeviceStatus.Ok);

        if (usb is null || !device.ExpectsWifi || device.Connections.Any(c => c.IsWifi && c.Status is DeviceStatus.Ok))
        {
            _wifiMissedPolls.TryRemove(key, out _);
            return;
        }

        if (_wifiMissedPolls.AddOrUpdate(key, 1, (_, polls) => polls + 1) < WifiPollsBeforeRecovery)
            return;

        if (_wifiLastRecovery.TryGetValue(key, out var last) && DateTime.Now - last < WifiRecoveryRetryDelay)
            return;

        _wifiLastRecovery[key] = DateTime.Now;

        if (AdbService.GetWirelessDebuggingAddress(usb.ID) is not var (ip, port))
            return;

        try
        {
            AdbService.ConnectNetworkDevice($"{ip}:{port}", CancellationToken.None);
        }
        catch (Exception)
        {
            // Wireless debugging may have just turned off, or the phone left the network; tried again later
        }
    }
}

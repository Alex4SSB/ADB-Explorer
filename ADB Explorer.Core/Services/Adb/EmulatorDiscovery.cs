namespace ADB_Explorer.Services;

/// <summary>
/// Lists the SDK's AVDs as launchable devices, tracks their launch, names running emulators by their AVD,
/// and powers emulators on. Called from each app's device polling, off the UI thread.
/// </summary>
public static class EmulatorDiscovery
{
    private static DateTime _lastAvdScan = DateTime.MinValue;

    private static string[] _cachedAvds = [];

    private static readonly HashSet<string> _poweredOn = [];

    private static readonly HashSet<string> _pendingPowerOn = [];

    /// <summary>Adds an AVD package per AVD in the SDK, rescanned every <see cref="AdbExplorerConst.EMULATOR_AVD_SCAN_INTERVAL"/>.</summary>
    public static void UpdatePackages(Devices devices)
    {
        if (!CoreData.Settings.EnableEmulatorDiscovery || !EmulatorHelper.IsAvailable())
        {
            if (devices.UIList.Any(d => d is EmulatorPackageDeviceViewModel && !d.IsTestDevice))
            {
                PlatformServices.Dispatcher.Invoke(() =>
                    devices.UIList.RemoveAll(d => d is EmulatorPackageDeviceViewModel && !d.IsTestDevice));
            }

            _lastAvdScan = DateTime.MinValue;
            _cachedAvds = [];
            return;
        }

        if (_lastAvdScan == DateTime.MinValue
            || DateTime.Now - _lastAvdScan >= AdbExplorerConst.EMULATOR_AVD_SCAN_INTERVAL)
        {
            _cachedAvds = EmulatorHelper.ListAvds();
            _lastAvdScan = DateTime.Now;
        }

        var packages = _cachedAvds.Select(avd => new EmulatorPackageDeviceViewModel(new(avd))).ToList();
        PlatformServices.Dispatcher.Invoke(() => devices.UpdateEmulatorPackages(packages));
    }

    /// <summary>A launched package can launch again once its emulator is online, or once booting timed out.</summary>
    public static void UpdatePackageStatus(Devices devices)
    {
        if (!CoreData.Settings.EnableEmulatorDiscovery)
            return;

        foreach (var package in devices.UIList.OfType<EmulatorPackageDeviceViewModel>().ToList())
        {
            if (package.LastLaunch == DateTime.MaxValue
                || DateTime.Now - package.LastLaunch < AdbExplorerConst.EMULATOR_LAUNCH_DELAY)
                continue;

            var online = devices.LogicalDeviceViewModels.Any(logical =>
                logical.Type is DeviceType.Emulator
                && logical.Status is not DeviceStatus.Offline
                && Devices.EmulatorMatchesPackage(logical, package));

            var timedOut = DateTime.Now - package.LastLaunch > AdbExplorerConst.EMULATOR_BOOT_TIMEOUT;

            if (package.Status is DeviceStatus.Unauthorized && (online || timedOut))
            {
                PlatformServices.Dispatcher.Invoke(() =>
                {
                    package.SetStatus(DeviceStatus.Ok);
                    package.SetLastLaunch(DateTime.MaxValue);
                });
            }
        }
    }

    /// <summary>Reads the AVD name of each running emulator, and powers on emulators that just appeared or are offline.</summary>
    public static void HandlePostPoll(Devices devices, IEnumerable<DeviceSnapshot> snapshots)
    {
        if (snapshots is null)
            return;

        var emulatorIds = snapshots.Where(s => s.Type is DeviceType.Emulator).Select(s => s.ID).ToHashSet();
        _poweredOn.RemoveWhere(id => !emulatorIds.Contains(id));
        _pendingPowerOn.RemoveWhere(id => !emulatorIds.Contains(id));

        UpdateAvdNames(devices);

        foreach (var snapshot in snapshots.Where(s => s.Type is DeviceType.Emulator))
        {
            if (snapshot.Status is DeviceStatus.Offline)
            {
                if (_pendingPowerOn.Add(snapshot.ID))
                    Task.Run(() => EmulatorHelper.EnsurePoweredOn(snapshot.ID));

                continue;
            }

            _pendingPowerOn.Remove(snapshot.ID);

            if (!_poweredOn.Add(snapshot.ID))
                continue;

            Task.Run(() => EmulatorHelper.EnsurePoweredOn(snapshot.ID));
        }
    }

    private static void UpdateAvdNames(Devices devices)
    {
        foreach (var device in devices.LogicalDeviceViewModels
            .Where(d => d.Type is DeviceType.Emulator && d.Status is not DeviceStatus.Offline && string.IsNullOrEmpty(d.AvdName))
            .ToList())
        {
            try
            {
                var name = device.GetAvdNameFromProps()
                    ?? EmulatorHelper.TryGetAvdNameFromEmuOrConsole(device.ID);
                if (!string.IsNullOrWhiteSpace(name))
                    PlatformServices.Dispatcher.Invoke(() => device.SetAvdName(name));
            }
            catch
            {
                // Emulator may not be ready yet
            }
        }

        AssignAvdNamesFromRecentLaunches(devices);
    }

    /// <summary>The only unnamed emulator online is the one just launched, when only one package was launched.</summary>
    private static void AssignAvdNamesFromRecentLaunches(Devices devices)
    {
        var onlineEmulators = devices.LogicalDeviceViewModels
            .Where(d => d.Type is DeviceType.Emulator && d.Status is not DeviceStatus.Offline && string.IsNullOrEmpty(d.AvdName))
            .ToList();

        if (onlineEmulators.Count != 1)
            return;

        var recentPackages = devices.UIList.OfType<EmulatorPackageDeviceViewModel>()
            .Where(p => p.LastLaunch != DateTime.MinValue
                && p.LastLaunch != DateTime.MaxValue
                && DateTime.Now - p.LastLaunch < AdbExplorerConst.EMULATOR_BOOT_TIMEOUT)
            .ToList();

        if (recentPackages.Count != 1)
            return;

        PlatformServices.Dispatcher.Invoke(() => onlineEmulators[0].SetAvdName(recentPackages[0].AvdName));
    }
}

using ADB_Explorer.Models;
using ADB_Explorer.Platform;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Polls adb for devices, the battery of each, and the open device's drives.</summary>
public sealed class DevicePolling(Devices devices)
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    // Drives and battery change slowly; poll them every few device polls
    private const int SlowPollEvery = 3;

    private int _tick;

    /// <summary>Raised on the UI thread after the open device's drives changed.</summary>
    public event Action? DrivesChanged;

    public MdnsService? Mdns { get; init; }

    /// <summary>Raised on the UI thread after emulators and AVD packages were updated, which can change what the page shows.</summary>
    public event Action? EmulatorsChanged;

    /// <summary>Set while the Devices page shows: only it lists the pairing services mDNS finds.</summary>
    public bool PollServices { get; set; }

    public void Start(CancellationToken cancellationToken) => _ = Task.Run(() => RunAsync(cancellationToken), cancellationToken);

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                // As the Windows app: with device polling off, the Devices page's refresh button lists them
                if (CoreData.Settings.PollDevices)
                    await RefreshDevicesAsync(cancellationToken);

                if (_tick++ % SlowPollEvery == 0)
                {
                    if (CoreData.Settings.PollBattery)
                        PollBattery(cancellationToken);

                    if (CoreData.Settings.PollDrives)
                        await PollDrivesAsync(devices.Current, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                // One failed poll must not end polling
                Console.Error.WriteLine($"Device polling failed: {e.Message}");
            }

            try
            {
                await Task.Delay(Interval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Lists devices, emulators and, on the Devices page, pairing services; once from the refresh button.</summary>
    public async Task RefreshDevicesAsync(CancellationToken cancellationToken)
    {
        var snapshots = PollDevices(cancellationToken);
        PollEmulators(snapshots, cancellationToken);

        if (PollServices && Mdns is { State: MdnsService.MdnsState.Running } mdns)
            await ServicePairing.ListServicesAsync(devices, mdns, WiFiPairingService.GetServices(cancellationToken), cancellationToken);
    }

    private List<DeviceSnapshot> PollDevices(CancellationToken cancellationToken)
    {
        var snapshots = AdbService.GetDevices(cancellationToken).ToList();
        var serialsResolved = AdbService.ResolveRemoteSerials(snapshots, cancellationToken);
        snapshots = AdbService.ApplyLockStates(snapshots, cancellationToken);
        if (!serialsResolved && !devices.DevicesChanged(snapshots))
            return snapshots;

        PlatformServices.Dispatcher.Invoke(() =>
            devices.UpdateDevices([.. snapshots.Select(s => new LogicalDeviceViewModel(LogicalDevice.From(s)))]));

        return snapshots;
    }

    /// <summary>As the Windows app: running emulators every poll, the SDK's AVDs only while the Devices page shows.</summary>
    private void PollEmulators(List<DeviceSnapshot> snapshots, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EmulatorDiscovery.HandlePostPoll(devices, snapshots);

        if (PollServices)
        {
            EmulatorDiscovery.UpdatePackages(devices);
            EmulatorDiscovery.UpdatePackageStatus(devices);
        }

        Dispatcher.UIThread.Post(() => EmulatorsChanged?.Invoke());
    }

    private void PollBattery(CancellationToken cancellationToken)
    {
        foreach (var device in devices.LogicalDeviceViewModels.Where(d => d.Status is DeviceStatus.Ok).ToList())
        {
            device.UpdateBattery(cancellationToken);
        }
    }

    /// <summary>Refreshes the device's drives now; also called when a device opens.</summary>
    public async Task PollDrivesAsync(LogicalDeviceViewModel? device, CancellationToken cancellationToken)
    {
        if (device is not { Status: DeviceStatus.Ok })
            return;

        // The virtual drives' counts, as the Windows app reads them with the drives
        var settings = CoreData.Settings;
        var counts = device.Type is not DeviceType.Recovery;
        var countRecycle = counts && settings.EnableRecycle;
        var countPackages = counts && settings.EnableApk;
        var result = await Task.Run(() => AdbService.GetDrives(device.ID,
                                                               device.Type,
                                                               cancellationToken,
                                                               countRecycle,
                                                               countPackages,
                                                               countPackages,
                                                               settings.ShowSystemPackages), cancellationToken);
        if (result is not { } poll)
            return;

        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (await device.UpdateDrives(poll.Drives))
                DrivesChanged?.Invoke();

            AdbService.ApplyVirtualDriveCounts(device, poll);

            // As the Windows app's InitDevice: maps /sdcard paths to the media database's, which thumbnails need
            if (device.Drives.FirstOrDefault(d => d.Type is AbstractDrive.DriveType.Internal)?.Drive is LogicalDrive internalDrive
                && string.IsNullOrEmpty(internalDrive.LinkTargetPath))
                internalDrive.UpdateInternalStorage(device.ID);
        });
    }
}

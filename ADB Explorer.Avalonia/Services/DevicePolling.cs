using ADB_Explorer.Models;
using ADB_Explorer.Platform.Linux;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Runs Core's <see cref="DevicePoller"/> for this app, and refreshes the open device's drives.</summary>
public sealed class DevicePolling(Devices devices) : DevicePoller(devices)
{
    /// <summary>Raised on the UI thread after the open device's drives changed.</summary>
    public event Action? DrivesChanged;

    /// <summary>Raised on the UI thread after a poll, which can change the emulators and AVD packages the Devices page shows.</summary>
    public event Action? EmulatorsChanged;

    public MdnsService? MdnsService { get; init; }

    protected override MdnsService? Mdns => MdnsService;

    public void Start(CancellationToken cancellationToken) => _ = Task.Run(() => RunAsync(cancellationToken), cancellationToken);

    /// <summary>The Devices page's refresh button: lists devices once, as with polling off.</summary>
    public Task RefreshDevicesAsync(CancellationToken cancellationToken) => Task.Run(() => RefreshDevices(cancellationToken), cancellationToken);

    protected override void ShowDevices(List<LogicalDeviceViewModel> list) => Devices.UpdateDevices(list);

    protected override void OnDevicesPolled(IReadOnlyList<DeviceSnapshot> snapshots) => Dispatcher.UIThread.Post(() => EmulatorsChanged?.Invoke());

    protected override void OnDevicesPagePolled()
    {
        UpdateSnapUsb();
        Dispatcher.UIThread.Post(() => EmulatorsChanged?.Invoke());
    }

    /// <summary>The snap interfaces adb needs for USB that aren't connected, as of the last poll of the Devices page.</summary>
    public IReadOnlyList<string> MissingSnapUsb { get; private set; } = [];

    /// <summary>Whether transfers run, which restarting adb would break.</summary>
    public Func<bool> IsTransferring { get; set; } = () => false;

    private long? _snapUsbCheckedAt;

    private bool _restartForSnapUsb;

    /// <summary>
    /// Asks snapd every few seconds until everything is connected, so the card goes away on its own.
    /// An adb server started without access never finds the phones, so each new permission restarts it.
    /// </summary>
    private void UpdateSnapUsb()
    {
        if (_restartForSnapUsb && !IsTransferring())
        {
            _restartForSnapUsb = false;
            AdbService.KillAdbServer(restart: true);
        }

        if (_snapUsbCheckedAt is { } last && (MissingSnapUsb.Count == 0 || Environment.TickCount64 - last < 2000))
            return;

        var missing = SnapInterfaces.MissingUsb();
        _restartForSnapUsb |= missing.Length < MissingSnapUsb.Count;
        MissingSnapUsb = missing;
        _snapUsbCheckedAt = Environment.TickCount64;
    }

    protected override void OnPollFailed(Exception e) => Console.Error.WriteLine($"Device polling failed: {e.Message}");

    // Drives show only in the explorer
    protected override void PollDrives(CancellationToken cancellationToken)
    {
        if (!IsDevicesPage)
            PollDrivesAsync(Devices.Current, cancellationToken).GetAwaiter().GetResult();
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

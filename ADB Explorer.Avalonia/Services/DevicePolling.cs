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

    public void Start(CancellationToken cancellationToken) => _ = Task.Run(() => RunAsync(cancellationToken), cancellationToken);

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                PollDevices(cancellationToken);

                if (_tick++ % SlowPollEvery == 0)
                {
                    if (CoreData.Settings.PollBattery)
                        PollBattery(cancellationToken);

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

    private void PollDevices(CancellationToken cancellationToken)
    {
        var snapshots = AdbService.GetDevices(cancellationToken).ToList();
        var serialsResolved = AdbService.ResolveRemoteSerials(snapshots, cancellationToken);
        snapshots = AdbService.ApplyLockStates(snapshots, cancellationToken);
        if (!serialsResolved && !devices.DevicesChanged(snapshots))
            return;

        PlatformServices.Dispatcher.Invoke(() =>
            devices.UpdateDevices([.. snapshots.Select(s => new LogicalDeviceViewModel(LogicalDevice.From(s)))]));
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

        var result = await Task.Run(() => AdbService.GetDrives(device.ID, device.Type, cancellationToken), cancellationToken);
        if (result is not { } poll)
            return;

        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (await device.UpdateDrives(poll.Drives))
                DrivesChanged?.Invoke();
        });
    }
}

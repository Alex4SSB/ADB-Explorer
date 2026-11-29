using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>The device view-models' requests to the UI, forwarded to the main window's view-model.</summary>
public sealed class AppDeviceActions : DeviceUiActions
{
    public event Action<LogicalDeviceViewModel>? DeviceBrowseRequested;

    /// <summary>A device to select, as when it connects; the page shown stays.</summary>
    public event Action<LogicalDeviceViewModel>? DeviceOpenRequested;

    public event Action<DriveViewModel>? DriveBrowseRequested;

    /// <summary>The window's dialogs, once it's shown.</summary>
    public Func<IUserPrompts?> Prompts { get; set; } = () => null;

    public override void OpenDevice(LogicalDeviceViewModel device) => DeviceOpenRequested?.Invoke(device);

    public override void BrowseDevice(LogicalDeviceViewModel device) => DeviceBrowseRequested?.Invoke(device);

    public override void BrowseDrive(DriveViewModel drive) => DriveBrowseRequested?.Invoke(drive);

    public override string? GetUsbLinkVersion(string serial)
        => OperatingSystem.IsLinux() ? ADB_Explorer.Platform.Linux.UsbLink.Version(serial) : null;

    public override void ApplyMountInfo(LogicalDeviceViewModel device)
        => _ = Task.Run(() => DriveMounts.Apply(device, CancellationToken.None));

    /// <summary>An emulator is killed, a Wi-Fi device disconnected; USB and mDNS connections stay, as adb holds them.</summary>
    public override DeviceAction RemoveDeviceCommand(DeviceViewModel device) => new(
        () => device.Type is DeviceType.Emulator
            || device is LogicalDeviceViewModel logical && logical.Connections.Any(c => c.Type is DeviceType.Remote),
        () => _ = RemoveDeviceAsync(device),
        device.Type is DeviceType.Emulator ? Strings.Resources.S_REM_EMU : Strings.Resources.S_REM_DEV);

    private async Task RemoveDeviceAsync(DeviceViewModel device)
    {
        if (device is not LogicalDeviceViewModel logical || Prompts() is not { } prompts)
            return;

        var emulator = device.Type is DeviceType.Emulator;
        var title = string.Format(emulator ? Strings.Resources.S_KILL_EMULATOR_TITLE : Strings.Resources.S_REM_DEVICE_TITLE, logical.Name);
        var message = emulator ? Strings.Resources.S_KILL_EMULATOR : Strings.Resources.S_REM_DEVICE;

        if (!await prompts.ConfirmAsync(title, message, Strings.Resources.S_REM_DEV))
            return;

        try
        {
            await Task.Run(() =>
            {
                if (emulator)
                {
                    AdbService.KillEmulator(device.ID);
                    return;
                }

                logical.ForgetWifi();

                foreach (var connection in logical.Connections.Where(c => c.Type is DeviceType.Remote).ToList())
                    AdbService.DisconnectNetworkDevice(connection.ID, CancellationToken.None);
            });
        }
        catch (Exception e)
        {
            await prompts.ShowMessageAsync(Strings.Resources.S_DISCONN_FAILED_TITLE, e.Message);
        }
    }

    public override DeviceAction ToggleRootDeviceCommand(LogicalDeviceViewModel device) => new(
        () => device.Root is not RootStatus.Forbidden
            && device.Status is DeviceStatus.Ok
            && device.Type is not DeviceType.Sideload and not DeviceType.Recovery,
        () => _ = ToggleRootAsync(device));

    private async Task ToggleRootAsync(LogicalDeviceViewModel device)
    {
        var enable = device.Root is not RootStatus.Enabled;
        await Task.Run(() => device.EnableRoot(enable));

        if (device.Root is RootStatus.Forbidden && Prompts() is { } prompts)
            await prompts.ShowMessageAsync(Strings.Resources.S_ROOT_FORBID_TITLE, Strings.Resources.S_ROOT_FORBID);
    }
}

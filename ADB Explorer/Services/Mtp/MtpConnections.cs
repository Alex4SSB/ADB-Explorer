using System.Runtime.CompilerServices;

namespace ADB_Explorer.Services;

/// <summary>
/// Each device's MTP connection beside its adb transports: not an adb transport, only a transfer lane.
/// Checked live, as phones differ in when they hide their storage (locked, USB mode).
/// </summary>
internal static class MtpConnections
{
    private sealed class Entry
    {
        public readonly Lock Lock = new();
        public MtpDevice? Mtp;
    }

    private static readonly ConditionalWeakTable<LogicalDeviceViewModel, Entry> Entries = [];

    /// <summary>Re-reads the device's MTP state and updates its view-model; the connection when it can transfer now. Blocks, so call it off the UI thread.</summary>
    public static MtpDevice? Refresh(LogicalDeviceViewModel device)
    {
        device.RefreshMtp();

        return Ready(device);
    }

    /// <summary>The MTP state, opening or dropping the connection as needed; called through <see cref="LogicalDeviceViewModel.RefreshMtp"/>.</summary>
    public static MtpState ReadState(LogicalDeviceViewModel device)
    {
        var entry = Entries.GetOrCreateValue(device);
        var usbSerial = device.Connections.FirstOrDefault(c => c.Type is DeviceType.Local && c.Status is DeviceStatus.Ok)?.ID;

        // Only on USB 3: on USB 2 MTP is no faster than adb, and it stalled and failed on a test phone, so it's neither used nor shown
        var usb3 = device.UsbVersion?.StartsWith('3') is true;

        lock (entry.Lock)
        {
            if (device.IsTestDevice || usbSerial is null || !usb3)
            {
                entry.Mtp?.Dispose();
                entry.Mtp = null;

                return MtpState.None;
            }

            if (entry.Mtp is null && MtpDevice.FindPnpId(usbSerial) is { } pnpId)
                entry.Mtp = MtpDevice.Open(pnpId);

            var state = entry.Mtp?.State() ?? MtpState.None;

            // The interface went away (unplugged, or another USB mode); it's looked up again next time
            if (state is MtpState.None)
            {
                entry.Mtp?.Dispose();
                entry.Mtp = null;
            }

            return state;
        }
    }

    private static MtpDevice? Ready(LogicalDeviceViewModel device)
    {
        if (device.MtpState is not MtpState.Ready || !Entries.TryGetValue(device, out var entry))
            return null;

        lock (entry.Lock)
            return entry.Mtp;
    }
}

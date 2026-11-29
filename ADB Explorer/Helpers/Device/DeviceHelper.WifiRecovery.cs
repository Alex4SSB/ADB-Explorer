namespace ADB_Explorer.Helpers;

public static partial class DeviceHelper
{
    /// <summary>Polls in a row a device has been on USB without the Wi-Fi transport it had, by serial.</summary>
    private static readonly ConcurrentDictionary<string, int> WifiMissedPolls = new();

    private static readonly ConcurrentDictionary<string, DateTime> WifiLastRecovery = new();

    // A transport can drop for a moment (roaming, sleep), so it gets a few polls to come back by itself
    private const int WifiPollsBeforeRecovery = 3;

    private static readonly TimeSpan WifiRecoveryRetryDelay = TimeSpan.FromMinutes(1);

    private static int _wifiRecovering;

    /// <summary>
    /// Brings back Wi-Fi transports that vanished while the phone still has wireless debugging on: adb's mDNS discovery
    /// can stall and never report the service again. Connects by IP and port read over USB - no server restart, so transfers keep running.
    /// </summary>
    public static void RecoverWifiTransports()
    {
        if (Interlocked.Exchange(ref _wifiRecovering, 1) == 1)
            return;

        // Snapshot on the UI thread, where the list changes
        List<LogicalDeviceViewModel> devices = [];
        App.SafeInvoke(() => devices = Data.DevicesObject.LogicalDeviceViewModels.ToList());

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

    private static void RecoverWifiTransport(LogicalDeviceViewModel device)
    {
        var key = device.SerialNumber;
        var usb = device.Connections.FirstOrDefault(c => c.Type is DeviceType.Local && c.Status is DeviceStatus.Ok);

        if (usb is null || !device.ExpectsWifi || device.Connections.Any(c => c.IsWifi && c.Status is DeviceStatus.Ok))
        {
            WifiMissedPolls.TryRemove(key, out _);
            return;
        }

        if (WifiMissedPolls.AddOrUpdate(key, 1, (_, polls) => polls + 1) < WifiPollsBeforeRecovery)
            return;

        if (WifiLastRecovery.TryGetValue(key, out var last) && DateTime.Now - last < WifiRecoveryRetryDelay)
            return;

        WifiLastRecovery[key] = DateTime.Now;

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

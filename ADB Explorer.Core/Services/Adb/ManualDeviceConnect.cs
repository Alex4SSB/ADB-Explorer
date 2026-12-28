using System.Net.Sockets;

namespace ADB_Explorer.Services;

/// <summary>Connects a device typed into the new-device card or saved as a history device, pairing it first when asked.</summary>
public static class ManualDeviceConnect
{
    public enum Failure { None, Pairing, Connection, Unreachable }

    /// <summary>What a plain TCP connection to a device's port found.</summary>
    public enum Reachability { Open, Refused, NoResponse }

    /// <summary>
    /// Windows retries a refused connection for 2 s before reporting it; this leaves room for that and for a phone in
    /// Wi-Fi power save, and is still far shorter than adb's own connect timeout.
    /// </summary>
    internal static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    /// <param name="Failed">The step that failed with an error to show; <see cref="Failure.None"/> on success or when pairing was turned on.</param>
    /// <param name="ConnectedAddress">The address connected, for the device list to select; empty when none.</param>
    public sealed record Result(bool Success, Failure Failed, string? Error, string ConnectedAddress)
    {
        public string? ErrorTitle => Failed switch
        {
            Failure.Pairing => Strings.Resources.S_PAIR_ERR_TITLE,
            Failure.Connection or Failure.Unreachable => Strings.Resources.S_FAILED_CONN_TITLE,
            _ => null,
        };
    }

    public static bool CanConnect(NewDeviceViewModel device)
    {
        if (!device.IsConnectPortValid)
            return false;

        if (!device.IsIpAddressValid && !device.IsHostNameValid)
            return false;

        return !device.IsPairingEnabled
               || (device.IsPairingCodeValid && device.IsPairingPortValid);
    }

    /// <summary>
    /// Pairs (when enabled) and connects <paramref name="device"/>, then saves it as a history device or updates the saved
    /// one. Each port is probed first: no answer fails fast, a refused connect port turns pairing on. Must start on the UI thread.
    /// </summary>
    public static async Task<Result> RunAsync(Devices devices, NewDeviceViewModel device)
    {
        devices.IsManualPairingInProgress = true;
        devices.CurrentNewDevice = device;

        try
        {
            var loopback = AdbExplorerConst.LOOPBACK_ADDRESSES.Contains(device.IpAddress);
            var host = string.IsNullOrEmpty(device.HostName) ? device.IpAddress : device.HostName;

            if (device.IsPairingEnabled)
            {
                if (!loopback && await ProbeAsync(host, device.PairingPort, ProbeTimeout) is Reachability.NoResponse)
                    return Unreachable(device.PairingAddress);

                var pairError = await Task.Run(() => Try(() => AdbService.PairNetworkDevice(device.PairingAddress, device.PairingCode, CancellationToken.None)));
                if (pairError is not null)
                    return new(false, Failure.Pairing, pairError, "");
            }

            if (!loopback)
            {
                var reach = await ProbeAsync(host, device.ConnectPort, ProbeTimeout);
                if (reach is Reachability.NoResponse)
                    return Unreachable(device.ConnectAddress);

                // Nothing listens there: TCP/IP debugging is off, or Wireless debugging moved to another port
                if (reach is Reachability.Refused && !device.IsPairingEnabled)
                    return TurnOnPairing(device);
            }

            var connectError = await Task.Run(() => Try(() => AdbService.ConnectNetworkDevice(device.ConnectAddress, CancellationToken.None)));
            if (connectError is not null && !loopback)
            {
                // The port answers, but adb won't connect: Wireless debugging on a PC it isn't paired with
                if (IsRefused(connectError, device.ConnectAddress) && !device.IsPairingEnabled)
                    return TurnOnPairing(device);

                return new(false, Failure.Connection, connectError, "");
            }

            return new(true, Failure.None, null, Remember(devices, device));
        }
        finally
        {
            devices.DeviceToConnect = null;
            devices.IsManualPairingInProgress = false;
        }
    }

    private static Result Unreachable(string address)
        => new(false, Failure.Unreachable, string.Format(Strings.Resources.S_DEVICE_UNREACHABLE, address), "");

    private static Result TurnOnPairing(NewDeviceViewModel device)
    {
        device.EnablePairing();
        return new(false, Failure.None, null, "");
    }

    /// <summary>
    /// Opens a TCP connection to <paramref name="host"/>:<paramref name="port"/> and closes it. Unlike ping, phones
    /// can't ignore it: a refusal comes back at once, while a missing or firewalled device doesn't answer at all.
    /// </summary>
    public static async Task<Reachability> ProbeAsync(string host, string port, TimeSpan timeout)
    {
        if (!int.TryParse(port, out var number))
            return Reachability.NoResponse;

        using var client = new TcpClient();
        using var cts = new CancellationTokenSource(timeout);

        try
        {
            await client.ConnectAsync(host, number, cts.Token);
            return Reachability.Open;
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionRefused)
        {
            return Reachability.Refused;
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException)
        {
            // Timed out, no route, or a host name that doesn't resolve
            return Reachability.NoResponse;
        }
    }

    private static string Remember(Devices devices, NewDeviceViewModel device)
    {
        if (device is HistoryDeviceViewModel history)
        {
            // The port may have been changed on the saved device
            if (CoreData.Settings.SaveDevices)
                devices.StoreHistoryDevices();

            return history.ConnectAddress;
        }

        if (AdbExplorerConst.LOOPBACK_ADDRESSES.Contains(device.IpAddress))
            return "";

        var address = device.ConnectAddress;
        if (CoreData.Settings.SaveDevices && !IsSaved(devices, device))
            devices.AddHistoryDevice(HistoryDeviceViewModel.FromNewDevice(device));

        device.ClearDevice();

        return address;
    }

    private static bool IsSaved(Devices devices, NewDeviceViewModel device)
        => devices.HistoryDeviceViewModels.Any(h => h.ConnectAddress == device.ConnectAddress);

    /// <summary>adb's refusal of an unpaired device; newer adb versions quote the address.</summary>
    internal static bool IsRefused(string error, string address)
        => error.Contains("failed to connect to " + address)
           || error.Contains($"failed to connect to '{address}'");

    /// <summary>Runs <paramref name="action"/>; the error's message, or null when there's none.</summary>
    internal static string? Try(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception e)
        {
            return e.Message;
        }
    }
}

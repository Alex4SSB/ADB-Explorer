namespace ADB_Explorer.Services;

/// <summary>Lists the pairing services adb's mDNS finds, and pairs them by code or by this PC's QR code.</summary>
public static class ServicePairing
{
    /// <summary>
    /// Updates the listed services from <paramref name="snapshots"/>, then pairs the phone that scanned
    /// <paramref name="mdns"/>'s QR code, if one shows up. Any thread: the list itself is updated on the UI thread.
    /// </summary>
    public static async Task ListServicesAsync(Devices devices, MdnsService mdns, IEnumerable<ServiceSnapshot> snapshots, CancellationToken cancellationToken)
    {
        if (snapshots is null || !devices.ServicesChanged(snapshots))
            return;

        devices.UpdateServices(snapshots.Select(s => new ServiceDeviceViewModel(ServiceDevice.From(s))));

        if (mdns.QrClass is not { } qr)
            return;

        var scanned = ScannedServices(devices.AllServices, qr.ServiceName);
        if (scanned.Any(service => service.IsPairingInProgress))
            return;

        foreach (var service in scanned)
        {
            if (await PairAsync(service, mdns, cancellationToken))
                return;
        }
    }

    /// <summary>
    /// The services of phones that scanned the QR code. A repeated scan can leave the old service listed and get a number
    /// on the new one's name, so the highest number comes first.
    /// </summary>
    internal static List<ServiceDeviceViewModel> ScannedServices(IEnumerable<ServiceDeviceViewModel> services, string qrName) =>
    [
        .. services
            .Where(service => service.ConnectionKind is ServiceConnectionKind.Pairing && service.MdnsType is ServiceDevice.PairingMode.QrCode)
            .Select(service => (Service: service, Mdns: DeviceParsing.SplitMdnsConflict(service.ID)))
            .Where(item => item.Mdns.Name == qrName)
            .OrderByDescending(item => item.Mdns.Number)
            .Select(item => item.Service),
    ];

    /// <summary>
    /// Pairs <paramref name="service"/> with its typed code, or with the shown QR code's password for the QR service, then
    /// connects the phone if adb doesn't by itself.
    /// </summary>
    /// <returns>Whether it was paired; a failed connection is only shown.</returns>
    public static async Task<bool> PairAsync(ServiceDeviceViewModel service, MdnsService? mdns, CancellationToken cancellationToken)
    {
        var code = service.MdnsType == ServiceDevice.PairingMode.QrCode
            ? mdns?.QrClass?.Password
            : service.PairingCode;

        if (string.IsNullOrEmpty(code) || service.IsPairingInProgress)
            return false;

        PlatformServices.Dispatcher.Invoke(service.BeginPairing);

        var success = false;
        string? error = null;
        string? connectError = null;

        try
        {
            await Task.Run(() => AdbService.PairNetworkDevice(service.ID, code, cancellationToken), cancellationToken);
            success = true;
            connectError = await ConnectAsync(service, mdns, cancellationToken);
        }
        catch (OperationCanceledException) { } // No error to show
        catch (Exception ex) when (success)
        {
            connectError = ex.Message;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            PlatformServices.Dispatcher.Invoke(() => service.EndPairing(success, error));
        }

        // The phone closes its pairing screen once paired, which takes the service's card away: a dialog shows this instead
        if (connectError is not null)
            PlatformServices.Dispatcher.Invoke(() => CoreData.DeviceActions.ShowConnectError(connectError));

        return success;
    }

    /// <summary>
    /// Waits for adb to connect the paired phone, as it does for services it knows. After
    /// <see cref="AdbExplorerConst.MDNS_FORCE_CONNECT_TIME"/>, connects by the same service name, so there's no second transport.
    /// </summary>
    /// <returns>The error to show, or null once connected.</returns>
    internal static Task<string?> ConnectAsync(ServiceDeviceViewModel paired, MdnsService? mdns, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < AdbExplorerConst.MDNS_CONNECT_SERVICE_TIMEOUT)
        {
            var found = mdns?.GetServices(cancellationToken) ?? WiFiPairingService.GetServices(cancellationToken);
            var services = ConnectServices(found, paired.ID, paired.IpAddress);
            if (IsConnected(AdbService.GetDevices(cancellationToken), services, paired.IpAddress))
                return null;

            if (elapsed.Elapsed >= AdbExplorerConst.MDNS_FORCE_CONNECT_TIME && services.Count > 0)
                return ManualDeviceConnect.Try(() => AdbService.ConnectNetworkDevice(services[0].ID + ConnectSuffix, cancellationToken));

            await Task.Delay(500, cancellationToken);
        }

        return Strings.Resources.S_PAIRED_NOT_CONNECTED;
    }, cancellationToken);

    private const string ConnectSuffix = "._adb-tls-connect._tcp";

    /// <summary>
    /// The connect services of the phone behind a pairing service, newest first. Pairing by code uses the phone's own name;
    /// pairing by QR code uses this PC's, which leaves the address.
    /// </summary>
    internal static List<ServiceSnapshot> ConnectServices(IEnumerable<ServiceSnapshot> services, string pairedId, string pairedAddress)
    {
        var pairedName = DeviceParsing.SplitMdnsConflict(pairedId).Name;

        return
        [
            .. services
                .Where(service => service.ConnectionKind is ServiceConnectionKind.Connect)
                .Select(service => (Service: service, Mdns: DeviceParsing.SplitMdnsConflict(service.ID)))
                .Where(item => item.Mdns.Name == pairedName || (pairedAddress != "" && item.Service.IpAddress == pairedAddress))
                .OrderByDescending(item => item.Mdns.Number)
                .Select(item => item.Service),
        ];
    }

    /// <summary>Whether adb has an online Wi-Fi transport to the phone, by one of its service names or its address.</summary>
    internal static bool IsConnected(IEnumerable<DeviceSnapshot> devices, List<ServiceSnapshot> services, string address)
        => devices.Any(device => device.Status is DeviceStatus.Ok
                                 && (services.Any(service => device.ID.StartsWith(service.ID + ConnectSuffix, StringComparison.Ordinal))
                                     || (device.Type is DeviceType.Remote && address != "" && device.IpAddress == address)));
}

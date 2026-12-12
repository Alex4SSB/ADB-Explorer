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

        var scanned = devices.AllServices.FirstOrDefault(service =>
            service.MdnsType == ServiceDevice.PairingMode.QrCode
            && service.ID == qr.ServiceName);

        if (scanned is { IsPairingInProgress: false })
            await PairAsync(scanned, qr.Password, cancellationToken);
    }

    /// <summary>Pairs <paramref name="service"/> with its typed code, or with <paramref name="qrPassword"/> for the QR service.</summary>
    public static async Task<bool> PairAsync(ServiceDeviceViewModel service, string? qrPassword, CancellationToken cancellationToken)
    {
        var code = service.MdnsType == ServiceDevice.PairingMode.QrCode
            ? qrPassword
            : service.PairingCode;

        if (string.IsNullOrEmpty(code) || service.IsPairingInProgress)
            return false;

        PlatformServices.Dispatcher.Invoke(service.BeginPairing);

        var success = false;
        string? error = null;

        try
        {
            await Task.Run(() => AdbService.PairNetworkDevice(service.ID, code, cancellationToken), cancellationToken);
            success = true;
        }
        catch (OperationCanceledException) { } // Not paired, and no error to show
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            PlatformServices.Dispatcher.Invoke(() => service.EndPairing(success, error));
        }

        return success;
    }
}

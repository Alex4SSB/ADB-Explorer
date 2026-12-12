namespace ADB_Explorer.Helpers;

public static partial class DeviceHelper
{
    public static Task<bool> PairService(ServiceDeviceViewModel service, CancellationToken cancellationToken)
        => ServicePairing.PairAsync(service, Data.MdnsService?.QrClass?.Password, cancellationToken);
}

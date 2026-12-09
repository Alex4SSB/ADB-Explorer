namespace ADB_Explorer.Helpers;

public static partial class DeviceHelper
{
    public static async void ListServices(IEnumerable<ServiceSnapshot> snapshots, CancellationToken cancellationToken)
        => await ServicePairing.ListServicesAsync(Data.DevicesObject, Data.MdnsService, snapshots, cancellationToken);

    public static Task<bool> PairService(ServiceDeviceViewModel service, CancellationToken cancellationToken)
        => ServicePairing.PairAsync(service, Data.MdnsService?.QrClass?.Password, cancellationToken);
}

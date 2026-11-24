namespace ADB_Explorer.Helpers;

/// <summary>Parsing of <c>adb devices</c> fields. The Windows app's <c>DeviceHelper</c> forwards to these.</summary>
/// <summary>Parsing of <c>adb devices</c> fields. The Windows app's <c>DeviceHelper</c> forwards to these.</summary>
public static class DeviceParsing
{
    public static DeviceStatus GetStatus(string status) => status switch
    {
        "device" or "recovery" or "sideload" => DeviceStatus.Ok,
        "offline" => DeviceStatus.Offline,
        "unauthorized" or "authorizing" => DeviceStatus.Unauthorized,
        _ => throw new NotImplementedException(),
    };


    public static DeviceType GetType(string id, string status)
    {
        if (status == "recovery")
            return DeviceType.Recovery;

        if (status == "sideload")
            return DeviceType.Sideload;

        if (id.Contains("._adb-tls-"))
            return DeviceType.Service;
        if (id.Contains(':'))
        {
            return AdbExplorerConst.LOOPBACK_ADDRESSES.Contains(id.Split(':')[0])
                ? DeviceType.WSA
                : DeviceType.Remote;
        }

        return id.Contains("emulator")
            ? DeviceType.Emulator
            : DeviceType.Local;
    }


    public static string ParseDeviceName(string model, string device)
    {
        var name = string.IsNullOrEmpty(model) ? device : model;

        return name.Replace('_', ' ');
    }
}

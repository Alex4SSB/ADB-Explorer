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

    /// <summary>Splits an mDNS name like <c>adb-SERIAL-xYz123 (2)</c> into the name and its conflict number, 1 when it has none.</summary>
    public static (string Name, int Number) SplitMdnsConflict(string id)
    {
        var match = AdbRegEx.RE_MDNS_CONFLICT().Match(id);
        if (!match.Success || !int.TryParse(match.Groups["Number"].Value, out var number))
            return (id, 1);

        return (id[..match.Index], number);
    }

    /// <summary>Extracts the serial from an mDNS name like <c>adb-SERIAL-xYz123._adb-tls-connect._tcp</c>.</summary>
    public static string ParseMdnsSerial(string id)
    {
        var baseId = id.Split('.')[0];
        if (!baseId.StartsWith("adb-", StringComparison.Ordinal))
            return baseId;

        var withoutPrefix = baseId["adb-".Length..];
        var lastDash = withoutPrefix.LastIndexOf('-');
        return lastDash > 0 ? withoutPrefix[..lastDash] : withoutPrefix;
    }
}

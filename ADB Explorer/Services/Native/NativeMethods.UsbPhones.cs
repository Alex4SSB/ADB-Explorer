namespace ADB_Explorer.Services;

/// <summary>A phone plugged in over USB, as Windows sees it, whether or not adb lists it.</summary>
/// <param name="Serial">The USB serial, which adb uses as the device ID; <see langword="null"/> when Windows made one up.</param>
/// <param name="Name">The model as the phone's MTP function names it, or <see langword="null"/>.</param>
/// <param name="HasAdbInterface">The phone exposes adb's USB interface, so USB debugging is on.</param>
/// <param name="AdbDriverProblem">That interface has no working driver.</param>
public sealed record UsbPhone(ushort VendorId, string? Serial, string? Name, bool HasAdbInterface, bool AdbDriverProblem, bool HasMtp);

public static partial class NativeMethods
{
    private const uint CM_DRP_DEVICEDESC = 0x01;
    private const uint CM_DRP_COMPATIBLEIDS = 0x03;
    private const uint CM_DRP_FRIENDLYNAME = 0x0D;
    private const uint DN_HAS_PROBLEM = 0x400;

    // adb's own interface: vendor class, subclass 0x42, protocol 1
    private const string ADB_COMPATIBLE_ID = @"USB\Class_ff&SubClass_42&Prot_01";
    private const string MTP_COMPATIBLE_ID = @"USB\MS_COMP_MTP";
    private const string STILL_IMAGE_COMPATIBLE_ID = @"USB\Class_06&SubClass_01&Prot_01";

    /// <summary>
    /// USB devices that are phones: either adb's interface is there, or an MTP function from an Android maker's vendor ID.
    /// </summary>
    public static List<UsbPhone> ListUsbPhones(Func<ushort, bool> isAndroidVendor)
    {
        List<UsbPhone> phones = [];

        try
        {
            if (CM_Get_Device_ID_List_SizeW(out var length, "USB", CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT) != CR_SUCCESS)
                return phones;

            var buffer = new char[length];
            if (CM_Get_Device_ID_ListW("USB", buffer, length, CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT) != CR_SUCCESS)
                return phones;

            foreach (var id in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (ReadUsbPhone(id, isAndroidVendor) is { } phone)
                    phones.Add(phone);
            }
        }
        catch (Exception)
        {
        }

        return phones;
    }

    private static UsbPhone? ReadUsbPhone(string deviceId, Func<ushort, bool> isAndroidVendor)
    {
        // Only device nodes, USB\VID_x&PID_y\INSTANCE; their functions add &MI_nn
        var segments = deviceId.Split('\\');
        if (segments.Length != 3)
            return null;

        var vidPid = segments[1].Split('&');
        if (vidPid.Length != 2
            || !vidPid[0].StartsWith("VID_", StringComparison.OrdinalIgnoreCase)
            || !ushort.TryParse(vidPid[0][4..], NumberStyles.HexNumber, null, out var vendorId)
            || CM_Locate_DevNodeW(out var devInst, deviceId, 0) != CR_SUCCESS)
        {
            return null;
        }

        bool hasAdb = false, adbProblem = false, hasMtp = false;
        string? name = null;

        // A single-function device carries the class IDs itself, a composite one on its children
        foreach (var node in DeviceAndChildren(devInst))
        {
            var compatible = ReadMultiString(node, CM_DRP_COMPATIBLEIDS);
            if (compatible.Contains(ADB_COMPATIBLE_ID, StringComparer.OrdinalIgnoreCase))
            {
                hasAdb = true;
                adbProblem |= HasProblem(node);
            }
            else if (compatible.Any(c => c.Equals(MTP_COMPATIBLE_ID, StringComparison.OrdinalIgnoreCase)
                                         || c.Equals(STILL_IMAGE_COMPATIBLE_ID, StringComparison.OrdinalIgnoreCase)))
            {
                hasMtp = true;
                name ??= ReadString(node, CM_DRP_FRIENDLYNAME) ?? ReadString(node, CM_DRP_DEVICEDESC);
            }
        }

        if (!hasAdb && !(hasMtp && isAndroidVendor(vendorId)))
            return null;

        // Without a serial descriptor Windows makes up an instance ID, such as 6&2a3b4c5d&0&1
        var serial = segments[2].Contains('&') ? null : segments[2];

        return new(vendorId, serial, name, hasAdb, adbProblem, hasMtp);
    }

    private static IEnumerable<uint> DeviceAndChildren(uint devInst)
    {
        yield return devInst;

        if (CM_Get_Child(out var child, devInst, 0) != CR_SUCCESS)
            yield break;

        do
        {
            yield return child;
        }
        while (CM_Get_Sibling(out child, child, 0) == CR_SUCCESS);
    }

    private static bool HasProblem(uint devInst)
        => CM_Get_DevNode_Status(out var status, out _, devInst, 0) == CR_SUCCESS && (status & DN_HAS_PROBLEM) != 0;

    private static string[] ReadMultiString(uint devInst, uint property)
    {
        var bytes = ReadProperty(devInst, property);
        if (bytes is null)
            return [];

        return Encoding.Unicode.GetString(bytes).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static string? ReadString(uint devInst, uint property)
    {
        var bytes = ReadProperty(devInst, property);
        if (bytes is null)
            return null;

        var value = Encoding.Unicode.GetString(bytes).TrimEnd('\0').Trim();
        return value.Length > 0 ? value : null;
    }

    private static byte[]? ReadProperty(uint devInst, uint property)
    {
        uint size = 0;
        CM_Get_DevNode_Registry_Property_Bytes(devInst, property, out _, null, ref size, 0);
        if (size == 0)
            return null;

        var buffer = new byte[size];
        if (CM_Get_DevNode_Registry_Property_Bytes(devInst, property, out _, buffer, ref size, 0) != CR_SUCCESS)
            return null;

        return buffer;
    }

    [LibraryImport("cfgmgr32.dll")]
    private static partial int CM_Get_Child(out uint child, uint devInst, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial int CM_Get_Sibling(out uint sibling, uint devInst, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial int CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_Registry_PropertyW")]
    private static partial int CM_Get_DevNode_Registry_Property_Bytes(uint devInst, uint property, out uint regDataType, [Out] byte[]? buffer, ref uint length, uint flags);
}

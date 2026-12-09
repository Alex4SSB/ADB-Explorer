using Windows.Management.Deployment;

namespace ADB_Explorer.Helpers;

public static partial class DeviceHelper
{
    public static void ConnectWsaDevice()
    {
        if (Data.DevicesObject.UIList.OfType<WsaPkgDeviceViewModel>().Any(wsa => wsa.Status is not DeviceStatus.Unauthorized))
            return;

        if (Data.DevicesObject.LogicalDeviceViewModels.Any(dev => dev.Type is DeviceType.WSA && dev.Status is not DeviceStatus.Offline))
            return;

        var wsaPid = GetWsaPid();
        if (wsaPid is null)
            return;

        var wsaIp = Network.GetWsaIp();
        if (wsaIp is null)
            return;

        var retCode = AdbService.ExecuteCommand("cmd.exe",
                                                "/C",
                                                out string stdout,
                                                out _,
                                                Encoding.UTF8,
                                                CancellationToken.None, "\"netstat", "-nao", "|", "findstr", $"{wsaPid.Value}\"");

        if (retCode != 0)
            return;

        var match = AdbRegEx.RE_NETSTAT_TCP_SOCK().Match(stdout);
        if (match.Groups?.Count < 2)
            return;

        var netstatIp = match.Groups["IP"].Value;
        Data.DevicesObject.WsaPort = match.Groups["Port"].Value;
        if (!AdbExplorerConst.LOOPBACK_ADDRESSES.Contains(netstatIp))
            return;

        Data.DevicesObject.CurrentNewDevice = new(new())
        {
            IpAddress = AdbExplorerConst.WIN_LOOPBACK_ADDRESS,
            ConnectPort = Data.DevicesObject.WsaPort,
        };
        Data.DevicesObject.CurrentNewDevice.ConnectCommand.Execute();
    }

    public static int? GetWsaPid() =>
        Process.GetProcessesByName(AdbExplorerConst.WSA_PROCESS_NAME).FirstOrDefault()?.Id;

    private static bool IsWsaInstalled()
    {
        try
        {
            return new PackageManager().FindPackagesForUser("")?
                .Any(pkg => pkg.DisplayName.Contains(AdbExplorerConst.WSA_PACKAGE_NAME))
                is true;
        }
        catch
        {
            return false;
        }
    }

    public static void UpdateWsaPkgStatus()
    {
        if (!Data.Settings.EnableWsa)
            return;

        var wsa = Data.DevicesObject.UIList.OfType<WsaPkgDeviceViewModel>().FirstOrDefault();
        if (wsa is null)
            return;

        if (Data.DevicesObject.LogicalDeviceViewModels.Any(dev => dev.Type is DeviceType.WSA && dev.Status is not DeviceStatus.Offline))
            return;

        if (wsa.LastLaunch == DateTime.MaxValue || DateTime.Now - wsa.LastLaunch < AdbExplorerConst.WSA_LAUNCH_DELAY)
            return;

        DeviceStatus newStatus;
        var oldStatus = wsa.Status;

        if (oldStatus is DeviceStatus.Unauthorized && DateTime.Now - wsa.LastLaunch > AdbExplorerConst.WSA_CONNECT_TIMEOUT)
        {
            if (wsa.LastLaunch == DateTime.MinValue)
            {
                wsa.SetLastLaunch();
                return;
            }

            newStatus = DeviceStatus.Ok;
            wsa.SetLastLaunch(DateTime.MaxValue);
        }
        else
        {
            if (GetWsaPid() is not null)
                newStatus = DeviceStatus.Unauthorized;
            else if (IsWsaInstalled())
                newStatus = DeviceStatus.Ok;
            else
                newStatus = DeviceStatus.Offline;
        }

        if (newStatus != oldStatus)
        {
            App.SafeInvoke(() => wsa.SetStatus(newStatus));
        }
    }

    public static void UpdateEmulatorPackages() => EmulatorDiscovery.UpdatePackages(Data.DevicesObject);

    public static void UpdateEmulatorPackageStatus() => EmulatorDiscovery.UpdatePackageStatus(Data.DevicesObject);

    public static void HandleEmulatorPostPoll(IEnumerable<DeviceSnapshot> snapshots)
    {
        EmulatorDiscovery.HandlePostPoll(Data.DevicesObject, snapshots);

        RefreshEmulatorPackageVisibility();
    }

    private static bool[] _lastEmulatorPackageVisibility = [];

    /// <summary>A launch package hides once its logical emulator is online and named, which
    /// is a property change, not a UIList change - so the view must be refreshed explicitly.</summary>
    private static void RefreshEmulatorPackageVisibility()
    {
        App.SafeInvoke(() =>
        {
            if (Data.DevicesObject is not { } devices)
                return;

            var visibility = devices.UIList.OfType<EmulatorPackageDeviceViewModel>()
                .Select(pkg => EvaluateDevicePredicate(pkg, devices))
                .ToArray();

            if (visibility.SequenceEqual(_lastEmulatorPackageVisibility))
                return;

            _lastEmulatorPackageVisibility = visibility;
            App.Services.GetService<DevicesViewModel>()?.EmulatorDevicesView?.Refresh();
        });
    }
}

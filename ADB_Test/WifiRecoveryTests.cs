using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace ADB_Test;

[TestClass]
public class WifiRecoveryTests
{
    private static readonly char Sep = AdbExplorerConst.ADB_UNIT_SEP;

    private const string Inet = "47: wlan0: <BROADCAST,MULTICAST,UP,LOWER_UP> mtu 1500 qdisc mq state UP group default qlen 3000\n    inet 192.0.2.10/24 brd 192.0.2.255 scope global wlan0\n";

    // Header, then: adbd listening on 43945 (0xABA9) as shell (2000), an app listening as uid 10123, a connection (01), adb tcpip on 5555 (0x15B3)
    private const string ProcNetTcp =
        "  sl  local_address                         remote_address                        st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode\n" +
        "   0: 00000000000000000000000000000000:ABA9 00000000000000000000000000000000:0000 0A 00000000:00000000 00:00000000 00000000  2000        0 1001 1 0000000000000000 100 0 0 10 0\n" +
        "   1: 00000000000000000000000000000000:1F90 00000000000000000000000000000000:0000 0A 00000000:00000000 00:00000000 00000000 10123        0 1002 1 0000000000000000 100 0 0 10 0\n" +
        "   2: 0000000000000000FFFF00000A0200C0:ABA9 0000000000000000FFFF00000B0200C0:C350 01 00000000:00000000 00:00000000 00000000     0        0 1003 1 0000000000000000 20 4 30 10 -1\n" +
        "   0: 00000000:15B3 00000000:0000 0A 00000000:00000000 00:00000000 00000000     0        0 1004 1 0000000000000000 100 0 0 10 0\n";

    private static string Output(string enabled, string tlsPort, string inet = Inet, string tcp = ProcNetTcp)
        => $"{enabled}\n{Sep}\n{tlsPort}\n{Sep}\n{inet}{Sep}\n{tcp}";

    [TestMethod]
    public void TlsPortProperty_IsUsed()
        => Assert.AreEqual(("192.0.2.10", 37000), AdbService.ParseWirelessDebuggingAddress(Output("1", "37000")));

    [TestMethod]
    public void EmptyTlsPortProperty_FallsBackToAdbdListeningPort()
        => Assert.AreEqual(("192.0.2.10", 43945), AdbService.ParseWirelessDebuggingAddress(Output("1", "")));

    [TestMethod]
    public void OnlyTcpip5555_IsStillUsed()
    {
        var tcp = string.Join('\n', ProcNetTcp.Split('\n').Where(l => !l.Contains(":ABA9 0000")));

        Assert.AreEqual(("192.0.2.10", 5555), AdbService.ParseWirelessDebuggingAddress(Output("1", "", tcp: tcp)));
    }

    [TestMethod]
    public void WirelessDebuggingOff_IsNull()
        => Assert.IsNull(AdbService.ParseWirelessDebuggingAddress(Output("0", "37000")));

    [TestMethod]
    public void NoWifiAddress_IsNull()
        => Assert.IsNull(AdbService.ParseWirelessDebuggingAddress(Output("1", "37000", inet: "")));

    /// <summary>Live: reads the address over USB (ADBX_SPEED_SERIAL) and finds it among the online transports.</summary>
    [TestMethod]
    public void Live_AddressMatchesWifiTransport()
    {
        var serial = Environment.GetEnvironmentVariable("ADBX_SPEED_SERIAL");
        if (string.IsNullOrEmpty(serial))
        {
            Assert.Inconclusive("Set ADBX_SPEED_SERIAL to a phone on USB with wireless debugging on.");
            return;
        }

        AdbService.VerifyAdbVersion(AdbExplorerConst.ADB_PROCESS);
        var address = AdbService.GetWirelessDebuggingAddress(serial);
        Assert.IsNotNull(address);

        var (ip, port) = address.Value;
        AdbService.ConnectNetworkDevice($"{ip}:{port}", default);

        var online = new AdvancedSharpAdbClient.AdbClient().GetDevices().Where(d => d.State is AdvancedSharpAdbClient.Models.DeviceState.Online);
        Assert.IsTrue(online.Any(d => d.Serial == $"{ip}:{port}"), "The address didn't connect");
    }
}

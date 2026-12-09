using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace ADB_Test;

[TestClass]
public class ManualDeviceConnectTests
{
    [TestMethod]
    [DataRow("failed to connect to 192.0.2.10:5555")]
    [DataRow("failed to connect to '192.0.2.10:5555': Connection refused")]
    public void RefusedConnection_IsRecognized_QuotedOrNot(string error)
        => Assert.IsTrue(ManualDeviceConnect.IsRefused(error, "192.0.2.10:5555"));

    [TestMethod]
    public void OtherErrors_AreNotRefusals()
    {
        Assert.IsFalse(ManualDeviceConnect.IsRefused("failed to connect to '192.0.2.11:5555': Connection refused", "192.0.2.10:5555"));
        Assert.IsFalse(ManualDeviceConnect.IsRefused("failed to authenticate to 192.0.2.10:5555", "192.0.2.10:5555"));
    }

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(500);

    [TestMethod]
    public async Task Probe_ListeningPort_IsOpen()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port.ToString();
            Assert.AreEqual(ManualDeviceConnect.Reachability.Open, await ManualDeviceConnect.ProbeAsync("127.0.0.1", port, ProbeTimeout));
        }
        finally
        {
            listener.Stop();
        }
    }

    [TestMethod]
    public async Task Probe_ClosedPort_IsRefused()
    {
        // A port freed right after the system picked it, so nothing listens there
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port.ToString();
        listener.Stop();

        // Windows retries a refused connection for 2 s before reporting it; Linux reports it at once
        var timeout = TimeSpan.FromMilliseconds(2300);
        Assert.AreEqual(ManualDeviceConnect.Reachability.Refused, await ManualDeviceConnect.ProbeAsync("127.0.0.1", port, timeout));
    }

    [TestMethod]
    [Timeout(1100)]
    public async Task Probe_AddressWithNoDevice_HasNoResponse_WithinTheTimeout()
    {
        // 192.0.2.0/24 is reserved for documentation and never routed
        Assert.AreEqual(ManualDeviceConnect.Reachability.NoResponse, await ManualDeviceConnect.ProbeAsync("192.0.2.10", "5555", ProbeTimeout));
    }

    [TestMethod]
    public void PairingQr_Modules_MatchTheEncodedPayload()
    {
        var qr = new MdnsService.PairingQrClass();
        var rows = MdnsService.PairingQrClass.CreateData(qr.PairingString).ModuleMatrix;

        StringAssert.StartsWith(qr.PairingString, $"WIFI:T:ADB;S:{qr.ServiceName};P:");
        Assert.AreEqual(rows.Count, qr.Modules.GetLength(0));
        Assert.AreEqual(rows.Count, qr.Modules.GetLength(1));

        for (int y = 0; y < rows.Count; y++)
        {
            for (int x = 0; x < rows.Count; x++)
                Assert.AreEqual(rows[y][x], qr.Modules[y, x], $"module {y},{x}");
        }
    }

    [TestMethod]
    public void SavedDevice_IsNotMatched_ByAnUnreadAddress()
    {
        var saved = new HistoryDeviceViewModel(new HistoryDevice("192.0.2.10", "5555"));

        Assert.IsFalse(Devices.IsHistoryAddress(saved, ""));
        Assert.IsFalse(Devices.IsHistoryAddress(saved, null));
        Assert.IsFalse(Devices.IsHistoryAddress(saved, "192.0.2.11"));
        Assert.IsTrue(Devices.IsHistoryAddress(saved, "192.0.2.10"));
    }

    [TestMethod]
    public void SavedHostName_IsMatched()
    {
        var saved = new HistoryDeviceViewModel(new HistoryDevice { HostName = "phone.local", ConnectPort = "5555" });

        Assert.IsTrue(Devices.IsHistoryAddress(saved, "phone.local"));
        Assert.IsFalse(Devices.IsHistoryAddress(saved, ""));
    }
}

using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ADB_Test;

/// <summary>Names, addresses, pairing choices and diagnostics of Wi-Fi debugging, without adb.</summary>
[TestClass]
public class WifiDebuggingTests
{
    private const string Name = "adb-SERIALABC-QXjCrW";
    private const string QrName = "adbexplorer-Ab3dEf7hIj";
    private const string Address = "192.0.2.92";

    private static ServiceSnapshot[] ParseServices(string output)
        => [.. AdbRegEx.RE_MDNS_SERVICE().Matches(output).Select(ServiceSnapshot.Parse).Where(s => s)];

    private static DeviceSnapshot[] ParseDevices(string output)
        => [.. AdbRegEx.RE_DEVICE_NAME().Matches(output).Select(DeviceSnapshot.Parse)];

    private static ServiceSnapshot Service(string id, ServiceConnectionKind kind = ServiceConnectionKind.Connect, string address = Address)
        => ServiceSnapshot.Create(id, address, "37000", kind);

    // ── mDNS backend ────────────────────────────────────────────────────

    [TestMethod]
    [DataRow("33.0.3", true)]
    [DataRow("35.0.1", true)]
    [DataRow("35.0.2", false)]
    [DataRow("37.0.0", false)]
    [DataRow("37.0.1", false)]
    [DataRow(null, false)]
    public void Openscreen_ForcedOnlyWhereMdnsNeedsIt(string version, bool forced)
        => Assert.AreEqual(forced, AdbService.NeedsOpenscreen(version is null ? null : new Version(version)));

    // ── Names with a conflict number ────────────────────────────────────

    [TestMethod]
    [DataRow(Name, Name, 1)]
    [DataRow(Name + " (2)", Name, 2)]
    [DataRow(QrName + " (13)", QrName, 13)]
    [DataRow("Phone (2) copy", "Phone (2) copy", 1)]
    public void SplitMdnsConflict_SeparatesTheNumber(string id, string name, int number)
        => Assert.AreEqual((name, number), DeviceParsing.SplitMdnsConflict(id));

    [TestMethod]
    [DataRow(Name + " (2)")]
    [DataRow(Name + " (2)._adb-tls-connect._tcp")]
    public void ParseMdnsSerial_IgnoresTheNumber(string id)
        => Assert.AreEqual("SERIALABC", DeviceParsing.ParseMdnsSerial(id));

    [TestMethod]
    public void NumberedService_KeepsItsWholeName()
    {
        var service = ParseServices($"List of discovered mdns services\r\n{Name} (2)\t_adb-tls-pairing._tcp\t{Address}:41011\r\n\r\n").Single();

        Assert.AreEqual($"{Name} (2)", service.ID);
        Assert.AreEqual(Address, service.IpAddress);
        Assert.AreEqual("41011", service.Port);
    }

    [TestMethod]
    public void NumberedTransport_IsListedWithTheOthers()
    {
        var devices = ParseDevices("List of devices attached\r\n"
            + $"{Name} (2)._adb-tls-connect._tcp device product:p model:Phone_A device:a transport_id:1\r\n"
            + "SERIALABC              device product:p model:Phone_B device:b transport_id:2\r\n"
            + $"{Address}:5555       offline transport_id:3\r\n\r\n");

        CollectionAssert.AreEqual(new[] { $"{Name} (2)._adb-tls-connect._tcp", "SERIALABC", $"{Address}:5555" }, devices.Select(d => d.ID).ToArray());
        Assert.AreEqual(DeviceType.Service, devices[0].Type);
        Assert.AreEqual("Phone A", devices[0].Name);
        Assert.AreEqual(DeviceStatus.Offline, devices[2].Status);
    }

    [TestMethod]
    [DataRow("SERIALABC", "SERIALABC")]
    [DataRow(Address + ":5555", Address + ":5555")]
    [DataRow(Name + " (2)._adb-tls-connect._tcp", "\"" + Name + " (2)._adb-tls-connect._tcp\"")]
    public void QuoteDeviceId_OnlyWithSpaces(string id, string argument)
        => Assert.AreEqual(argument, AdbService.QuoteDeviceId(id));

    [TestMethod]
    public void NameWithAQuote_IsntListed()
        => Assert.IsEmpty(ParseServices($"a\" b\t_adb-tls-pairing._tcp\t{Address}:41011\n"));

    // ── Addresses ───────────────────────────────────────────────────────

    [TestMethod]
    [DataRow("")]
    [DataRow("2001:db8::1")]
    public void ServiceWithoutIpv4_IsListed(string address)
    {
        var service = ParseServices($"{Name}\t_adb-tls-pairing._tcp\t{address}:37991\n").Single();

        Assert.AreEqual(address, service.IpAddress);
        Assert.AreEqual("37991", service.Port);
    }

    // ── Pairing ─────────────────────────────────────────────────────────

    [TestMethod]
    public void ScannedServices_NewestFirst_OnlyThisQrCode()
    {
        var services = new[]
        {
            Service(QrName, ServiceConnectionKind.Pairing),
            Service($"{QrName} (10)", ServiceConnectionKind.Pairing),
            Service($"{QrName} (2)", ServiceConnectionKind.Pairing),
            Service("adbexplorer-0ther00000", ServiceConnectionKind.Pairing),
            Service(Name, ServiceConnectionKind.Pairing),
        }.Select(s => new ServiceDeviceViewModel(ServiceDevice.From(s)));

        var scanned = ServicePairing.ScannedServices(services, QrName).Select(s => s.ID).ToArray();

        CollectionAssert.AreEqual(new[] { $"{QrName} (10)", $"{QrName} (2)", QrName }, scanned);
    }

    [TestMethod]
    [DataRow(Name, Address, DisplayName = "By name and address")]
    [DataRow(Name + " (3)", "", DisplayName = "By name")]
    [DataRow(QrName, Address, DisplayName = "By address, paired with a QR code")]
    public void ConnectServices_FindsThePairedPhone(string pairedId, string pairedAddress)
    {
        var found = ServicePairing.ConnectServices(
        [
            Service(Name),
            Service($"{Name} (2)"),
            Service("adb-0THER-AbCdEf", address: "192.0.2.93"),
            Service(Name, ServiceConnectionKind.Pairing),
        ], pairedId, pairedAddress);

        CollectionAssert.AreEqual(new[] { $"{Name} (2)", Name }, found.Select(s => s.ID).ToArray());
    }

    [TestMethod]
    public void ConnectServices_UnknownAddressesDontMatch()
        => Assert.IsEmpty(ServicePairing.ConnectServices([Service(Name, address: "")], QrName, ""));

    [TestMethod]
    [DataRow(Name + "._adb-tls-connect._tcp device", true)]
    [DataRow(Address + ":37000 device", true)]
    [DataRow(Name + "._adb-tls-connect._tcp offline", false)]
    [DataRow("adb-0THER-AbCdEf._adb-tls-connect._tcp device", false)]
    [DataRow("SERIALABC device", false, DisplayName = "On USB")]
    public void IsConnected_NeedsAnOnlineWifiTransport(string line, bool connected)
        => Assert.AreEqual(connected, ServicePairing.IsConnected(ParseDevices($"{line} transport_id:1\n"), [Service(Name)], Address));

    // ── Following the server ────────────────────────────────────────────

    private static byte[] Field(int number, byte[] content) => [(byte)(number << 3 | 2), .. Varint(content.Length), .. content];

    private static byte[] Field(int number, string text) => Field(number, Encoding.UTF8.GetBytes(text));

    private static byte[] Varint(int value)
    {
        List<byte> bytes = [];
        for (; value > 0x7F; value >>= 7)
            bytes.Add((byte)(value & 0x7F | 0x80));

        return [.. bytes, (byte)value];
    }

    /// <summary>A service as adb 37 sends it, with the fields the app skips.</summary>
    private static byte[] Entry(int kind, string name, string ipv4, string ipv6, int port)
    {
        byte[] service =
        [
            .. Field(1, name),
            .. Field(2, "_adb-tls-connect._tcp"),
            .. ipv4 == "" ? [] : Field(4, ipv4),
            .. ipv6 == "" ? [] : Field(5, ipv6),
            6 << 3, .. Varint(port),
            .. Field(11, "ADB_SECURE_SERVICE_VERSION=1"),
        ];

        return Field(kind, Field(1, service));
    }

    [TestMethod]
    public void Tracker_ReadsBothKindsAndAddresses()
    {
        var services = MdnsTracker.Parse([
            .. Entry(1, "plain", Address, "", 5555),
            .. Entry(2, $"{Name} (2)", Address, "fe80:0:0:0:0:0:1234:5678", 37990),
            .. Entry(3, QrName, "", "fe80:0:0:0:0:0:1234:5678", 41011)]);

        Assert.HasCount(2, services);
        Assert.AreEqual(ServiceSnapshot.Create($"{Name} (2)", Address, "37990", ServiceConnectionKind.Connect), services[0]);
        Assert.AreEqual(ServiceSnapshot.Create(QrName, "fe80:0:0:0:0:0:1234:5678", "41011", ServiceConnectionKind.Pairing), services[1]);
        Assert.AreEqual(ServiceDevice.PairingMode.QrCode, services[1].MdnsType);
    }

    [TestMethod]
    public void Tracker_EmptyOrCutMessage_DoesntThrow()
    {
        Assert.IsEmpty(MdnsTracker.Parse([]));

        var message = Entry(2, Name, Address, "", 37990);
        for (var length = 0; length < message.Length; length++)
            MdnsTracker.Parse(message.AsSpan(0, length));
    }

    // ── Diagnostics ─────────────────────────────────────────────────────

    private const string ServerStatus = "usb_backend: NATIVE\r\nmdns_backend: LIBADBMDNS\r\nversion: \"37.0.1\"\r\n"
        + "executable_absolute_path: \"C:\\\\Users\\\\user\\\\adb.exe\"\r\nkeystore_path: \"C:\\\\Users\\\\user\\\\.android\"\r\nmdns_enabled: true\r\n";

    [TestMethod]
    public void Summary_NamesTheBackend()
    {
        Assert.AreEqual("adb 37.0.1 (libadbmdns)", WifiDiagnostics.Summary(new(37, 0, 1), WifiDiagnostics.ParseServerStatus(ServerStatus)));
        Assert.AreEqual("adb 33.0.3", WifiDiagnostics.Summary(new(33, 0, 3), []));
    }

    [TestMethod]
    public void Report_HasCountsButNothingPersonal()
    {
        var report = WifiDiagnostics.FormatReport(MdnsService.MdnsState.Running,
                                                  WifiDiagnostics.ParseServerStatus(ServerStatus),
                                                  [Service($"{Name} (2)"), Service(QrName, ServiceConnectionKind.Pairing, "")],
                                                  ParseDevices($"SERIALABC device transport_id:1\n{Address}:5555 offline transport_id:2\n"),
                                                  savedDevices: 3);

        Assert.Contains("server mdns_backend: LIBADBMDNS", report);
        Assert.Contains("0 pairing by code, 1 by QR code, 1 to connect", report);
        Assert.Contains("without IPv4: 1, with a conflict number: 1", report);
        Assert.Contains("Saved devices: 3", report);

        foreach (var personal in new[] { "SERIALABC", Address, QrName, "Users", ".android" })
            Assert.DoesNotContain(personal, report);
    }
}

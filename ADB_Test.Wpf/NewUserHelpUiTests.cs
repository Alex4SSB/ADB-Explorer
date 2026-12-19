#nullable enable

using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ADB_Test;

/// <summary>
/// The phone setup guide and the Devices page's tips, in the Debug build of the WPF app, off screen, with a phone on USB.
/// Run: set ADB_EXPLORER_UI_TESTS=1, build ADB Explorer in Debug, then dotnet test --filter NewUserHelpUiTests
/// </summary>
[TestClass]
[DoNotParallelize]
public class NewUserHelpUiTests
{
    // The phone lists in about 2 s
    private static readonly TimeSpan DeviceTimeout = TimeSpan.FromSeconds(15);

    // The dialog opens in a frame or two
    private static readonly TimeSpan DialogTimeout = TimeSpan.FromSeconds(3);

    // The USB scan waits 2.5 s for adb to settle
    private static readonly TimeSpan UsbScanTimeout = TimeSpan.FromSeconds(5);

    private static DebugApp? _app;
    private static string? _serial;
    private static string _adb = "adb";
    private static string? _skipReason;

    public TestContext TestContext { get; set; } = null!;

    private static DebugApp App => _app!;

    [ClassInitialize]
    public static void ClassInitialize(TestContext _)
    {
        if (Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS") != "1")
        {
            _skipReason = "Set ADB_EXPLORER_UI_TESTS=1 to run the device UI tests.";
            return;
        }

        try
        {
            _serial = new AdbClient().GetDevices()
                .FirstOrDefault(d => d.State is DeviceState.Online && !d.Serial.Contains("._adb-tls-") && !d.Serial.Contains(':')).Serial;
        }
        catch
        {
            _serial = null;
        }

        if (string.IsNullOrEmpty(_serial))
        {
            _skipReason = "No phone on USB.";
            return;
        }

        try
        {
            _adb = Process.GetProcessesByName("adb").Select(p => p.MainModule?.FileName).FirstOrDefault(f => f is not null) ?? "adb";
            _app = DebugApp.Start(_adb);
            Assert.AreEqual("ok", App.SendUntil($"device {_serial}", r => r == "ok", DeviceTimeout), "The app didn't list the phone");
        }
        catch (AssertInconclusiveException ex)
        {
            _skipReason = ex.Message;
            _app?.Dispose();
            _app = null;
        }
    }

    [ClassCleanup]
    public static void ClassCleanup()
    {
        _app?.Dispose();
        _app = null;
    }

    [TestInitialize]
    public void SkipWhenUnavailable()
    {
        if (_skipReason is not null)
            Assert.Inconclusive(_skipReason);
    }

    [TestCleanup]
    public void CloseDialog()
    {
        // Skipped tests never started the app
        if (_app is null)
            return;

        App.Send("help close");
        App.SendUntil("dialog", r => r == "none", DialogTimeout);
    }

    [TestMethod]
    public void SetupGuide_ShowsEachStep()
    {
        // adb lists the phone, so Windows shows its adb interface, and it isn't reported as unlisted
        var usb = App.SendUntil("help usb", r => !r.EndsWith("plugged=none"), UsbScanTimeout);
        StringAssert.StartsWith(usb, "unlisted=none plugged=");
        Assert.IsFalse(usb.EndsWith("plugged=none"), usb);

        Assert.AreEqual("ok", App.Send("help guide"));
        Assert.AreEqual(ADB_Explorer.Strings.Resources.S_SETUP_TITLE, App.SendUntil("dialog", r => r != "none", DialogTimeout));

        foreach (var step in new[] { "Connection", "DeveloperOptions", "Debugging", "ConnectUsb", "ConnectWifi", "Done" })
        {
            Assert.AreEqual(step, App.Send($"help step {step}"));
            Shot($"guide-{step}");
        }
    }

    [TestMethod]
    public void SetupGuide_UsbStepMovesOnWithPhoneConnected()
    {
        // The phone is online over USB, so the USB step is already done
        Assert.AreEqual("ok", App.Send("help guide ConnectUsb Usb"));
        Assert.AreEqual(ADB_Explorer.Strings.Resources.S_SETUP_TITLE, App.SendUntil("dialog", r => r != "none", DialogTimeout));

        Assert.AreEqual("Done", App.SendUntil("help step", r => r == "Done", DialogTimeout));
    }

    [TestMethod]
    public void DevicesPage_ShowsTipForUsbOnlyPhone()
    {
        // Wireless debugging needs Android 11, so an older phone gets the tour's tip instead
        var expected = AndroidVersion() >= 11 ? "UsbAndWifi" : "Tour";

        Assert.AreEqual("ok", App.Send("page devices"));
        Assert.AreEqual(expected, App.SendUntil("help tip", r => r == expected, DeviceTimeout));
        Shot("devices-tip");
    }

    [TestMethod]
    public void Tour_StartsAtFirstVisibleArea()
    {
        Assert.AreEqual("ok", App.Send("page explorer"));
        Assert.AreEqual(ADB_Explorer.Strings.Resources.S_TOUR_TABS_TITLE, App.Send("help tour"));
        Shot("tour-1");

        // Each stop's callout, until the last one
        for (var stop = 2; App.Send("help tournext") != ADB_Explorer.Strings.Resources.S_TOUR_DONE_TITLE; stop++)
        {
            Assert.IsTrue(stop < 7, "the tour doesn't reach its last stop");
            Shot($"tour-{stop}");
        }

        Shot("tour-done");
    }

    private static int AndroidVersion()
    {
        using var adb = Process.Start(new ProcessStartInfo(_adb, $"-s {_serial} shell getprop ro.build.version.release")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;

        var release = adb.StandardOutput.ReadToEnd().Trim();
        adb.WaitForExit();

        return int.TryParse(release.Split('.')[0], out var version) ? version : 0;
    }

    private void Shot(string name)
    {
        var file = Path.Combine(TestContext.TestRunResultsDirectory ?? Path.GetTempPath(), $"newuserhelp-{name}.png");
        Assert.AreEqual("ok", App.Send($"shot {file}"));
        TestContext.AddResultFile(file);
    }
}

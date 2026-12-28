#nullable enable

using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;

namespace ADB_Test;

/// <summary>
/// The mDNS card's tips and diagnostics, in the Debug build of the WPF app, off screen, with its own adb server.
/// Run: set ADB_EXPLORER_UI_TESTS=1, build ADB Explorer in Debug, then dotnet test --filter MdnsCardUiTests
/// </summary>
[TestClass]
[DoNotParallelize]
public class MdnsCardUiTests
{
    // Not the user's 5037, nor the other UI tests' ports
    private const string ServerPort = "5047";

    // adb's server and its mDNS check take about 3 s
    private static readonly TimeSpan MdnsTimeout = TimeSpan.FromSeconds(12);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [Timeout(60_000)]
    public void Tips_OpenWithDiagnostics()
    {
        if (Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS") != "1")
            Assert.Inconclusive("Set ADB_EXPLORER_UI_TESTS=1 to run the UI tests.");

        var adb = TestPaths.Adb("platform-tools_37.0.1");
        var previousPort = Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT");
        Environment.SetEnvironmentVariable("ANDROID_ADB_SERVER_PORT", ServerPort);
        Data.Settings = new AppSettings { KillAdbOnExit = false };
        try
        {
            using var app = DebugApp.Start(adb, new Dictionary<string, object> { [nameof(AppSettings.EnableMdns)] = true });
            app.Send("page devices");

            Assert.AreEqual("Running adb 37.0.1 (libadbmdns) tips=False", app.SendUntil("mdns", r => r.StartsWith("Running adb"), MdnsTimeout));
            Shot(app, "closed");

            Assert.AreEqual("Running adb 37.0.1 (libadbmdns) tips=True", app.Send("mdns tips"));
            Shot(app, "tips");

            var report = app.Send("mdns report");
            Assert.Contains("mDNS: Running", report);
            Assert.Contains("server mdns_backend: LIBADBMDNS", report);
            Assert.DoesNotContain(Environment.UserName, report);
        }
        finally
        {
            AdbService.VerifyAdbVersion(adb);
            AdbService.KillAdbServer();
            Environment.SetEnvironmentVariable("ANDROID_ADB_SERVER_PORT", previousPort);
        }
    }

    private void Shot(DebugApp app, string name)
    {
        var file = Path.Combine(TestContext.TestRunResultsDirectory ?? Path.GetTempPath(), $"mdnscard-{name}.png");
        Assert.AreEqual("ok", app.Send($"shot {file}"));
        TestContext.AddResultFile(file);
    }
}

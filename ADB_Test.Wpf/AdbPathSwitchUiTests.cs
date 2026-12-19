#nullable enable

using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace ADB_Test;

/// <summary>
/// A new adb path takes effect without a restart: the old adb's server goes, and the new adb's starts.
/// Run: set ADB_EXPLORER_UI_TESTS=1, build ADB Explorer in Debug, then dotnet test --filter AdbPathSwitchUiTests
/// </summary>
[TestClass]
[DoNotParallelize]
public class AdbPathSwitchUiTests
{
    // Not the user's 5037, nor the other UI tests' ports
    private const string ServerPort = "5046";

    // The server starts in about 2 s, and the switch kills and starts one more
    private static readonly TimeSpan ServerTimeout = TimeSpan.FromSeconds(11);

    [TestMethod]
    [Timeout(60_000)]
    public void ChangingAdbPath_SwapsTheServer()
    {
        if (Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS") != "1")
            Assert.Inconclusive("Set ADB_EXPLORER_UI_TESTS=1 to run the UI tests.");

        var oldAdb = TestPaths.Adb("platform-tools_36.0.2");
        var newAdb = TestPaths.Adb("platform-tools_37.0.1");
        var previousPort = Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT");
        Environment.SetEnvironmentVariable("ANDROID_ADB_SERVER_PORT", ServerPort);
        Data.Settings = new AppSettings { KillAdbOnExit = false };
        try
        {
            using var app = DebugApp.Start(oldAdb);
            Assert.IsTrue(WaitFor(() => ServerRunning(oldAdb)), "The first adb's server didn't start");

            Assert.AreEqual(oldAdb, SendWithoutFreeze(app, $"setting ManualAdbPath {newAdb}"));

            Assert.IsTrue(WaitFor(() => ServerRunning(newAdb)), "The new adb's server didn't start");
            Assert.IsTrue(WaitFor(() => !ServerRunning(oldAdb)), "The old adb's server still runs");
        }
        finally
        {
            foreach (var adb in new[] { oldAdb, newAdb })
            {
                AdbService.VerifyAdbVersion(adb);
                AdbService.KillAdbServer();
            }

            Environment.SetEnvironmentVariable("ANDROID_ADB_SERVER_PORT", previousPort);
        }
    }

    [TestMethod]
    [Timeout(60_000)]
    public void ChangingAdbSource_SwapsTheServer()
    {
        if (Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS") != "1")
            Assert.Inconclusive("Set ADB_EXPLORER_UI_TESTS=1 to run the UI tests.");

        var pathAdb = TestPaths.Adb("platform-tools_36.0.2");
        var customAdb = TestPaths.Adb("platform-tools_37.0.1");
        var previousPort = Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT");
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("ANDROID_ADB_SERVER_PORT", ServerPort);

        // The app inherits this PATH, so its PATH lookup finds this adb before any other
        Environment.SetEnvironmentVariable("PATH", $"{System.IO.Path.GetDirectoryName(pathAdb)};{previousPath}");
        Data.Settings = new AppSettings { KillAdbOnExit = false };
        try
        {
            using var app = DebugApp.Start(customAdb);
            Assert.IsTrue(WaitFor(() => ServerRunning(customAdb)), "The custom adb's server didn't start");

            Assert.AreEqual("CustomPath", SendWithoutFreeze(app, "setting AdbSource EnvironmentPath"));
            Assert.IsTrue(WaitFor(() => ServerRunning(pathAdb)), "PATH's adb server didn't start");
            Assert.IsTrue(WaitFor(() => !ServerRunning(customAdb)), "The custom adb's server still runs");

            Assert.AreEqual("EnvironmentPath", SendWithoutFreeze(app, "setting AdbSource CustomPath"));
            Assert.IsTrue(WaitFor(() => ServerRunning(customAdb)), "The custom adb's server didn't come back");
            Assert.IsTrue(WaitFor(() => !ServerRunning(pathAdb)), "PATH's adb server still runs");
        }
        finally
        {
            foreach (var adb in new[] { pathAdb, customAdb })
            {
                AdbService.VerifyAdbVersion(adb);
                AdbService.KillAdbServer();
            }

            Environment.SetEnvironmentVariable("PATH", previousPath);
            Environment.SetEnvironmentVariable("ANDROID_ADB_SERVER_PORT", previousPort);
        }
    }

    // Swapping the server takes seconds, so a UI thread that waits for it answers far later than this
    private static readonly TimeSpan UiResponse = TimeSpan.FromSeconds(1);

    /// <summary>Sends a debug command, which runs on the UI thread, and checks it didn't wait for adb.</summary>
    private static string SendWithoutFreeze(DebugApp app, string command)
    {
        var watch = Stopwatch.StartNew();
        var answer = app.Send(command);
        Assert.IsTrue(watch.Elapsed < UiResponse, $"The UI was busy for {watch.Elapsed.TotalSeconds:0.0} s");

        // Handlers that the change posts back to the UI thread, while the servers swap, must not hold it either
        var swapEnd = DateTime.UtcNow + TimeSpan.FromSeconds(4);
        while (DateTime.UtcNow < swapEnd)
        {
            Thread.Sleep(250);
            watch.Restart();
            app.Send("setting AdbSource");
            Assert.IsTrue(watch.Elapsed < UiResponse, $"The UI was busy for {watch.Elapsed.TotalSeconds:0.0} s after the change");
        }

        return answer;
    }

    private static bool WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + ServerTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;

            Thread.Sleep(200);
        }

        return false;
    }

    /// <summary>Whether <paramref name="adb"/> is the server on the test port: other adb servers (the user's own on 5037) don't count.</summary>
    private static bool ServerRunning(string adb) => PortOwners().Any(id =>
    {
        try
        {
            return string.Equals(Process.GetProcessById(id).MainModule?.FileName, adb, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    });

    private static IEnumerable<int> PortOwners()
    {
        using var netstat = Process.Start(new ProcessStartInfo("netstat", "-ano -p TCP")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        var lines = netstat.StandardOutput.ReadToEnd().Split('\n');
        netstat.WaitForExit();

        // "  TCP    127.0.0.1:5046    0.0.0.0:0    LISTENING    1234"
        foreach (var fields in lines.Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
        {
            if (fields is [_, var local, _, "LISTENING", var pid] && local.EndsWith($":{ServerPort}") && int.TryParse(pid, out var id))
                yield return id;
        }
    }
}

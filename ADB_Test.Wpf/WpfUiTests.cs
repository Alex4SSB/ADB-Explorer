#nullable enable

using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace ADB_Test;

/// <summary>
/// Drives the Debug build of the WPF app on a test emulator, through its debug pipe, off screen.
/// Run: set ADB_EXPLORER_EMULATOR_TESTS=1, build ADB Explorer in Debug, then dotnet test --filter WpfUiTests
/// </summary>
[TestClass]
[DoNotParallelize]
public partial class WpfUiTests
{
    // Not 5042 or 5037: the mDNS emulator tests' server and the user's
    private const string ServerPort = "5044";
    private const string ToolsFolder = "platform-tools_37.0.1";
    private const string PicturesDir = "/sdcard/Pictures/adbx-ui-test";
    private const int PictureCount = 3;

    // Writes to /sdcard failed for up to about 10 s after boot completed
    private static readonly TimeSpan StorageTimeout = TimeSpan.FromSeconds(20);

    // The device appears in about 2 s, and the listing in under 1 s
    private static readonly TimeSpan DeviceTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(10);

    // The first thumbnail load pulls the device's thumbnail cache index
    private static readonly TimeSpan ThumbnailTimeout = TimeSpan.FromSeconds(30);

    private static TestEmulator? _emulator;
    private static DebugApp? _app;
    private static string? _skipReason;
    private static string? _previousServerPort;
    private static string? _previousMaxPort;
    private static bool _usesOwnServer;

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static void ClassInitialize(TestContext _)
    {
        if (Environment.GetEnvironmentVariable("ADB_EXPLORER_EMULATOR_TESTS") != "1")
        {
            _skipReason = "Set ADB_EXPLORER_EMULATOR_TESTS=1 to run the emulator tests.";
            return;
        }

        Data.Settings = new AppSettings { KillAdbOnExit = false };

        try
        {
            var adb = TestPaths.Adb(ToolsFolder);
            UseOwnServer();

            AdbService.VerifyAdbVersion(adb);
            AdbService.KillAdbServer(restart: true);

            _emulator = TestEmulator.Boot();
            // Shared storage refuses some writes ("Operation not permitted") for a few seconds after boot completes
            MakePictures(_emulator);

            _app = DebugApp.Start(adb);

            var reply = _app.SendUntil($"device {_emulator.Serial}", r => r == "ok", DeviceTimeout);
            Assert.AreEqual("ok", reply, "The app didn't list the emulator");

            // A path sent while the device's drives still load is dropped
            var drives = _app.SendUntil("state", r => r.Contains("driveView=True") && !DrivesRegex().IsMatch(r), DeviceTimeout);
            Assert.DoesNotMatchRegex(DrivesRegex(), drives);
        }
        catch (AssertInconclusiveException ex)
        {
            _skipReason = ex.Message;
            Release();
        }
        catch
        {
            Release();
            throw;
        }
    }

    [ClassCleanup]
    public static void ClassCleanup() => Release();

    [TestInitialize]
    public void SkipWithoutEmulator()
    {
        if (_skipReason is not null)
            Assert.Inconclusive(_skipReason);
    }

    [TestMethod]
    public void Path_FromDriveView_ListsFolder()
    {
        var app = _app!;

        Assert.AreEqual("ok", app.Send($"path {PicturesDir}"));

        var state = app.SendUntil("state", IsPicturesListed, ListTimeout);

        StringAssert.Contains(state, $":{PicturesDir} ");
        StringAssert.Contains(state, "explorer=True");
        Assert.AreEqual(PictureCount, ItemCount(state), state);
    }

    [TestMethod]
    public void LargeIcons_LoadDeviceThumbnails()
    {
        var app = _app!;

        Assert.AreEqual("ok", app.Send($"path {PicturesDir}"));
        var state = app.SendUntil("state", IsPicturesListed, ListTimeout);
        Assert.IsTrue(IsPicturesListed(state), state);
        Assert.AreEqual("ok", app.Send("view Large"));

        var loaded = app.SendUntil("thumbs", r => r == $"{PictureCount}", ThumbnailTimeout);

        if (loaded != $"{PictureCount}")
        {
            var shot = Path.Combine(TestContext.TestResultsDirectory ?? Path.GetTempPath(), "large-icons.png");
            app.Send($"shot {shot}");
            TestContext.AddResultFile(shot);

            var cache = Directory.GetFiles(app.DataFolder, "*", SearchOption.AllDirectories).Select(f => $"{f} {new FileInfo(f).Length}");
            TestContext.WriteLine($"State: {app.Send("state")}");
            TestContext.WriteLine($"Thumb: {app.Send("thumb shot1.png")}");
            TestContext.WriteLine($"Window: {shot}{Environment.NewLine}Cache: {string.Join(Environment.NewLine, cache)}");

            foreach (var csv in Directory.GetFiles(app.DataFolder, "thumbnailInfo.csv", SearchOption.AllDirectories))
            {
                var lines = File.ReadAllLines(csv);
                TestContext.WriteLine($"Index header: {lines.FirstOrDefault()}");

                foreach (var line in lines.Where(l => l.Contains("adbx-ui-test")))
                    TestContext.WriteLine($"Index: {line}");
            }
        }

        Assert.AreEqual($"{PictureCount}", loaded, "Not every picture got a thumbnail");
    }

    [TestMethod]
    public void Shot_WritesWindowImage()
    {
        var file = Path.Combine(_app!.DataFolder, "shot.png");

        Assert.AreEqual("ok", _app.Send($"shot {file}"));
        Assert.IsGreaterThan(1000L, new FileInfo(file).Length);
    }

    /// <summary>Screenshots into <see cref="PicturesDir"/>, repeated while shared storage still refuses writes after boot.</summary>
    private static void MakePictures(TestEmulator emulator)
    {
        string[] pictures = [];
        var made = "";
        var deadline = DateTime.UtcNow + StorageTimeout;

        while (pictures.Length < PictureCount && DateTime.UtcNow < deadline)
        {
            made = emulator.Shell($"rm -rf {PicturesDir}; mkdir -p {PicturesDir} 2>&1; "
                + $"for i in $(seq {PictureCount}); do screencap -p {PicturesDir}/shot$i.png 2>&1; done");

            pictures = emulator.Shell($"ls -1 {PicturesDir} 2>/dev/null").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

            if (pictures.Length < PictureCount)
                Thread.Sleep(1000);
        }

        // No media scan broadcast: Android 11+ indexes files written to shared storage, and a rescan gave them new IDs
        Assert.HasCount(PictureCount, pictures, $"The emulator didn't make the test pictures: {made}");
    }

    // The drives view lists 3 items too, so the location must match as well
    private static bool IsPicturesListed(string state)
        => state.Contains($":{PicturesDir} ") && ItemCount(state) == PictureCount;

    private static int ItemCount(string state)
    {
        var match = ItemsRegex().Match(state);

        return match.Success ? int.Parse(match.Groups[1].Value) : -1;
    }

    [GeneratedRegex(@"items=(\d+)")]
    private static partial Regex ItemsRegex();

    // No drives listed yet
    [GeneratedRegex(@"drives=0? ")]
    private static partial Regex DrivesRegex();

    private static void UseOwnServer()
    {
        _previousServerPort = Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT");
        _previousMaxPort = Environment.GetEnvironmentVariable("ADB_LOCAL_TRANSPORT_MAX_PORT");

        // The emulator and the app inherit the port; not scanning keeps this server off the user's emulators
        Environment.SetEnvironmentVariable("ANDROID_ADB_SERVER_PORT", ServerPort);
        Environment.SetEnvironmentVariable("ADB_LOCAL_TRANSPORT_MAX_PORT", "5554");
        _usesOwnServer = true;
    }

    /// <summary>Shuts down what the class started. Never reaches the default server.</summary>
    private static void Release()
    {
        _app?.Dispose();
        _app = null;

        if (!_usesOwnServer)
            return;

        try
        {
            _emulator?.Dispose();
        }
        finally
        {
            _emulator = null;
            AdbService.KillAdbServer();

            Environment.SetEnvironmentVariable("ANDROID_ADB_SERVER_PORT", _previousServerPort);
            Environment.SetEnvironmentVariable("ADB_LOCAL_TRANSPORT_MAX_PORT", _previousMaxPort);
            _usesOwnServer = false;
        }
    }
}

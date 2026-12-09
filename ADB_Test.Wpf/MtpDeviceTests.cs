using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ADB_Test;

/// <summary>Live MTP tests against the phone whose USB serial is in ADBX_SPEED_SERIAL; it must be unlocked, in File transfer mode.</summary>
[TestClass]
public class MtpDeviceTests
{
    private static readonly string Folder = TestNames.Pseudo("adbx-mtp-test");

    [TestMethod]
    public void SharedRelativePath_MapsSharedStorageOnly()
    {
        Assert.AreEqual("DCIM/a.jpg", MtpDevice.SharedRelativePath("/sdcard/DCIM/a.jpg"));
        Assert.AreEqual("Download/b", MtpDevice.SharedRelativePath("/storage/emulated/0/Download/b"));
        Assert.IsNull(MtpDevice.SharedRelativePath("/data/local/tmp/c"));
        Assert.IsNull(MtpDevice.SharedRelativePath("/sdcard/Android/data/com.example/d"));
        Assert.IsFalse(MtpDevice.CanReach("/sdcard/"));
    }

    [TestMethod]
    [Timeout(120_000)]
    public void PushPull_RoundTrip()
    {
        var serial = Environment.GetEnvironmentVariable("ADBX_SPEED_SERIAL");
        if (string.IsNullOrEmpty(serial) || MtpDevice.FindPnpId(serial) is not { } pnpId)
        {
            Assert.Inconclusive("Set ADBX_SPEED_SERIAL to a phone connected over USB in File transfer mode.");
            return;
        }

        using var device = MtpDevice.Open(pnpId);
        Assert.IsNotNull(device);

        if (device.State() is not MtpState.Ready)
        {
            Assert.Inconclusive($"MTP storage isn't available ({device.State()}) - unlock the phone.");
            return;
        }

        var data = new byte[5 << 20];
        Random.Shared.NextBytes(data);
        var path = $"/sdcard/Download/{Folder}/{TestNames.Pseudo("round-trip.bin")}";

        try
        {
            long pushed = 0;
            var canceled = false;
            using (var source = new MemoryStream(data))
                device.Push(source, path, data.Length, b => pushed = b, in canceled);

            Assert.AreEqual(data.Length, pushed);

            // A second push replaces the file rather than adding another
            using (var source = new MemoryStream(data))
                device.Push(source, path, data.Length, _ => { }, in canceled);

            using var target = new MemoryStream();
            device.Pull(path, target, _ => { }, in canceled);

            Assert.IsTrue(data.AsSpan().SequenceEqual(target.ToArray()), "Pulled bytes differ from pushed ones");
        }
        finally
        {
            using var rm = Process.Start(new ProcessStartInfo("adb", ["-s", serial, "shell", "rm", "-rf", $"\"/sdcard/Download/{Folder}\""]) { CreateNoWindow = true });
            rm?.WaitForExit();
        }
    }
}

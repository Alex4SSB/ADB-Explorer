#nullable enable

using ADB_Explorer.Models;
using ADB_Explorer.Services;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using AdvancedSharpAdbClient.Receivers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Text;

namespace ADB_Test;

/// <summary>The shared recycle bin on a real device: recycle, index, restore and delete. Touches only its own entries.</summary>
[TestClass]
[TestCategory("Device")]
public class RecycleBinDeviceTests
{
    [ClassInitialize]
    public static void ClassInitialize(TestContext _)
    {
        Data.Settings = new AppSettings { KillAdbOnExit = false };
        AdbService.VerifyAdbVersion(AdbExplorerConst.ADB_PROCESS);
    }

    [TestMethod]
    public void Recycle_ThenRestore_PutsTheItemBackInARemovedFolder()
    {
        var device = Device();
        // Shared storage on some phones refuses | and \ in names
        var folder = $"/data/local/tmp/adbx-recycle-{Guid.NewGuid():N}";
        // A pipe is the index's field separator; unusual names must survive it
        var file = $"{folder}/a|b ünï.txt";
        Shell(device, $"mkdir -p '{folder}' && echo hi > '{file}'");
        Assert.AreEqual("hi", Shell(device, $"cat '{file}'"), "Setup didn't create the file");

        try
        {
            var indexer = RecycleBin.Recycle(device.Serial, file, out var error);
            Assert.IsNotNull(indexer, error);
            Assert.AreEqual("", Shell(device, $"ls '{file}' 2>/dev/null"));

            var read = RecycleBin.ReadIndex(device.Serial).Single(i => i.RecycleName == indexer.RecycleName);
            Assert.AreEqual(file, read.OriginalPath);

            Shell(device, $"rm -rf '{folder}'");
            Assert.IsTrue(RecycleBin.Restore(device.Serial, read, out error), error);

            Assert.AreEqual("hi", Shell(device, $"cat '{file}'"));
            Assert.IsFalse(RecycleBin.ReadIndex(device.Serial).Any(i => i.RecycleName == indexer.RecycleName));
        }
        finally
        {
            Shell(device, $"rm -rf '{folder}'");
        }
    }

    [TestMethod]
    public void Recycle_NameWithBackslashes_IndexKeepsThePath()
    {
        var device = Device();
        var folder = $"/data/local/tmp/adbx-recycle-{Guid.NewGuid():N}";
        // The device's echo would end the line at \c and turn \n into a newline
        var file = $@"{folder}/a\cb\nd.txt";
        Shell(device, $"mkdir -p '{folder}' && printf 'hi' > '{file}'");
        Assert.AreEqual("hi", Shell(device, $"cat '{file}'"), "Setup didn't create the file");

        try
        {
            var indexer = RecycleBin.Recycle(device.Serial, file, out var error);
            Assert.IsNotNull(indexer, error);

            var read = RecycleBin.ReadIndex(device.Serial).Single(i => i.RecycleName == indexer.RecycleName);
            Assert.AreEqual(file, read.OriginalPath);

            Assert.IsTrue(RecycleBin.Restore(device.Serial, read, out error), error);
            Assert.AreEqual("hi", Shell(device, $"cat '{file}'"));
        }
        finally
        {
            Shell(device, $"rm -rf '{folder}'");
        }
    }

    [TestMethod]
    public void Delete_RemovesTheItemAndItsIndex()
    {
        var device = Device();
        var file = $"/sdcard/adbx-recycle-{Guid.NewGuid():N}.txt";
        Shell(device, $"echo hi > '{file}'");

        var indexer = RecycleBin.Recycle(device.Serial, file, out var error);
        Assert.IsNotNull(indexer, error);

        var binPath = $"{AdbExplorerConst.RECYCLE_PATH}/{indexer.RecycleName}";
        Assert.IsTrue(RecycleBin.Delete(device.Serial, [binPath], [indexer], out error), error);

        Assert.AreEqual("", Shell(device, $"ls '{binPath}' '{indexer.IndexerPath}' 2>/dev/null"));
    }

    private static DeviceData Device()
    {
        DeviceData? device = null;
        try
        {
            device = new AdbClient().GetDevices().FirstOrDefault(d => d.State is DeviceState.Online && !d.Serial.Contains("._adb-tls-"));
        }
        catch
        {
        }

        if (device is null)
            Assert.Inconclusive("An online adb device is required.");

        return device;
    }

    private static string Shell(DeviceData device, string command)
    {
        var receiver = new ConsoleOutputReceiver();
        new AdbClient().ExecuteRemoteCommand($"{command}; true", device, receiver, Encoding.UTF8);

        return receiver.ToString().Trim();
    }
}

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
    [DataRow("target.txt")]
    [DataRow("missing/a|b 'c' $d.txt")]
    public void Recycle_Link_RestoresItWithTheSameTarget(string target)
    {
        var device = Device();
        var folder = $"/data/local/tmp/adbx-recycle-{Guid.NewGuid():N}";
        var link = $"{folder}/my link";
        var quoted = target.Replace("'", @"'\''");
        Shell(device, $"mkdir -p '{folder}' && echo hi > '{folder}/target.txt' && ln -s '{quoted}' '{link}'");
        Assert.AreEqual(target, Shell(device, $"readlink '{link}'"), "Setup didn't create the link");

        try
        {
            var indexer = RecycleBin.Recycle(device.Serial, link, out var error);
            Assert.IsNotNull(indexer, error);
            Assert.AreEqual("target.txt", Shell(device, $"ls '{folder}'"), "Only the link goes");

            var read = RecycleBin.ReadIndex(device.Serial).Single(i => i.RecycleName == indexer.RecycleName);
            Assert.AreEqual(link, read.OriginalPath);
            Assert.AreEqual(target, read.LinkTarget);

            Assert.IsTrue(RecycleBin.Restore(device.Serial, read, out error), error);
            Assert.AreEqual(target, Shell(device, $"readlink '{link}'"));
            AssertNotInBin(device, indexer);
        }
        finally
        {
            Shell(device, $"rm -rf '{folder}'");
        }
    }

    [TestMethod]
    public void Recycle_FolderWithLinks_RestoresFilesAndLinks()
    {
        var device = Device();
        var folder = $"/data/local/tmp/adbx-recycle-{Guid.NewGuid():N}";
        CreateLinkedFolder(device, folder);
        var before = Tree(device, folder);

        try
        {
            var indexer = RecycleBin.Recycle(device.Serial, folder, out var error);
            Assert.IsNotNull(indexer, error);
            Assert.AreEqual("", Shell(device, $"ls -d '{folder}' 2>/dev/null"));

            var read = RecycleBin.ReadIndex(device.Serial).Single(i => i.RecycleName == indexer.RecycleName);
            Assert.IsTrue(read.HasInnerLinks);
            Assert.IsFalse(read.IsLink);

            Assert.IsTrue(RecycleBin.Restore(device.Serial, read, out error), error);
            Assert.AreEqual(before, Tree(device, folder));
            AssertNotInBin(device, indexer);
        }
        finally
        {
            Shell(device, $"rm -rf '{folder}'");
        }
    }

    [TestMethod]
    public void Recycle_FailsHalfway_PutsEverythingBack()
    {
        var device = Device();
        var folder = $"/data/local/tmp/adbx-recycle-{Guid.NewGuid():N}";
        CreateLinkedFolder(device, folder);

        // Shared storage refuses this name, so the move fails after some files went
        Shell(device, $"echo n > '{folder}/no:good?.txt'");
        var before = Tree(device, folder);
        StringAssert.Contains(before, "no:good?.txt");

        try
        {
            if (RecycleBin.Recycle(device.Serial, folder, out var error) is { } accepted)
            {
                RecycleBin.Delete(device.Serial, [$"{AdbExplorerConst.RECYCLE_PATH}/{accepted.RecycleName}"], [accepted], out _);
                Assert.Inconclusive("This device's shared storage takes any name.");
            }

            Assert.AreNotEqual("", error.Trim());

            Assert.AreEqual(before, Tree(device, folder));
            Assert.IsFalse(RecycleBin.ReadIndex(device.Serial).Any(i => i.OriginalPath == folder));
        }
        finally
        {
            Shell(device, $"rm -rf '{folder}'");
        }
    }

    private static void CreateLinkedFolder(DeviceData device, string folder)
        => Shell(device, $"mkdir -p '{folder}/sub dir' && cd '{folder}' && echo a > a.txt && echo z > z.txt && echo s > 'sub dir/s.txt' "
            + "&& ln -s a.txt m_link && ln -s '../z.txt' 'sub dir/up link' && ln -s /nowhere broken");

    /// <summary>Every item with its link target or its text.</summary>
    private static string Tree(DeviceData device, string folder)
        => Shell(device, $"cd '{folder}' && find . | sort | while IFS= read -r f; do "
            + "if [ -L \"$f\" ]; then echo \"$f > $(readlink \"$f\")\"; elif [ -f \"$f\" ]; then echo \"$f = $(cat \"$f\")\"; else echo \"$f\"; fi; done");

    private static void AssertNotInBin(DeviceData device, TrashIndexer indexer)
        => Assert.AreEqual("", Shell(device, $"ls -d '{AdbExplorerConst.RECYCLE_PATH}/{indexer.RecycleName}' '{indexer.IndexerPath}' 2>/dev/null"));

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

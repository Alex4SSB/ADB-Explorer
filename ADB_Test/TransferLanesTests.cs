using ADB_Explorer.Models;
using ADB_Explorer.Services;
using AdvancedSharpAdbClient.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace ADB_Test;

[TestClass]
public class TransferLanesTests
{
    private static readonly LaneProfile Usb3 = LaneProfile.Usb("3.0");
    private static readonly LaneProfile Usb2 = LaneProfile.Usb("2.0");
    private static readonly LaneProfile Wifi1200 = LaneProfile.Wifi(1200);

    private static long[] Repeat(long size, int count) => [.. Enumerable.Repeat(size, count)];

    [TestMethod]
    public void Plan_SingleFile_StaysOnUsb()
        => Assert.AreEqual(0, LanePlanner.Choose([1L << 30], Usb3, Wifi1200, null, 32).Gain);

    [TestMethod]
    public void Plan_Usb2_ManyLargeFiles_UsesBoth()
        => Assert.IsGreaterThan(1.0, LanePlanner.Choose(Repeat(10L << 20, 100), Usb2, Wifi1200, null, 32).Gain);

    [TestMethod]
    public void Plan_Usb3_ManyFiles_GainsLittle()
    {
        var gain = LanePlanner.Choose(Repeat(4L << 20, 500), Usb3, Wifi1200, null, 32).Gain;

        Assert.IsGreaterThan(0.0, gain);
        Assert.IsLessThan(0.3, gain);
    }

    [TestMethod]
    public void Plan_FileTooBigForOneWifiConnection_StaysOnUsb()
    {
        // The 1 GiB file alone takes longer over one Wi-Fi connection than all of it over USB
        var sizes = Repeat(80L << 10, 50).Append(1L << 30).ToArray();

        Assert.IsFalse(LanePlanner.Choose(sizes, Usb3, Wifi1200, null, 32).UseWifi);
    }

    [TestMethod]
    public void Plan_SingleLargeFile_GoesOverMtp()
    {
        foreach (var push in new[] { true, false })
        {
            var plan = LanePlanner.Choose([1L << 30], Usb3, Wifi1200, LaneProfile.Mtp(push, Usb3), 32);

            Assert.AreEqual(1, plan.MtpFiles, $"push: {push}");
            Assert.IsGreaterThan(0.3, plan.Gain);
        }
    }

    [TestMethod]
    public void Plan_Usb2_SingleLargeFile_SkipsMtp()
        => Assert.AreEqual(0, LanePlanner.Choose([512L << 20], Usb2, null, LaneProfile.Mtp(true, Usb2), 32).MtpFiles);

    [TestMethod]
    public void Plan_ManyMediumFiles_SkipMtp()
        => Assert.AreEqual(0, LanePlanner.Choose(Repeat(4L << 20, 500), Usb3, Wifi1200, LaneProfile.Mtp(true, Usb3), 32).MtpFiles);

    [TestMethod]
    public void Plan_LargeFileWithFewSmallOnes_MtpTakesIt()
    {
        var sizes = Repeat(4L << 20, 20).Append(1L << 30).ToArray();

        Assert.AreEqual(1, LanePlanner.Choose(sizes, Usb3, Wifi1200, LaneProfile.Mtp(false, Usb3), 32).MtpFiles);
    }

    [TestMethod]
    public void Plan_LargeFileAmongManyOnes_AdbCoversItInParallel()
    {
        // adb-USB syncs the large file while it does the rest; MTP would make the rest wait for it
        var sizes = Repeat(4L << 20, 300).Append(1L << 30).ToArray();
        var plan = LanePlanner.Choose(sizes, Usb3, Wifi1200, LaneProfile.Mtp(false, Usb3), 32);

        Assert.AreEqual(0, plan.MtpFiles);
        Assert.IsTrue(plan.UseWifi);
    }

    [TestMethod]
    public void Queue_ReservedFiles_StayOutUntilReleased()
    {
        var (usb, wifi) = Lanes();
        var large = File(1L << 30);
        var queue = new TransferQueue([File(1), large]);

        var reserved = queue.Reserve(1, usb);
        Assert.AreSame(large, reserved.Single());
        Assert.AreEqual(1L << 30, usb.InFlightBytes);

        Assert.AreEqual(TakeResult.Taken, queue.TryTake(usb, null, out var first));
        Assert.AreEqual(1, first!.Size);
        Assert.AreEqual(TakeResult.Empty, queue.TryTake(usb, null, out _));

        queue.Release(large, usb);
        Assert.AreEqual(1L, usb.InFlightBytes);
        Assert.AreEqual(TakeResult.Taken, queue.TryTake(usb, wifi, out var back));
        Assert.AreSame(large, back);
    }

    [TestMethod]
    public void Plan_PushToSharedStorage_Usb3LeavesNoRoomForWifi()
        => Assert.IsFalse(LanePlanner.Choose(Repeat(4L << 20, 500), Usb3, Wifi1200, null, 32, pushToSharedStorage: true).UseWifi);

    [TestMethod]
    public void Plan_PushToSharedStorage_Usb2StillUsesWifi()
        => Assert.IsTrue(LanePlanner.Choose(Repeat(4L << 20, 200), Usb2, Wifi1200, null, 32, pushToSharedStorage: true).UseWifi);

    [TestMethod]
    public void Plan_PushSmallFilesToSharedStorage_StaysOnOneLane()
        => Assert.IsFalse(LanePlanner.Choose(Repeat(80L << 10, 1000), Usb2, Wifi1200, null, 32, pushToSharedStorage: true).UseWifi);

    [TestMethod]
    public void Plan_PullSmallFilesFromSharedStorage_UsesWifi()
        => Assert.IsTrue(LanePlanner.Choose(Repeat(80L << 10, 1000), Usb2, Wifi1200, null, 32).UseWifi);

    [TestMethod]
    public void Queue_LastLargeFile_GoesToFasterLane()
    {
        var (usb, wifi) = Lanes();
        var queue = new TransferQueue([File(1L << 30)]);

        Assert.AreEqual(TakeResult.Empty, queue.TryTake(wifi, usb, out _));
        Assert.AreEqual(TakeResult.Taken, queue.TryTake(usb, wifi, out var file));
        Assert.AreEqual(1L << 30, file!.Size);
    }

    [TestMethod]
    public void Queue_WifiSkipsTooBigFiles_TakesTheNextLargest()
    {
        var (usb, wifi) = Lanes();
        var queue = new TransferQueue([.. Enumerable.Range(0, 100).Select(_ => File(10L << 20)), File(1L << 30)]);

        Assert.AreEqual(TakeResult.Taken, queue.TryTake(wifi, usb, out var file));
        Assert.AreEqual(10L << 20, file!.Size);
    }

    [TestMethod]
    public void Queue_WifiRetired_UsbTakesEverything()
    {
        var (usb, _) = Lanes();
        var queue = new TransferQueue([File(1), File(2)]);

        Assert.AreEqual(TakeResult.Taken, queue.TryTake(usb, null, out _));
        Assert.AreEqual(TakeResult.Taken, queue.TryTake(usb, null, out _));
        Assert.AreEqual(TakeResult.Empty, queue.TryTake(usb, null, out _));
    }

    private static (TransferLane Usb, TransferLane Wifi) Lanes()
        => (new(new DeviceData { Serial = "SERIALABC" }, false, Usb3, "USB"),
            new(new DeviceData { Serial = "adb-SERIALABC-QXjCrW._adb-tls-connect._tcp" }, true, Wifi1200, "Wi-Fi"));

    private static SyncFile File(long size) => new($@"C:\file{size}", false, size, null, null);
}

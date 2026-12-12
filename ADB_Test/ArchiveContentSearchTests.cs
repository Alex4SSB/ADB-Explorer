using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using AdvancedSharpAdbClient.Receivers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Threading;

namespace ADB_Test;

/// <summary>File contents search of a folder inside a tar, on a real device. Touches only its own folder.</summary>
[TestClass]
public class ArchiveContentSearchTests
{
    [ClassInitialize]
    public static void ClassInitialize(TestContext _)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS"), "1", StringComparison.Ordinal))
            return;

        AdbService.VerifyAdbVersion(AdbExplorerConst.ADB_PROCESS);
    }

    [TestMethod]
    public void SearchFolder_MatchesOnlyItsOwnFilesByContent()
    {
        var device = Device();
        var folder = $"/data/local/tmp/adbx-archive-search-{Guid.NewGuid():N}";
        var archive = $"{folder}/test.tar";
        Shell(device, $"mkdir -p {folder}/src/sub && cd {folder}/src && echo 'a Needle here' > a.txt && echo hay > b.txt"
            + $" && echo needle > sub/c.txt && tar -cf {archive} a.txt b.txt sub");

        try
        {
            var root = ArchivePath.Join(archive, "");

            var matches = ArchiveContentSearch.SearchFolder(device.Serial, root, "needle", false, CancellationToken.None);
            CollectionAssert.AreEquivalent(new[] { ArchivePath.Join(archive, "a.txt") }, matches.ToArray());

            matches = ArchiveContentSearch.SearchFolder(device.Serial, ArchivePath.Join(archive, "sub"), "needle", true, CancellationToken.None);
            CollectionAssert.AreEquivalent(new[] { ArchivePath.Join(archive, "sub/c.txt") }, matches.ToArray());

            // Case-sensitive: "Needle" in a.txt doesn't match
            Assert.AreEqual(0, ArchiveContentSearch.SearchFolder(device.Serial, root, "needle", true, CancellationToken.None).Count);

            // The staging folder is removed afterwards
            Assert.AreEqual("", Shell(device, $"ls -d {AdbExplorerConst.TEMP_PATH}/{ArchiveStaging.StagingFolderName}-* 2>/dev/null"));
        }
        finally
        {
            Shell(device, $"rm -rf {folder}");
        }
    }

    private static DeviceData Device()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS"), "1", StringComparison.Ordinal))
            Assert.Inconclusive("Set ADB_EXPLORER_UI_TESTS=1 to run the device tests.");

        var device = new AdbClient().GetDevices().FirstOrDefault(d => d.State is DeviceState.Online);
        if (device.Serial is null)
            Assert.Inconclusive("An online adb device is required.");

        return device;
    }

    private static string Shell(DeviceData device, string command)
    {
        var receiver = new ConsoleOutputReceiver();
        new AdbClient().ExecuteRemoteCommand(command, device, receiver);

        return receiver.ToString().Trim();
    }
}

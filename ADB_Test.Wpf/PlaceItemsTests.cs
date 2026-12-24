#nullable enable

using ADB_Explorer.Models;
using ADB_Explorer.Services;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using System.Net.Sockets;
using System.Threading;

namespace ADB_Test;

/// <summary>Copies and moves on a device onto names already taken: folders merge, and skipped files stay on both sides.</summary>
[TestClass]
[TestCategory("Device")]
[DoNotParallelize]
public class PlaceItemsTests
{
    private static readonly string Root = $"/sdcard/Download/{TestNames.Pseudo("adbx place 'items'")}";

    private static string _serial = "";

    [ClassInitialize]
    public static void ClassInitialize(TestContext _)
    {
        Data.Settings = new AppSettings { KillAdbOnExit = false };
        AdbService.VerifyAdbVersion(AdbExplorerConst.ADB_PROCESS);

        try
        {
            _serial = new AdbClient().GetDevices().FirstOrDefault(d => d.State is DeviceState.Online && !d.Serial.Contains("._adb-tls-"))?.Serial ?? "";
        }
        catch (SocketException)
        {
            // No adb server, so no device: Setup skips the tests
        }
    }

    [TestInitialize]
    public void Setup()
    {
        if (_serial.Length == 0)
            Assert.Inconclusive("No device");

        Clear();
        foreach (var (path, text) in new[] { ("a/f/new", "s1"), ("a/f/sub dir/taken", "s2"), ("a/f/sub dir/other", "s3"), ("b/f/sub dir/taken", "d2"), ("b/f/old", "d4") })
        {
            Write(path, text);
        }
    }

    [TestCleanup]
    public void Clear()
    {
        if (_serial.Length > 0)
            DeviceFileCommands.Delete(_serial, [Root], out _);
    }

    private static void Write(string path, string text)
    {
        var folder = $"{Root}/{path[..path.LastIndexOf('/')]}";
        DeviceFileCommands.MakeDirs(_serial, [folder]).Wait();
        Assert.AreEqual(0, AdbService.ExecuteDeviceAdbShellCommand(_serial, "echo", out _, out _, CancellationToken.None, text, ">", AdbService.EscapeAdbShellString($"{Root}/{path}")));
    }

    /// <summary>Every file under the test's folder with its text, as "path=text".</summary>
    private static string Files()
    {
        AdbService.ExecuteDeviceAdbShellCommand(_serial, "cd", out var output, out _, CancellationToken.None,
            AdbService.EscapeAdbShellString(Root), "&&", "find", ".", "-type", "f", "-exec", "grep", "-H", "''", "{}", "+");

        return string.Join(", ", output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => l[2..].Replace(':', '=')).Order(System.StringComparer.Ordinal));
    }

    private static void Place(string from, string to, bool isMove, bool replace, params string[] skipped)
        => Assert.IsTrue(DeviceFileCommands.Place(_serial, $"{Root}/{from}", $"{Root}/{to}", isMove, out var error, replace, skipped), error);

    [TestMethod]
    public void Place_CopyMergesAFolder()
    {
        Place("a/f", "b/f", isMove: false, replace: true);
        Assert.AreEqual("a/f/new=s1, a/f/sub dir/other=s3, a/f/sub dir/taken=s2, b/f/new=s1, b/f/old=d4, b/f/sub dir/other=s3, b/f/sub dir/taken=s2", Files());
    }

    [TestMethod]
    public void Place_MoveMergesAFolder()
    {
        Place("a/f", "b/f", isMove: true, replace: true);
        Assert.AreEqual("b/f/new=s1, b/f/old=d4, b/f/sub dir/other=s3, b/f/sub dir/taken=s2", Files());
    }

    [TestMethod]
    public void Place_SkippedFilesStayOnBothSides()
    {
        Place("a/f", "b/f", isMove: false, replace: true, "sub dir/taken");
        Assert.AreEqual("a/f/new=s1, a/f/sub dir/other=s3, a/f/sub dir/taken=s2, b/f/new=s1, b/f/old=d4, b/f/sub dir/other=s3, b/f/sub dir/taken=d2", Files());

        Place("a/f", "b/f", isMove: true, replace: true, "sub dir/taken");
        Assert.AreEqual("a/f/sub dir/taken=s2, b/f/new=s1, b/f/old=d4, b/f/sub dir/other=s3, b/f/sub dir/taken=d2", Files());
    }

    [TestMethod]
    public void Place_ReplacesAcrossKinds()
    {
        // A file over a folder, then a folder over a file
        Place("a/f/new", "b/f", isMove: false, replace: true);
        Assert.AreEqual("a/f/new=s1, a/f/sub dir/other=s3, a/f/sub dir/taken=s2, b/f=s1", Files());

        Place("a/f", "b/f", isMove: true, replace: true);
        Assert.AreEqual("b/f/new=s1, b/f/sub dir/other=s3, b/f/sub dir/taken=s2", Files());
    }

    [TestMethod]
    [DataRow(false, false, false)]
    [DataRow(true, false, false)]
    [DataRow(false, true, false)]
    [DataRow(true, true, false)]
    [DataRow(true, false, true)]
    public void Place_ReplacesAcrossKinds_InsideAMergedFolder(bool isMove, bool skips, bool isShared)
    {
        Write("a/f/x/in", "s4");
        Write("a/f/y", "s5");
        Write("b/f/x", "d5");
        Write("b/f/y/in", "d6");

        string[] skipped = skips ? ["sub dir/taken"] : [];
        Assert.IsTrue(DeviceFileCommands.Place(_serial, $"{Root}/a/f", $"{Root}/b/f", isMove, out var error, replace: true, skipped, isShared), error);

        var taken = skips ? "d2" : "s2";
        var target = $"b/f/new=s1, b/f/old=d4, b/f/sub dir/other=s3, b/f/sub dir/taken={taken}, b/f/x/in=s4, b/f/y=s5";
        var source = "a/f/new=s1, a/f/sub dir/other=s3, a/f/sub dir/taken=s2, a/f/x/in=s4, a/f/y=s5, ";
        if (isMove)
            source = skips ? "a/f/sub dir/taken=s2, " : "";

        Assert.AreEqual(source + target, Files());
    }

    [TestMethod]
    public void Place_SkippedFileStays_WhereTheTargetIsNew()
    {
        Place("a/f", "c", isMove: true, replace: false, "sub dir/taken");
        Assert.AreEqual("a/f/sub dir/taken=s2, b/f/old=d4, b/f/sub dir/taken=d2, c/new=s1, c/sub dir/other=s3", Files());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Place_SharedFoldersMergeAtTheSameTime(bool isMove)
    {
        string[] sources = ["a/f", "b/f"];
        string[] skipped = ["sub dir/taken"];
        System.Threading.Tasks.Parallel.ForEach(sources, source =>
        {
            Assert.IsTrue(DeviceFileCommands.Place(_serial, $"{Root}/{source}", $"{Root}/c/f", isMove, out var error, replace: false, source == "b/f" ? skipped : null, isShared: true), error);
        });

        var left = isMove
            ? "b/f/sub dir/taken=d2, "
            : "a/f/new=s1, a/f/sub dir/other=s3, a/f/sub dir/taken=s2, b/f/old=d4, b/f/sub dir/taken=d2, ";

        Assert.AreEqual(left + "c/f/new=s1, c/f/old=d4, c/f/sub dir/other=s3, c/f/sub dir/taken=s2", Files());
    }

    /// <summary>Shared storage holds no links, so this one is in the shell's own folder.</summary>
    [TestMethod]
    public void Place_CopiesALinkToAFile_AsTheFile()
    {
        var folder = $"/data/local/tmp/{TestNames.Pseudo("adbx place 'links'")}";
        string Shell(string command)
        {
            AdbService.ExecuteDeviceAdbShellCommand(_serial, "cd", out var output, out _, CancellationToken.None, AdbService.EscapeAdbShellString(folder), "&&", command);

            return output.Trim();
        }

        DeviceFileCommands.MakeDirs(_serial, [folder]).Wait();
        try
        {
            Shell("echo text > file; ln -s file link");
            Assert.IsTrue(DeviceFileCommands.Place(_serial, $"{folder}/link", $"{folder}/copy", isMove: false, out var error), error);
            Assert.AreEqual("file text", Shell("[ -L copy ] || echo file `cat copy`"));
        }
        finally
        {
            DeviceFileCommands.Delete(_serial, [folder], out _);
        }
    }

    [TestMethod]
    public void ClearOtherKinds_LeavesWhatIsOfTheSameKind()
    {
        string[] paths = [$"{Root}/a/f", $"{Root}/a/f/new", $"{Root}/b/f", $"{Root}/b/none"];

        // The first is a folder and stays one, the file and the other folder go
        Assert.IsTrue(DeviceFileCommands.ClearOtherKinds(_serial, paths, path => path != $"{Root}/b/f", out var error), error);
        Assert.AreEqual("a/f/sub dir/other=s3, a/f/sub dir/taken=s2", Files());
    }

    [TestMethod]
    public void Place_RefusesTheSameItem()
    {
        var before = Files();
        var alias = Root.Replace("/sdcard/", "/storage/emulated/0/");

        Assert.IsFalse(DeviceFileCommands.Place(_serial, $"{Root}/a/f", $"{alias}/a/f", true, out _, replace: true));
        Assert.IsFalse(DeviceFileCommands.Place(_serial, $"{Root}/a/f/new", $"{alias}/a/f/new", true, out _, replace: true));
        Assert.IsFalse(DeviceFileCommands.Place(_serial, $"{Root}/a/f/new", $"{alias}/a", true, out _, replace: true));
        Assert.AreEqual(before, Files());
    }
}

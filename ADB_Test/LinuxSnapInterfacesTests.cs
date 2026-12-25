using ADB_Explorer.Platform.Linux;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class LinuxSnapInterfacesTests
{
    [TestMethod]
    [DataRow("/snap/adb-explorer/x1/app/", "/snap/adb-explorer/x1", true)]
    [DataRow("/usr/lib/adb-explorer/", "/snap/code/200", false)]
    [DataRow("/snap/adb-explorer/x10/app/", "/snap/adb-explorer/x1", false)]
    [DataRow("/usr/lib/adb-explorer/", null, false)]
    [DataRow("/usr/lib/adb-explorer/", "", false)]
    public void OnlyAnAppInsideTheSnapCounts(string appFolder, string? snapFolder, bool expected)
        => Assert.AreEqual(expected, SnapInterfaces.IsInSnap(appFolder, snapFolder));

    [TestMethod]
    public void OnlyInterfacesKnownToBeDisconnectedAreMissing()
    {
        var missing = SnapInterfaces.Missing(["on", "off", "unknown"], name => name switch
        {
            "on" => true,
            "off" => false,
            _ => null,
        });

        CollectionAssert.AreEqual(new[] { "off" }, missing);
    }

    [TestMethod]
    [DataRow(0, "", true)]
    [DataRow(1, "", false)]
    [DataRow(1, "error: snapctl: snap \"adb-explorer\" has no plug or slot named \"x\"\n", null)]
    [DataRow(2, "", null)]
    public void SnapctlErrorsAreNotDisconnectedInterfaces(int exitCode, string error, bool? expected)
        => Assert.AreEqual(expected, SnapInterfaces.ResultOf(exitCode, error));

    [TestMethod]
    public void ConnectCommandsAreOnePerLine()
        => Assert.AreEqual("sudo snap connect adb-explorer:adb-support\nsudo snap connect adb-explorer:raw-usb",
                           SnapInterfaces.ConnectCommands("adb-explorer", ["adb-support", "raw-usb"]));
}

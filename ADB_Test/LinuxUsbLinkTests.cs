using ADB_Explorer.Platform.Linux;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class LinuxUsbLinkTests
{
    [TestMethod]
    [DataRow("1.5\n", "1.1")]
    [DataRow("12", "1.1")]
    [DataRow("480\n", "2.0")]
    [DataRow("5000", "3.0")]
    [DataRow("10000", "3.1")]
    [DataRow("20000", "3.2")]
    public void VersionOfSpeed_MapsSysfsSpeeds(string speed, string version)
        => Assert.AreEqual(version, UsbLink.VersionOfSpeed(speed));

    [TestMethod]
    public void VersionOfSpeed_UnknownIsNull()
        => Assert.IsNull(UsbLink.VersionOfSpeed("unknown"));
}

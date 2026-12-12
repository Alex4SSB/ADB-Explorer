using System.IO;
using ADB_Explorer.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class PermissionTextTests
{
    [TestMethod]
    public void EachOwnerClass_IsWrittenAsLsDoes()
    {
        // rwxr-x--x
        var mode = (UnixFileMode)0b111_101_001;

        Assert.AreEqual("rwx", PermissionText.User(mode));
        Assert.AreEqual("r-x", PermissionText.Group(mode));
        Assert.AreEqual("--x", PermissionText.Other(mode));
    }

    [TestMethod]
    public void NoPermissions_AreAllDashes()
    {
        Assert.AreEqual("---", PermissionText.User(UnixFileMode.None));
        Assert.AreEqual("---", PermissionText.Other(UnixFileMode.None));
    }
}

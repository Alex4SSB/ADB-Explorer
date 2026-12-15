using ADB_Explorer.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using static ADB_Explorer.Models.AdbExplorerConst;

namespace ADB_Test;

/// <summary>App backup checks that use the Windows app's helpers; the rest are in ADB_Test.</summary>
[TestClass]
public class AppBackupTests
{
    [TestMethod]
    public void AllFilesAreApks_AcceptsBackupAndRejectsGenericArchives()
    {
        Assert.IsTrue(FileHelper.AllFilesAreApks(["com.myapp.apkbkp"]));
        Assert.IsTrue(FileHelper.AllFilesAreApks(["app.apk", "mod.apex", "game.apkbkp"]));
        Assert.IsFalse(FileHelper.AllFilesAreApks(["com.myapp.tar.gz"]));
        Assert.IsFalse(FileHelper.AllFilesAreApks(["backup.zip"]));
        Assert.IsFalse(FileHelper.AllFilesAreApks(["app.apk", "notes.txt"]));
    }

    [TestMethod]
    public void ArchiveHelper_DoesNotTreatApkbkpAsTar()
    {
        Assert.AreEqual(ArchiveFamily.None, ArchiveHelper.GetFamily("com.myapp.apkbkp"));
        Assert.AreEqual(ArchiveFamily.None, ArchiveHelper.GetFamily("/sdcard/com.myapp.apkbkp"));
    }
}

using System.Linq;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

/// <summary>Empty tar archives, and how the listing shows them.</summary>
[TestClass]
public class ArchiveEditingTests
{
    [TestMethod]
    [DataRow("/sdcard/My files/New Archive.tar", "")]
    [DataRow("/sdcard/a.tar.gz", " -z")]
    public void EmptyArchive_HoldsOnlyItsFolder(string path, string compression)
    {
        var script = ArchiveEditing.BuildCreateTarArchiveScript(path, []);

        // Toybox refuses an archive without members
        Assert.IsFalse(script.Contains("/dev/null"), script);
        StringAssert.StartsWith(script, "cd \"/sdcard");
        StringAssert.EndsWith(script, $"{compression} --no-recursion .");
    }

    [TestMethod]
    public void Repack_OfAnEmptiedArchiveStillCreatesOne()
    {
        var script = ArchiveEditing.BuildRepackScript("/data/local/tmp/x/content", "/data/local/tmp/x/repack.tar", "/sdcard/a.tar", verbose: true);

        StringAssert.Contains(script, "then ls -A1 | ");
        StringAssert.EndsWith(script, " --no-recursion .; fi");
    }

    [TestMethod]
    public void Listing_LeavesOutTheRootEntry()
    {
        ArchiveEntry root = new(".", IsDirectory: true, 0, null);

        Assert.AreEqual(0, ArchiveListing.GetFileStats("/sdcard/a.tar", "", [root]).Count());

        var names = ArchiveListing.GetFileStats("/sdcard/a.tar", "", [root, new("one.txt", IsDirectory: false, 3, null)]).Select(f => f.FullName);
        CollectionAssert.AreEqual(new[] { "one.txt" }, names.ToArray());
    }

    [TestMethod]
    [DataRow("app.apk", "app", ".apk")]
    [DataRow("photo.jpg", "photo", ".jpg")]
    [DataRow("backup.tar.gz", "backup", ".tar.gz")]
    public void FilePath_SplitsTheExtension(string name, string noExtName, string extension)
    {
        FilePath file = new($"/sdcard/{name}");

        Assert.IsTrue(file.IsRegularFile);
        Assert.AreEqual(noExtName, file.NoExtName);
        Assert.AreEqual(extension, file.Extension);
    }
}

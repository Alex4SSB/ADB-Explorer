#nullable enable

using ADB_Explorer.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

/// <summary>Path rewriting in the navigation tree when a folder is renamed, moved or deleted.</summary>
[TestClass]
public class NavigationTreePathTests
{
    private const string Device = "SERIALABC";

    private static string Rewrite(string path, string oldPath, string newPath)
        => NavigationTreeViewModel.RewritePath(path, oldPath, newPath, Device);

    [TestMethod]
    public void Rename_RewritesTheFolderItself()
        => Assert.AreEqual("/sdcard/B", Rewrite("/sdcard/A", "/sdcard/A", "/sdcard/B"));

    [TestMethod]
    public void Rename_RewritesNestedFolders()
        => Assert.AreEqual("/sdcard/B/x/y", Rewrite("/sdcard/A/x/y", "/sdcard/A", "/sdcard/B"));

    [TestMethod]
    public void Rename_LeavesSiblingWithSamePrefix()
        => Assert.AreEqual("/sdcard/AB/x", Rewrite("/sdcard/AB/x", "/sdcard/A", "/sdcard/B"));

    [TestMethod]
    public void Rename_IgnoresTrailingSlash()
        => Assert.AreEqual("/sdcard/B/x", Rewrite("/sdcard/A/x/", "/sdcard/A/", "/sdcard/B"));

    [TestMethod]
    public void Rename_UnrelatedPathIsUnchanged()
        => Assert.AreEqual("/data/local/tmp", Rewrite("/data/local/tmp", "/sdcard/A", "/sdcard/B"));

    // The tree may hold /storage/emulated/0 while the rename reports /sdcard: equal folders already matched, children didn't
    [TestMethod]
    public void Rename_RewritesChildrenUnderAnotherInternalStorageAlias()
        => Assert.AreEqual("/sdcard/B/x", Rewrite("/storage/emulated/0/A/x", "/sdcard/A", "/sdcard/B"));

    [TestMethod]
    public void PathBelow_InternalStorageRoot()
    {
        Assert.AreEqual("/DCIM", NavigationTreeNode.PathBelow("/storage/emulated/0/DCIM", "/sdcard", Device));
        Assert.AreEqual("", NavigationTreeNode.PathBelow("/sdcard/", "/storage/self/primary", Device));
    }

    [TestMethod]
    public void PathBelow_NotInside()
    {
        Assert.IsNull(NavigationTreeNode.PathBelow("/sdcard/AB", "/sdcard/A", Device));
        Assert.IsNull(NavigationTreeNode.PathBelow("/sdcard", "/sdcard/A", Device));
        Assert.IsNull(NavigationTreeNode.PathBelow("/data/A", "/sdcard/A", Device));
    }
}

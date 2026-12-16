using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace ADB_Test;

[TestClass]
public class PhotoDirTests
{
    private static FileClassBase[] Files(params string[] names)
        => [.. names.Select(name => new FileClassBase(name, $"/sdcard/DCIM/{name}", AbstractFile.FileType.File))];

    private static readonly Func<string, bool> HeicAndVideo = extension => extension is ".heic" or ".mp4";

    [TestMethod]
    public void CommonPhotos_AreAPhotoDir()
    {
        Assert.IsTrue(PathHelper.IsPhotoDir(Files("a.jpg", "b.png", "c.webp", "d.gif", "e.jpeg")));
    }

    [TestMethod]
    public void HeicFolder_NeedsTheAppsCheck()
    {
        var files = Files("a.heic", "b.heic", "c.heic", "d.heic", "e.jpg");

        Assert.IsFalse(PathHelper.IsPhotoDir(files));
        Assert.IsTrue(PathHelper.IsPhotoDir(files, HeicAndVideo));
    }

    [TestMethod]
    public void MostlyOtherFiles_IsNotAPhotoDir()
    {
        Assert.IsFalse(PathHelper.IsPhotoDir(Files("a.heic", "b.txt", "c.pdf", "d.zip", "e.apk"), HeicAndVideo));
    }

    [TestMethod]
    public void FolderNamedLikeMedia_DoesntCountForTheAppsCheck()
    {
        FileClassBase[] files = [.. Files("a.heic", "b.heic", "c.heic", "d.heic"), new("e.mp4", "/sdcard/DCIM/e.mp4", AbstractFile.FileType.Folder)];

        Assert.IsFalse(PathHelper.IsPhotoDir(files, HeicAndVideo));
    }

    [TestMethod]
    public void EmptyFolder_IsNotAPhotoDir()
    {
        Assert.IsFalse(PathHelper.IsPhotoDir([], HeicAndVideo));
    }
}

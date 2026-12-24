using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Test;

[TestClass]
public class ClipboardImageTests
{
    private static FileClassBase Item(string name, FileType type) => new(name, $"/sdcard/{name}", type);

    [TestMethod]
    public void CanPasteAt_NothingOrOneFolder()
    {
        FileClassBase folder = Item("a", FileType.Folder), other = Item("b", FileType.Folder), file = Item("c.txt", FileType.File);

        Assert.IsTrue(ClipboardImage.CanPasteAt([], "device", isKeyboard: false));
        Assert.IsTrue(ClipboardImage.CanPasteAt([folder], "device", isKeyboard: false));
        Assert.IsFalse(ClipboardImage.CanPasteAt([file], "device", isKeyboard: false));
        Assert.IsFalse(ClipboardImage.CanPasteAt([file], "device", isKeyboard: true));

        // Only the keyboard pastes past a selection of several
        Assert.IsFalse(ClipboardImage.CanPasteAt([folder, other], "device", isKeyboard: false));
        Assert.IsTrue(ClipboardImage.CanPasteAt([folder, other], "device", isKeyboard: true));
    }

    [TestMethod]
    public void StagingFile_TakesTheNewNameAndGoesWithItsFolder()
    {
        var path = ClipboardImage.NewStagingFile();
        File.WriteAllText(path, "png");

        Assert.AreEqual(path, ClipboardImage.NameStagingFile(path, "a/b.png"), "a name the PC can't have");

        var named = ClipboardImage.NameStagingFile(path, "Screenshot 1.png");
        Assert.AreEqual("Screenshot 1.png", Path.GetFileName(named));
        Assert.AreEqual("png", File.ReadAllText(named));

        ClipboardImage.DeleteStagingFile(named);
        Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(named)));

        // Only a staging file's own folder is ever deleted
        var elsewhere = Directory.CreateTempSubdirectory("adbx-test-");
        var file = Path.Combine(elsewhere.FullName, "keep.png");
        File.WriteAllText(file, "png");
        ClipboardImage.DeleteStagingFile(file);
        Assert.IsTrue(File.Exists(file));
        elsewhere.Delete(recursive: true);
    }
}

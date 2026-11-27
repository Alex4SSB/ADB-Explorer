using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Test;

[TestClass]
public class FileActionRulesTests
{
    private static FileClassBase File(string name, FileType type = FileType.File, bool isLink = false)
        => new(name, $"/sdcard/{name}", type, isLink);

    private static FileActionsEnableBase Apply(FileActionContext context)
    {
        FileActionsEnableBase actions = new();
        FileActionRules.ApplyAll(context.Derive(), actions);

        return actions;
    }

    private static FileActionContext Folder(params FileClassBase[] selection) => new()
    {
        Selection = selection,
        IsExplorerVisible = true,
        ListingPath = "/sdcard",
        LocationCanWrite = true,
    };

    [TestMethod]
    public void WritableFolder_NoSelection_AllowsCreateOnly()
    {
        var actions = Apply(Folder());

        Assert.IsTrue(actions.NewEnabled);
        Assert.IsTrue(actions.ContextNewEnabled);
        Assert.IsTrue(actions.IsContextSortViewEnabled);
        Assert.IsFalse(actions.CutEnabled);
        Assert.IsFalse(actions.CopyEnabled);
        Assert.IsFalse(actions.RenameEnabled);
        Assert.IsFalse(actions.DeleteEnabled);
    }

    [TestMethod]
    public void WritableFolder_SingleFile_AllowsItemActions()
    {
        var actions = Apply(Folder(File("photo.jpg")));

        Assert.IsTrue(actions.CutEnabled);
        Assert.IsTrue(actions.CopyEnabled);
        Assert.IsTrue(actions.RenameEnabled);
        Assert.IsTrue(actions.DeleteEnabled);
        Assert.IsTrue(actions.PullEnabled);
        Assert.IsTrue(actions.IsCopyItemPathEnabled);
        Assert.IsTrue(actions.IsCopyAsImageEnabled);
        Assert.IsTrue(actions.UpdateModifiedEnabled);
        Assert.IsFalse(actions.ContextNewEnabled);
        Assert.IsFalse(actions.IsContextSortViewEnabled);
    }

    [TestMethod]
    public void ReadOnlyFolder_AllowsCopyButNotChanges()
    {
        var context = new FileActionContext
        {
            Selection = [File("a.txt"), File("b.txt")],
            IsExplorerVisible = true,
            ListingPath = "/sdcard",
            LocationCanWrite = false,
        };

        var actions = Apply(context);

        Assert.IsTrue(actions.CopyEnabled);
        Assert.IsTrue(actions.PullEnabled);
        Assert.IsFalse(actions.CutEnabled);
        Assert.IsFalse(actions.DeleteEnabled);
        Assert.IsFalse(actions.RenameEnabled, "Two items selected");
        Assert.IsFalse(actions.NewEnabled);
    }

    [TestMethod]
    public void BrokenLink_BlocksCopyAndCut()
    {
        var actions = Apply(Folder(File("gone", FileType.BrokenLink, isLink: true)));

        Assert.IsFalse(actions.CopyEnabled);
        Assert.IsFalse(actions.CutEnabled);
        Assert.IsFalse(actions.PullEnabled);
    }

    [TestMethod]
    public void AlreadyCut_DisablesCutOnly()
    {
        var file = File("a.txt");
        var actions = Apply(new FileActionContext
        {
            Selection = [file],
            IsExplorerVisible = true,
            ListingPath = "/sdcard",
            LocationCanWrite = true,
            CutIsMove = true,
        });

        Assert.IsFalse(actions.CutEnabled);
        Assert.IsTrue(actions.CopyEnabled);
    }

    [TestMethod]
    public void NoListing_DisablesCreateAndRename()
    {
        var actions = Apply(new FileActionContext
        {
            Selection = [File("a.txt")],
            ListingPath = "/sdcard",
            LocationCanWrite = true,
            HasDirList = false,
        });

        Assert.IsFalse(actions.NewEnabled);
        Assert.IsFalse(actions.ContextNewEnabled);
        Assert.IsFalse(actions.RenameEnabled);
    }
}

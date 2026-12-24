using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

/// <summary>The rules of the file list both apps share: typing a name, going back to a folder, Content row columns.</summary>
[TestClass]
public class ListRulesTests
{
    private static readonly string[] Names = ["Alarms", "Android", "DCIM", "Download"];

    [TestMethod]
    [DataRow("a", 0, -1, 0)]
    [DataRow("a", 1, 0, 1)]
    [DataRow("a", 1, 1, 0)]
    [DataRow("D", 1, 0, 2)]
    [DataRow("a", 2, 1, 0)]
    [DataRow("x", 1, 0, -1)]
    [DataRow("", 0, -1, -1)]
    [DataRow("\u0001", 0, -1, -1)]
    public void TypeToSelect_GoesAroundTheMatches(string text, int selectedCount, int selectedIndex, int expected)
        => Assert.AreEqual(expected, TypeToSelect.Find(Names, text, selectedCount, selectedIndex));

    [TestMethod]
    public void FindBackItem_IsTheFolderComeFrom()
    {
        string[] items = ["/sdcard/DCIM", "/sdcard/Download"];

        Assert.AreEqual("/sdcard/Download", InstanceNavHistory.FindBackItem(items, i => i, "/sdcard/Download", "/sdcard", null));
        Assert.IsNull(InstanceNavHistory.FindBackItem(items, i => i, "/sdcard/Music", "/sdcard", null));
    }

    [TestMethod]
    [DataRow(900, true, true, true)]
    [DataRow(700, false, true, true)]
    [DataRow(500, false, true, false)]
    [DataRow(300, false, false, false)]
    public void ContentRow_DropsDetailsAsItNarrows(double width, bool type, bool dateSize, bool dateLine)
        => Assert.AreEqual(new ContentRowLayout(type, dateSize, dateLine), ContentRowLayout.For(width));
}

using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using AdvancedSharpAdbClient.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class CopyPasteServiceBaseTests
{
    private static LogicalDeviceViewModel Device(string id)
        => new(LogicalDevice.From(new DeviceSnapshot(id, "Phone", DeviceStatus.Ok, DeviceType.Local, RootStatus.Unchecked, "", default)));

    private static readonly LogicalDeviceViewModel Phone = Device("SERIALABC");

    private static CopyPasteServiceBase Clipboard(ClipboardEffect effect, params string[] paths)
    {
        CopyPasteServiceBase service = new();
        service.SetDeviceItems(Phone, paths, effect);

        return service;
    }

    [TestMethod]
    public void Cut_IntoItsOwnFolder_IsBlocked()
        => Assert.IsTrue(Clipboard(ClipboardEffect.Move, "/sdcard/Download/a.jpg").IsPasteIntoSource("/sdcard/Download", Phone));

    [TestMethod]
    public void Cut_FromSeveralFolders_IsBlockedOnlyWhenAllAreThere()
    {
        Assert.IsFalse(Clipboard(ClipboardEffect.Move, "/sdcard/Download/a.jpg", "/sdcard/DCIM/b.jpg").IsPasteIntoSource("/sdcard/Download", Phone));
        Assert.IsTrue(Clipboard(ClipboardEffect.Move, "/sdcard/Download/a.jpg", "/sdcard/Download/b.jpg").IsPasteIntoSource("/sdcard/Download", Phone));
    }

    [TestMethod]
    public void Copy_IntoItsOwnFolder_IsAllowed()
        => Assert.IsFalse(Clipboard(ClipboardEffect.Copy, "/sdcard/Download/a.jpg").IsPasteIntoSource("/sdcard/Download", Phone));

    [TestMethod]
    public void Folder_IntoItself_IsBlocked()
    {
        var clipboard = Clipboard(ClipboardEffect.Copy, "/sdcard/Music");

        Assert.IsTrue(clipboard.IsPasteIntoSource("/sdcard/Music", Phone));
        Assert.IsTrue(clipboard.IsPasteIntoSource("/sdcard/Music/Albums", Phone));
        Assert.IsFalse(clipboard.IsPasteIntoSource("/sdcard/Musical", Phone));
    }

    [TestMethod]
    public void OtherDevice_SamePath_IsAllowed()
        => Assert.IsFalse(Clipboard(ClipboardEffect.Move, "/sdcard/Download/a.jpg").IsPasteIntoSource("/sdcard/Download", Device("SERIALXYZ")));

    [TestMethod]
    public void CutState_MarksOnlyTheItemsOnTheClipboard()
    {
        const string path = "/sdcard/a.txt";
        var clipboard = Clipboard(ClipboardEffect.Move, path);

        Assert.AreEqual(NodeCutState.Move, clipboard.CutStateOf(Phone, path));
        Assert.AreEqual(NodeCutState.None, clipboard.CutStateOf(Phone, "/sdcard/b.txt"));
        Assert.AreEqual(NodeCutState.None, clipboard.CutStateOf(Device("SERIALXYZ"), path));
        Assert.AreEqual(NodeCutState.Copy, Clipboard(ClipboardEffect.Copy, path).CutStateOf(Phone, path));

        clipboard.ClearItems();
        Assert.AreEqual(NodeCutState.None, clipboard.CutStateOf(Phone, path));
    }

    [TestMethod]
    public void ClearItems_LeavesNothingToPaste()
    {
        var clipboard = Clipboard(ClipboardEffect.Move, "/sdcard/a.txt");
        clipboard.ClearItems();

        Assert.IsFalse(clipboard.HasClipboardFiles);
        Assert.IsFalse(clipboard.IsFromDevice(Phone));
    }
}

using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using AdvancedSharpAdbClient.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using static ADB_Explorer.Models.AbstractFile;
using Plurals = ADB_Explorer.Strings.Plurals;

namespace ADB_Test;

/// <summary>The paste, archive and push target rules both apps share.</summary>
[TestClass]
public class PasteRulesTests
{
    private const string Id = "SERIALPASTE";
    private const string Folder = "/sdcard/Download";

    private static readonly LogicalDeviceViewModel Phone = Device(Id);

    private static LogicalDeviceViewModel Device(string id)
        => new(LogicalDevice.From(new DeviceSnapshot(id, "Phone", DeviceStatus.Ok, DeviceType.Local, RootStatus.Unchecked, "", default)));

    [ClassInitialize]
    public static void Initialize(TestContext _)
    {
        ShellCommands.DeviceCommands[Id] = new() { TarExists = true, UnzipExists = true };
        ArchivePath.ClearCachesForTests();
        ArchivePath.TestResolveIsRegularFile = (_, path) => System.IO.Path.HasExtension(path);
    }

    [ClassCleanup]
    public static void Cleanup()
    {
        ShellCommands.DeviceCommands.Remove(Id);
        ArchivePath.TestResolveIsRegularFile = null;
        ArchivePath.ClearCachesForTests();
    }

    private static FileClassBase Item(string name, FileType type = FileType.File) => new(name, $"{Folder}/{name}", type);

    private static CopyPasteServiceBase Clipboard(ClipboardEffect effect, params string[] paths)
    {
        CopyPasteServiceBase service = new();
        service.SetDeviceItems(Phone, paths, effect);

        return service;
    }

    private static (bool Menu, bool Keyboard) Paste(CopyPasteServiceBase clipboard, PasteRequest request, bool isAppDrive = false)
    {
        FileActionsEnableBase actions = new();
        FileActionRules.ApplyPaste(request, clipboard, actions, isAppDrive);

        return (actions.PasteEnabled, actions.IsKeyboardPasteEnabled);
    }

    private static FileActionContext Context(bool hasRoot = false, params FileClassBase[] selection) => new FileActionContext
    {
        Selection = selection,
        IsExplorerVisible = true,
        ListingPath = Folder,
        LocationCanWrite = true,
        Device = Phone,
        HasRoot = hasRoot,
    }.Derive();

    [TestMethod]
    public void PasteTarget_IsTheSelectedFolderOrTar()
    {
        string Target(params FileClassBase[] selection) => FileActionRules.PasteTarget(selection, Folder, Id);

        Assert.AreEqual(Folder, Target());
        Assert.AreEqual(Folder, Target(Item("a.txt")));
        Assert.AreEqual(Folder, Target(Item("a.zip")));
        Assert.AreEqual($"{Folder}/Sub", Target(Item("Sub", FileType.Folder)));
        Assert.AreEqual(Folder, Target(Item("Sub", FileType.Folder), Item("Other", FileType.Folder)));
        Assert.AreEqual($"{Folder}/a.tar/", Target(Item("a.tar")));
    }

    [TestMethod]
    public void Paste_IntoOpenOrSelectedFolder_IsAllowed()
    {
        var copied = Clipboard(ClipboardEffect.Copy, "/sdcard/Music/a.mp3");

        Assert.AreEqual((true, true), Paste(copied, new(Phone, [], Folder)));
        Assert.AreEqual((true, true), Paste(copied, new(Phone, [Item("Sub", FileType.Folder)], Folder)));
        Assert.AreEqual((false, false), Paste(copied, new(Phone, [Item("b.txt")], Folder)));
    }

    [TestMethod]
    public void Paste_WithSeveralSelected_IsByKeyboardOnly()
        => Assert.AreEqual((false, true), Paste(Clipboard(ClipboardEffect.Copy, "/sdcard/Music/a.mp3"), new(Phone, [Item("b.txt"), Item("c.txt")], Folder)));

    [TestMethod]
    public void Paste_OverTheCopiedFile_DuplicatesByKeyboardOnly()
    {
        PasteRequest request = new(Phone, [Item("a.txt")], Folder) { IsListed = path => path == $"{Folder}/a.txt" };

        Assert.AreEqual((false, true), Paste(Clipboard(ClipboardEffect.Copy, $"{Folder}/a.txt"), request));
        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Move, $"{Folder}/a.txt"), request));
    }

    [TestMethod]
    public void Paste_IntoItselfOrItsSource_IsBlocked()
    {
        PasteRequest inFolder = new(Phone, [], Folder);
        PasteRequest inSub = new(Phone, [Item("Sub", FileType.Folder)], Folder);

        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Move, $"{Folder}/a.txt"), inFolder));
        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Copy, $"{Folder}/Sub"), inSub));
        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Copy, $"{Folder}/Sub", $"{Folder}/a.txt"), inSub));
        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Copy, "/sdcard"), inFolder));
    }

    [TestMethod]
    public void Paste_InSearchResults_NeedsASelectedFolder()
    {
        var copied = Clipboard(ClipboardEffect.Copy, "/sdcard/Music/a.mp3");

        Assert.AreEqual((false, false), Paste(copied, new(Phone, [], Folder, IsSearchResults: true)));
        Assert.AreEqual((true, true), Paste(copied, new(Phone, [Item("Sub", FileType.Folder)], Folder, IsSearchResults: true)));
    }

    [TestMethod]
    public void Paste_IntoZip_IsBlocked()
        => Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Copy, "/sdcard/Music/a.mp3"), new(Phone, [], $"{Folder}/a.zip/")));

    [TestMethod]
    public void Paste_OfALinkOrWhereForbidden_IsBlocked()
    {
        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Link, "/sdcard/Music/a.mp3"), new(Phone, [], Folder)));
        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Copy, "/sdcard/Music/a.mp3"), new(Phone, [], Folder, IsForbidden: true)));
    }

    [TestMethod]
    public void Paste_IntoApps_TakesPackagesOnly()
    {
        PasteRequest request = new(Phone, [], "");

        Assert.AreEqual((true, false), Paste(Clipboard(ClipboardEffect.Copy, "/sdcard/a.apk", "/sdcard/b.APK"), request, isAppDrive: true));
        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Copy, "/sdcard/a.apk", "/sdcard/b.txt"), request, isAppDrive: true));
    }

    [TestMethod]
    public void PasteDescription_CountsItemsAndNamesOneApp()
    {
        Assert.AreEqual(Plurals.PasteCutItems(2), FileActionRules.PasteDescription(Clipboard(ClipboardEffect.Move, "/a", "/b"), isAppDrive: false));
        Assert.AreEqual(Plurals.PasteCopiedItems(1), FileActionRules.PasteDescription(Clipboard(ClipboardEffect.Copy, "/a"), isAppDrive: false));
        StringAssert.Contains(FileActionRules.PasteDescription(Clipboard(ClipboardEffect.Copy, "/sdcard/game.apk"), isAppDrive: true), "game");
        Assert.AreEqual(Plurals.InstallApks(2), FileActionRules.PasteDescription(Clipboard(ClipboardEffect.Copy, "/a.apk", "/b.apk"), isAppDrive: true));
    }

    [TestMethod]
    public void PasteLink_NeedsRootAndOneCopiedItem()
    {
        bool Enabled(CopyPasteServiceBase clipboard, bool hasRoot, string folder = "/data/local/tmp")
        {
            FileActionsEnableBase actions = new();
            FileActionRules.ApplyPasteLink(Context(hasRoot), actions, new(Phone, [], folder), clipboard);

            return actions.IsPasteLinkEnabled;
        }

        Assert.IsTrue(Enabled(Clipboard(ClipboardEffect.Copy, "/system/a"), hasRoot: true));
        Assert.IsTrue(Enabled(Clipboard(ClipboardEffect.Link, "/system/a"), hasRoot: true));
        Assert.IsFalse(Enabled(Clipboard(ClipboardEffect.Copy, "/system/a"), hasRoot: false));
        Assert.IsFalse(Enabled(Clipboard(ClipboardEffect.Move, "/system/a"), hasRoot: true));
        Assert.IsFalse(Enabled(Clipboard(ClipboardEffect.Copy, "/system/a", "/system/b"), hasRoot: true));
    }

    [TestMethod]
    public void Archives_OfferContentsUntilTheyAreCopied()
    {
        FileActionsEnableBase Apply(CopyPasteServiceBase clipboard, params FileClassBase[] selection)
        {
            var context = Context(selection: selection);
            FileActionsEnableBase actions = new();
            FileActionRules.ApplyAll(context, actions);
            FileActionRules.ApplyArchives(context, actions, Folder, clipboard);

            return actions;
        }

        var selected = Apply(new(), Item("a.tar"));
        Assert.IsTrue(selected.IsCopyContentsEnabled);
        Assert.IsTrue(selected.IsExtractHereEnabled);
        Assert.IsTrue(selected.IsCompressToContextEnabled);

        var contentsCopied = Apply(Clipboard(ClipboardEffect.Copy, $"{Folder}/a.tar/x.txt"), Item("a.tar"));
        Assert.IsFalse(contentsCopied.IsCopyContentsEnabled);
        Assert.IsFalse(contentsCopied.IsExtractHereEnabled);

        // A copied archive extracts into the folder it's pasted in
        var archiveCopied = Apply(Clipboard(ClipboardEffect.Copy, "/sdcard/b.tar"));
        Assert.IsTrue(archiveCopied.IsExtractHereEnabled);
        Assert.IsFalse(archiveCopied.IsCopyContentsEnabled);
        Assert.IsTrue(archiveCopied.IsCompressToEnabled.Value);
        Assert.IsFalse(archiveCopied.IsCompressToContextEnabled);

        Assert.IsFalse(Apply(new(), Item("a.txt")).IsExtractHereEnabled);
    }

    [TestMethod]
    [DataRow($"{Folder}/a.txt", "/sdcard/DCIM/b.txt", DisplayName = "The first is in the target")]
    [DataRow("/sdcard/DCIM/b.txt", $"{Folder}/a.txt", DisplayName = "The last is in the target")]
    public void Cut_FromSeveralFolders_PastesUnlessAllAreThere(string first, string second)
    {
        PasteRequest open = new(Phone, [], Folder);
        PasteRequest selected = new(Phone, [new("Download", Folder, FileType.Folder)], "/sdcard");

        Assert.AreEqual((true, true), Paste(Clipboard(ClipboardEffect.Move, first, second), open));
        Assert.AreEqual((true, true), Paste(Clipboard(ClipboardEffect.Move, first, second), selected));
        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Move, $"{Folder}/a.txt", $"{Folder}/b.txt"), open));
        Assert.AreEqual((false, false), Paste(Clipboard(ClipboardEffect.Move, $"{Folder}/a.txt", $"{Folder}/b.txt"), selected));
    }

    [TestMethod]
    public void SameNames_FromSeveralFolders_ArePulledAndPasted()
    {
        FileClassBase[] selection = [Item("x.txt"), new("X.txt", "/sdcard/DCIM/X.txt", FileType.File)];
        FileActionsEnableBase actions = new();
        FileActionRules.ApplyAll(Context(selection: selection), actions);

        // The conflict dialog asks which of them to take
        Assert.IsTrue(actions.PullEnabled);
        Assert.AreEqual((true, true), Paste(Clipboard(ClipboardEffect.Copy, [.. selection.Select(f => f.FullPath)]), new(Phone, [], "/sdcard/Music")));
        Assert.IsTrue(FileActionRules.AcceptsNames("/sdcard/Music", Phone, [.. selection.Select(f => f.FullPath)]));
    }

    [TestMethod]
    public void Pull_OfTheRoot_IsBlocked()
    {
        var root = new FileClassBase("/", "/", FileType.Folder);
        FileActionsEnableBase actions = new();
        FileActionRules.ApplyAll(Context(selection: root), actions);

        Assert.IsFalse(actions.PullEnabled);
    }
}

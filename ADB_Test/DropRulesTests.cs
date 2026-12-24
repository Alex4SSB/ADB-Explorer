using System.Linq;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using AdvancedSharpAdbClient.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using R = ADB_Explorer.Strings.Resources;

namespace ADB_Test;

/// <summary>What a drop does, the warnings on a selection, and how archives are described: the rules both apps share.</summary>
[TestClass]
public class DropRulesTests
{
    private const string Id = "SERIALDROP";
    private const string Folder = "/sdcard/Download";
    private const ClipboardEffect All = ClipboardEffect.Copy | ClipboardEffect.Move | ClipboardEffect.Link;

    private static readonly LogicalDeviceViewModel Phone = Device(Id);
    private static readonly LogicalDeviceViewModel Tablet = Device("SERIALOTHER");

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

    [TestMethod]
    [DataRow(All, false, false, false, true, ClipboardEffect.Move, DisplayName = "Within a device: move")]
    [DataRow(All, false, false, false, false, ClipboardEffect.Copy, DisplayName = "From elsewhere: copy")]
    [DataRow(All, true, false, false, true, ClipboardEffect.Copy, DisplayName = "Ctrl: copy")]
    [DataRow(All, false, true, false, false, ClipboardEffect.Move, DisplayName = "Shift: move")]
    [DataRow(All, false, false, true, true, ClipboardEffect.Link, DisplayName = "Alt: link")]
    [DataRow(ClipboardEffect.Copy, false, true, false, true, ClipboardEffect.None, DisplayName = "Shift where only copying is allowed")]
    [DataRow(ClipboardEffect.Copy, false, false, false, true, ClipboardEffect.Copy, DisplayName = "Only copying allowed")]
    [DataRow(ClipboardEffect.Move, true, false, false, true, ClipboardEffect.None, DisplayName = "Ctrl out of the recycle bin")]
    public void DropEffect_FollowsModifiers(ClipboardEffect allowed, bool ctrl, bool shift, bool alt, bool sameSource, ClipboardEffect expected)
        => Assert.AreEqual(expected, CopyPasteServiceBase.ResolveDropEffect(allowed, ctrl, shift, alt, sameSource));

    [TestMethod]
    public void AllowedDrop_DependsOnSourceAndTarget()
    {
        ClipboardEffect Allowed(string file, string target, LogicalDeviceViewModel to = null)
            => FileActionRules.AllowedDrop([file], Phone, target, to ?? Phone);

        const ClipboardEffect copyOrMove = ClipboardEffect.Copy | ClipboardEffect.Move;

        Assert.AreEqual(copyOrMove, Allowed($"{Folder}/a.txt", "/sdcard/DCIM"));
        Assert.AreEqual(ClipboardEffect.Copy, Allowed($"{Folder}/a.txt", Folder), "Its own folder only takes a copy");
        Assert.AreEqual(ClipboardEffect.None, Allowed($"{Folder}/dir", $"{Folder}/dir/sub"), "Not into itself");
        Assert.AreEqual(copyOrMove, Allowed($"{Folder}/dir", $"{Folder}/dir/sub", Tablet), "The same path on another device is another folder");

        var trashed = $"{AdbExplorerConst.RECYCLE_PATH}/a.txt";
        Assert.AreEqual(ClipboardEffect.Move, Allowed(trashed, Folder), "Only moved out of the recycle bin");
        Assert.AreEqual(ClipboardEffect.None, Allowed(trashed, Folder, Tablet));

        var member = $"{Folder}/x.zip/a.txt";
        Assert.AreEqual(ClipboardEffect.Copy, Allowed(member, Folder), "Archive members are extracted");
        Assert.AreEqual(ClipboardEffect.None, Allowed(member, $"{Folder}/y.tar/"), "Not from an archive into another");
    }

    [TestMethod]
    public void ActionNotes_SayWhatStandsInTheWay()
    {
        FileActionsEnableBase actions = new() { IsRegularItem = true };
        Assert.AreEqual(0, FileActionNote.Of(actions, hasSelection: true).Count);

        actions.IsCurrentLocationReadOnly = true;
        actions.IsRegularItem = false;
        CollectionAssert.AreEqual(new FileActionNote[] { new(R.S_POPUP_LOCATION_READ_ONLY, false) }, FileActionNote.Of(actions, hasSelection: false).ToArray());
        CollectionAssert.AreEqual(
            new FileActionNote[] { new(R.S_POPUP_LOCATION_READ_ONLY, false), new(R.S_POPUP_NON_FILE, true) },
            FileActionNote.Of(actions, hasSelection: true).ToArray());

        // The stricter rule's note stands for the other
        actions = new() { IsRegularItem = true, IsPastingIllegalNaming = true, IsSelectionIllegalNaming = true, IsSelectionIllegalOnWindows = true };
        CollectionAssert.AreEqual(
            new[] { R.S_POPUP_SELECTED_RESTRICTED_NAMING, R.S_POPUP_COPIED_RESTRICTED_NAMING },
            FileActionNote.Of(actions, hasSelection: true).Select(n => n.Text).ToArray());
    }

    [TestMethod]
    public void ArchiveDetails_DescribeArchivesAndMembers()
    {
        Assert.AreEqual(Folder, ArchiveDetails.ParentLocation(Folder, Id));
        Assert.AreEqual($"{Folder}/x.zip\n\u2192 docs", ArchiveDetails.ParentLocation($"{Folder}/x.zip/docs", Id));

        Assert.AreEqual(R.S_ARCHIVE_READ_ONLY, ArchiveDetails.ModificationTooltip("x.zip", Id));
        Assert.AreEqual(R.S_ARCHIVE_CAN_MODIFY, ArchiveDetails.ModificationTooltip("x.tar", Id));

        FileClassBase archive = new("x.zip", $"{Folder}/x.zip", AbstractFile.FileType.File);
        FileClassBase member = new("a.txt", $"{Folder}/x.zip/a.txt", AbstractFile.FileType.File);
        Assert.AreEqual($"{Folder}/x.zip", ArchiveDetails.SummaryPath(archive, Id));
        Assert.IsNull(ArchiveDetails.SummaryPath(member, Id));
    }
}

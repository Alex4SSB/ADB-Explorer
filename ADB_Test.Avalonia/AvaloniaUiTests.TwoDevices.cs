using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

/// <summary>
/// Items copied or moved to another phone. They need a second one on the same adb server, over USB or Wi-Fi,
/// and are skipped without it.
/// </summary>
public partial class AvaloniaUiTests
{
    private static string? _other;

    private static string OtherRoot => $"{_root}-other";

    private static string OnOther(string command) => ShellOn(_other!, command);

    /// <summary>The first other phone online; the first one may be listed again by its Wi-Fi address.</summary>
    private static string? FindOther()
    {
        var own = Shell("getprop ro.serialno").Trim();

        return OnlineSerials().FirstOrDefault(s => s != _serial && ShellOn(s, "getprop ro.serialno").Trim() != own);
    }

    private static void WithOther(string setup, Action test) => WithSeveralFolders(() =>
    {
        _other ??= FindOther();
        if (_other is null)
            Assert.Inconclusive("Two phones are needed.");

        OnOther($"mkdir -p '{OtherRoot}/dst' && cd '{OtherRoot}/dst' && {setup}");
        try
        {
            test();
        }
        finally
        {
            Assert.AreEqual("ok", App.Send($"device {_serial}"));
            OnOther($"rm -rf '{OtherRoot}'");
        }
    });

    private static string FilesOnOther(string folder) => FilesIn(OnOther, $"{OtherRoot}/{folder}");

    private static void OpenOther(string path, int count)
    {
        Assert.AreEqual("ok", App.Send($"device {_other}"));
        GoTo(path, count);
        Focus("list");
    }

    /// <summary>Cuts or copies the selection, and waits for it to be on the clipboard before anything else opens.</summary>
    private static void TakeSelected(bool isCut)
    {
        var (keys, action) = isCut ? ("ctrl+x", "CutEnabled") : ("ctrl+c", "CopyEnabled");
        PressKey(keys);
        App.SendUntil("actions", r => !r.Split(' ').Contains(action), ActionTimeout);
        CollectionAssert.DoesNotContain(Actions(), action);
    }

    /// <summary>A folder may be listed again soon after its phone is opened, which clears the selection.</summary>
    private static void SelectKept(string name)
    {
        for (var kept = 0; kept < 6; Thread.Sleep(250))
        {
            if (Selected() == 1)
            {
                kept++;
                continue;
            }

            kept = 0;
            Select(name);
        }

        Focus("list");
    }

    private static void PasteOnOther(string path, int count, string select = "")
    {
        OpenOther(path, count);
        if (select.Length > 0)
            SelectKept(select);

        App.SendUntil("actions", r => r.Split(' ').Contains("PasteEnabled"), ActionTimeout);
        CollectionAssert.Contains(Actions(), "PasteEnabled");
        PressKey("ctrl+v");
    }

    private const string TakenOnOther = "echo old > mf_taken.txt && touch -d 2001-01-01T00:00:00 mf_taken.txt";

    /// <summary>Each item keeps its name whatever folder it's from, and a file skipped inside a folder stays at its source.</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Two_PasteSeveral_DecidingEach(bool isCut) => WithOther(TakenOnOther, () =>
    {
        var before = DeviceFiles("src");
        SearchAll();
        TakeSelected(isCut);
        PasteOnOther($"{OtherRoot}/dst", 1);
        Answer("PerFile");

        WaitFiles(() => FilesOnOther("dst"), Newest);
        WaitFiles(() => DeviceFiles("src"), isCut ? LeftByACut : before);
        WaitAt($"{OtherRoot}/dst", 4);
    });

    /// <summary>One folder is moved in a way of its own.</summary>
    [TestMethod]
    public void Two_CutFolder_KeepsWhatWasSkipped() => WithOther("mkdir mf_dir && echo there > mf_dir/in.txt", () =>
    {
        GoTo($"{Several}/src/two é/deep er", 2);
        Select("mf_dir");
        Focus("list");
        TakeSelected(isCut: true);
        PasteOnOther($"{OtherRoot}/dst", 1);
        Answer("Skip");

        WaitFiles(() => FilesOnOther("dst"), "mf_dir/in.txt=there, mf_dir/own.txt=d3");
        Thread.Sleep(2000);
        StringAssert.Contains(DeviceFiles("src"), "two é/deep er/mf_dir/in.txt=d2");
    });

    /// <summary>Links aren't transferred, so the folder holding one stays, and the others are moved.</summary>
    [TestMethod]
    public void Two_CutFolders_KeepsTheOneWithALink() => WithOther("true", () =>
    {
        // The shared storage can't hold links
        var folder = $"/data/local/tmp/{_root[(_root.LastIndexOf('/') + 1)..]}";
        Shell($"mkdir -p '{folder}/plain' '{folder}/linked' && cd '{folder}' && echo 1 > plain/a.txt && echo 2 > linked/b.txt && ln -s b.txt linked/link");
        try
        {
            GoTo(folder, 2);
            Select("plain|linked");
            Focus("list");
            TakeSelected(isCut: true);
            PasteOnOther($"{OtherRoot}/dst", 0);

            WaitFiles(() => FilesOnOther("dst").Contains("linked/b.txt=2, ") && FilesOnOther("dst").EndsWith("plain/a.txt=1") ? "done" : FilesOnOther("dst"), "done");
            WaitFiles(() => string.Join(' ', Shell($"cd '{folder}' && ls . linked").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
                ".: linked linked: b.txt link");
        }
        finally
        {
            Shell($"rm -rf '{folder}'");
        }
    });

    [TestMethod]
    public void Two_ReplaceItemsOfAnotherKind() => WithOther("mkdir -p is_file/sub && echo old > is_file/sub/x && echo old > is_folder && echo k > keep", () =>
    {
        Shell($"mkdir -p '{Several}/kinds/is_folder/sub' && cd '{Several}/kinds' && echo new > is_file && echo new > is_folder/sub/y && echo new > third");
        GoTo($"{Several}/kinds", 3);
        Select("is_file|is_folder|third");
        Focus("list");
        TakeSelected(isCut: false);
        PasteOnOther($"{OtherRoot}/dst", 3);
        Answer("Replace");

        WaitFiles(() => FilesOnOther("dst"), "is_file=new, is_folder/sub/y=new, keep=k, third=new");
    });

    [TestMethod]
    public void Two_PasteArchiveContents() => WithOther("echo old > one.txt", () =>
    {
        Shell($"mkdir -p '{Several}/in/dir' && cd '{Several}/in' && echo 1 > one.txt && echo 2 > dir/two.txt && tar -cf ../mf.tar one.txt dir");
        GoTo(Several, 4);
        Select("mf.tar");
        Focus("list");
        Assert.AreEqual("ok", App.Send("command CopyArchiveContents"));
        Thread.Sleep(1000);
        PasteOnOther($"{OtherRoot}/dst", 1);
        Answer("Replace");

        WaitFiles(() => FilesOnOther("dst"), "dir/two.txt=2, one.txt=1");
    });

    /// <summary>What the tar already has stays, in the folders that merge too.</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Two_PasteSeveralIntoATar(bool isCut) => WithOther($"{TakenOnOther} && mkdir mf_dir && echo k > mf_dir/keep.txt && tar -cf ../mf.tar mf_taken.txt mf_dir", () =>
    {
        var before = DeviceFiles("src");
        SearchAll();
        TakeSelected(isCut);
        PasteOnOther(OtherRoot, 2, "mf.tar");
        Answer("PerFile");

        WaitFiles(() =>
        {
            OnOther($"cd '{OtherRoot}' && rm -rf out && mkdir out && tar -xf mf.tar -C out");
            return FilesOnOther("out");
        }, Newest.Replace("mf_dir/own", "mf_dir/keep.txt=k, mf_dir/own"));
        WaitFiles(() => DeviceFiles("src"), isCut ? LeftByACut : before);
    });

    /// <summary>A plain drag to another phone copies, as between drives.</summary>
    [TestMethod]
    public void Two_DragBetweenSplitPanes() => WithOther("mkdir target", () => WithTabs(() =>
    {
        GoTo($"{Several}/src", 3);
        App.Send("tabs split");
        App.SendUntil("tabs", r => r.Contains("split=side/second/"), ActionTimeout);
        OpenOther($"{OtherRoot}/dst", 1);

        var from = RowPoint("mf_taken.txt 0");
        var to = RowPoint("target 1");
        App.Drag(int.Parse(from[0]), int.Parse(from[1]), int.Parse(to[0]), int.Parse(to[1]));

        WaitFiles(() => FilesOnOther("dst"), "target/mf_taken.txt=new", App.Send("dragtrace"));
        StringAssert.Contains(DeviceFiles("src"), "mf_taken.txt=new");
    }));
}

#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace ADB_Test;

/// <summary>
/// Items taken together from folders at different depths, which only search results allow: each keeps its own name at the
/// target, and those that share one are asked about like files already there.
/// </summary>
public partial class WpfDeviceUiTests
{
    private static string Several => $"{_root}/several";

    private const string FreeName = "mf_free é.txt";

    /// <summary>
    /// Two files and two folders share their names, the later ones newer (a phone's clock may have been reset to 2010); one file has its name taken in the target, and one is alone.
    /// </summary>
    private static void WithSeveralFolders(Action test)
    {
        Shell($"mkdir -p '{Several}/dst' '{Several}/src/one/mf_dir' '{Several}/src/two é/deep er/mf_dir' && cd '{Several}'"
            + " && echo 1 > src/one/mf_same.txt && echo 2 > 'src/two é/deep er/mf_same.txt'"
            + " && echo d1 > src/one/mf_dir/in.txt && echo d2 > 'src/two é/deep er/mf_dir/in.txt' && echo d3 > 'src/two é/deep er/mf_dir/own.txt'"
            + $" && echo new > src/mf_taken.txt && echo old > dst/mf_taken.txt && echo free > 'src/two é/{FreeName}'"
            + " && touch -d 2001-01-01T00:00:00 src/one/mf_same.txt src/one/mf_dir/in.txt dst/mf_taken.txt");
        try
        {
            test();
        }
        finally
        {
            Shell($"rm -rf '{Several}'");
        }
    }

    /// <summary>Every file under the folder with its text, as "path=text".</summary>
    private static string DeviceFiles(string folder) => FilesIn(Shell, $"{Several}/{folder}");

    private static string FilesIn(Func<string, string> shell, string path)
        => string.Join(", ", shell($"cd '{path}' && find . -type f | while IFS= read -r f; do echo \"$f=`cat \"$f\"`\"; done")
            .Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => l[2..]).Order(StringComparer.Ordinal));

    private static string LocalFiles(string folder)
        => string.Join(", ", Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => $"{Path.GetRelativePath(folder, f).Replace('\\', '/')}={File.ReadAllText(f).Trim()}").Order(StringComparer.Ordinal));

    private static void WaitFiles(Func<string> read, string expected, string message = "")
    {
        var files = "";
        for (var deadline = DateTime.UtcNow + ShellTimeout; DateTime.UtcNow < deadline; Thread.Sleep(250))
        {
            try
            {
                files = read();
            }
            catch (IOException)
            {
                // Still being written
                continue;
            }

            if (files == expected)
                return;
        }

        Assert.AreEqual(expected, files, $"{message} {App.Send("operations")}");
    }

    /// <summary>Searches the source folder and selects all that's found.</summary>
    private static void SearchAll()
    {
        GoTo($"{Several}/src", 3);
        Assert.AreEqual("ok", App.Send("search mf_"));
        var state = App.SendUntil("state", r => r.Contains("search=True") && r.Contains("listing=False") && ItemCount(r) == 6, ActionTimeout);
        Assert.AreEqual(6, ItemCount(state), state);
        Select($"mf_same.txt|mf_dir|mf_taken.txt|{FreeName}");
        Focus("list");
    }

    private static void PasteInto(string path, int count, string keys)
    {
        App.Send($"key {keys}");
        GoTo(path, count);
        Focus("list");
        WaitAction("PasteEnabled", on: true);
        App.Send("key Ctrl+V");
    }

    /// <summary>Answers the dialogs; deciding each picks the newer files.</summary>
    private static void Answer(string choice)
    {
        var title = WaitDialog(open: true);
        Assert.AreNotEqual("none", title, "The shared names weren't asked about");
        Assert.AreEqual("ok", App.SendUntil($"conflict {choice}", r => r == "ok", ActionTimeout), $"'{title}' {App.Send("dialog")}");
        if (choice != "PerFile")
            return;

        App.SendUntil("dialog", r => r != "none" && r != title, ActionTimeout);
        Assert.AreEqual("ok", App.Send("dialogaccept"));
    }

    private const string Newest = $"mf_dir/in.txt=d2, mf_dir/own.txt=d3, {FreeName}=free, mf_same.txt=2, mf_taken.txt=new";
    private const string LeftByACut = "one/mf_dir/in.txt=d1, one/mf_same.txt=1";

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Several_PasteIntoAFolder_DecidingEach(bool isCut) => WithSeveralFolders(() =>
    {
        var before = DeviceFiles("src");
        SearchAll();
        PasteInto($"{Several}/dst", 1, isCut ? "Ctrl+X" : "Ctrl+C");
        Answer("PerFile");

        WaitFiles(() => DeviceFiles("dst"), Newest);
        WaitFiles(() => DeviceFiles("src"), isCut ? LeftByACut : before);
        WaitAt($"{Several}/dst", 4);
    });

    /// <summary>What's skipped stays at the source, and nothing is lost.</summary>
    [TestMethod]
    [DataRow("SkipConflicts", "old")]
    [DataRow("Replace", "new")]
    public void Several_CutIntoAFolder_KeepsOneOfEachName(string choice, string taken) => WithSeveralFolders(() =>
    {
        SearchAll();
        PasteInto($"{Several}/dst", 1, "Ctrl+X");
        Answer(choice);

        WaitFiles(() => DeviceFiles($"dst").Contains("own.txt=d3") && DeviceFiles("dst").Contains("mf_same.txt=") ? "done" : DeviceFiles("dst"), "done");
        Thread.Sleep(1000);

        var (source, target) = (DeviceFiles("src"), DeviceFiles("dst"));
        StringAssert.Contains(target, $"mf_taken.txt={taken}");
        StringAssert.Contains(target, $"{FreeName}=free");
        foreach (var (name, older, newer) in new[] { ("mf_same.txt", "1", "2"), ("mf_dir/in.txt", "d1", "d2") })
        {
            var (moved, left) = target.Contains($"{name}={older}") ? (older, newer) : (newer, older);
            StringAssert.Contains(target, $"{name}={moved}", target);
            StringAssert.Contains(source, $"{name}={left}", source);
            Assert.DoesNotContain($"{name}={moved}", source, source);
        }

        Assert.AreEqual(taken == "old", source.Contains("mf_taken.txt=new"), source);
    });

    [TestMethod]
    public void Several_CanceledPasteChangesNothing() => WithSeveralFolders(() =>
    {
        var before = DeviceFiles(".");
        SearchAll();
        PasteInto($"{Several}/dst", 1, "Ctrl+X");
        WaitDialog(open: true);
        Assert.AreEqual("ok", App.Send("dialogcancel"));
        WaitDialog(open: false);
        Thread.Sleep(1000);
        Assert.AreEqual(before, DeviceFiles("."));
    });

    /// <summary>An item already in the folder gets a copy's name, and the others are asked about only among themselves and with what's there.</summary>
    [TestMethod]
    public void Several_CopyIntoTheFolderOfOne() => WithSeveralFolders(() =>
    {
        SearchAll();
        PasteInto($"{Several}/src/one", 2, "Ctrl+C");
        Answer("PerFile");

        WaitFiles(() => DeviceFiles("src/one"),
            $"mf_dir - Copy 1/in.txt=d1, mf_dir/in.txt=d2, mf_dir/own.txt=d3, {FreeName}=free, mf_same - Copy 1.txt=1, mf_same.txt=2, mf_taken.txt=new");
    });

    [TestMethod]
    public void Several_PasteIntoATar() => WithSeveralFolders(() =>
    {
        // The archive isn't open when it's pasted on, so what's in it has to be read first
        Shell($"cd '{Several}/dst' && tar -cf ../mf.tar mf_taken.txt");
        SearchAll();
        App.Send("key Ctrl+C");
        GoTo(Several, 3);
        Select("mf.tar");
        Focus("list");
        WaitAction("PasteEnabled", on: true);
        App.Send("key Ctrl+V");
        Answer("PerFile");

        WaitFiles(() =>
        {
            Shell($"cd '{Several}' && rm -rf out && mkdir out && tar -xf mf.tar -C out");
            return DeviceFiles("out");
        }, Newest);
    });

    /// <summary>Windows gets the results in their folders, so names they share don't clash there.</summary>
    [TestMethod]
    public void Several_DragToWindowsFolder() => WithSeveralFolders(() =>
    {
        var target = NewLocalFolder();
        try
        {
            SearchAll();
            var reply = App.Send($"dragto {target}");
            Assert.IsTrue(reply.StartsWith("ok"), reply);

            WaitFiles(() => LocalFiles(target), DeviceFiles("src"));
        }
        finally
        {
            Directory.Delete(target, true);
        }
    });

    [TestMethod]
    public void Several_Pull() => WithSeveralFolders(() =>
    {
        var target = NewLocalFolder();
        File.WriteAllText(Path.Combine(target, "mf_taken.txt"), "old");
        File.SetLastWriteTime(Path.Combine(target, "mf_taken.txt"), new DateTime(2001, 1, 1));

        // A folder where a file arrives inside a merged one, and a file where a folder does
        Directory.CreateDirectory(Path.Combine(target, "mf_dir", "own.txt", "sub"));
        try
        {
            SearchAll();
            Assert.AreEqual("ok", App.Send($"pull {target}"));
            Answer("Replace");

            WaitFiles(() => LocalFiles(target).Contains("own.txt=d3") && LocalFiles(target).Split(", ").Length == 5 ? "done" : LocalFiles(target), "done");
            var files = LocalFiles(target);
            StringAssert.Contains(files, "mf_taken.txt=new");
            StringAssert.Contains(files, $"{FreeName}=free");

            // The results stay open
            StringAssert.Contains(App.Send("state"), "search=True");
        }
        finally
        {
            Directory.Delete(target, true);
        }
    });
}

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

/// <summary>Copying on the device as the Windows app does: folders merge, taken names ask, and a copy in place gets its own name.</summary>
public partial class AvaloniaUiTests
{
    private static string CopyFolder => $"{_root}/copying";

    private static string ReadCopied(string path) => Shell($"cat '{CopyFolder}/{path}' 2>/dev/null").Trim();

    private static void WithCopyFolders(Action test)
    {
        Shell($"mkdir -p '{CopyFolder}/src/dir/sub' '{CopyFolder}/dst/dir' && echo new > '{CopyFolder}/src/dir/a.txt' && echo b > '{CopyFolder}/src/dir/sub/b.txt'"
            + $" && echo old > '{CopyFolder}/dst/dir/a.txt' && echo own > '{CopyFolder}/dst/dir/own.txt' && touch -d 2001-01-01T00:00:00 '{CopyFolder}/dst/dir/a.txt'");
        try
        {
            test();
        }
        finally
        {
            Shell($"rm -rf '{CopyFolder}'");
        }
    }

    [TestMethod]
    [DataRow("Copy", "Skip", "old", DisplayName = "Copy, skipping the taken file")]
    [DataRow("Cut", "Skip", "old", DisplayName = "Move, skipping the taken file")]
    [DataRow("Copy", "", "new", DisplayName = "Copy, replacing the taken file")]
    [DataRow("Cut", "", "new", DisplayName = "Move, replacing the taken file")]
    public void Move_FolderOntoFolder_Merges(string command, string choice, string expected) => WithCopyFolders(() =>
    {
        GoTo($"{CopyFolder}/src", 1);
        Select("dir");
        Assert.AreEqual("ok", App.Send($"command {command}"));
        GoTo($"{CopyFolder}/dst", 1);
        Assert.AreEqual("ok", App.SendUntil("command Paste", r => r == "ok", ActionTimeout));
        Assert.AreNotEqual("none", WaitDialog(open: true), "Pasting didn't ask about the taken file inside the folder");
        Assert.AreEqual("ok", App.Send(choice.Length > 0 ? $"conflict {choice}" : "dialogaccept"));

        WaitFor(() => ReadCopied("dst/dir/sub/b.txt"), r => r == "b");
        WaitFor(() => ReadCopied("dst/dir/a.txt"), r => r == expected);
        Assert.AreEqual("own", ReadCopied("dst/dir/own.txt"), "The folder was replaced rather than merged");
        Assert.AreEqual("", Shell($"ls -d '{CopyFolder}/dst/dir/dir' 2>/dev/null").Trim(), "The folder was nested in the existing one");

        // What a move leaves out stays where it was; the rest is gone
        if (command == "Copy")
            Assert.AreEqual("b", ReadCopied("src/dir/sub/b.txt"));
        else
            WaitFor(() => Shell($"cd '{CopyFolder}/src' && find . -type f").Trim(), r => r == (choice == "Skip" ? "./dir/a.txt" : ""));
    });

    /// <summary>Copied into its own folder an item gets the name of a copy, without asking.</summary>
    [TestMethod]
    public void Move_CopyInPlace_NamesACopy() => WithCopyFolders(() =>
    {
        GoTo($"{CopyFolder}/src/dir", 2);
        Select("a.txt");
        Assert.AreEqual("ok", App.Send("command Copy"));
        Select("");
        Assert.AreEqual("ok", App.SendUntil("command Paste", r => r == "ok", ActionTimeout));
        WaitAt($"{CopyFolder}/src/dir", 3);
        Assert.AreEqual("none", App.Send("dialog"));
        Assert.AreEqual("new", ReadCopied("src/dir/a - Copy 1.txt"), Shell($"ls '{CopyFolder}/src/dir'"));
    });

    /// <summary>The checklist next to the name box follows the typing.</summary>
    [TestMethod]
    public void Rename_ChecksTheNameAsTyped()
    {
        Select(FileB);
        Focus("list");
        App.Key("F2");
        WaitRenaming(true);
        try
        {
            App.SendUntil("hints", r => r.Contains("Unique = True"), ActionTimeout);

            App.Key("ctrl+a");
            App.Type(FileA);

            var hints = App.SendUntil("hints", r => r.Contains("Unique = False"), ActionTimeout);
            StringAssert.Contains(hints, "Unique = False", hints);
            StringAssert.Contains(hints, "UnixLegal = True", hints);
        }
        finally
        {
            App.Key("Escape");
            WaitRenaming(false);
        }
    }

    /// <summary>An archive's details tell what's in it, and its members' how they are packed.</summary>
    [TestMethod]
    public void Pane_Details_DescribeAnArchive() => WithCopyFolders(() => WithPane("details", () =>
    {
        if (!HasUnzip())
            Assert.Inconclusive("The phone has no unzip to list a zip with.");

        var zip = Path.Combine(Path.GetTempPath(), $"adbx-{Guid.NewGuid():N}.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "a.txt", "sub/b.txt" })
            {
                using StreamWriter writer = new(archive.CreateEntry(name).Open());
                writer.Write(new string('a', 5000));
            }
        }

        Adb("-s", _serial!, "push", zip, $"{CopyFolder}/pack.zip");
        File.Delete(zip);

        GoTo($"{CopyFolder}/pack.zip/", 2);
        var pane = App.SendUntil("pane", r => r.Contains("header=pack.zip ") && r.Contains("=2 |"), PaneTimeout);
        StringAssert.Contains(pane, "=2 |", "The packed files weren't counted");
        StringAssert.Contains(pane, "%;", "No compression ratio");

        Select("a.txt");
        pane = App.SendUntil("pane", r => r.Contains("header=a.txt ") && r.Contains("CRC-32="), PaneTimeout);
        StringAssert.Contains(pane, "Deflate", "No compression method");
        StringAssert.Contains(pane, "CRC-32=", "No checksum");
    }));
}

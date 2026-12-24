using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    /// <summary>A tar opens as a folder; Copy contents pastes its members elsewhere, and Extract here unpacks them beside it.</summary>
    [TestMethod]
    public void Archive_BrowseCopyContentsAndExtract()
    {
        var folder = $"{_root}/arc";
        var archive = $"{folder}/pack.tar";
        Shell($"mkdir -p '{folder}/src/sub' '{folder}/out' && echo a > '{folder}/src/a.txt' && echo b > '{folder}/src/sub/b.txt'"
            + $" && cd '{folder}/src' && tar -cf '{archive}' a.txt sub && cd / && rm -r '{folder}/src'");

        try
        {
            GoTo(folder, 2);

            // Into the archive and one of its folders
            Assert.AreEqual("ok", App.Send("activate pack.tar"));
            WaitAt($"{archive}/", 2);
            Assert.AreEqual("ok", App.Send("activate sub"));
            WaitAt($"{archive}/sub", 1);
            CollectionAssert.DoesNotContain(Actions(), "PasteEnabled", "Nothing is pasted into an archive");

            GoTo(folder, 2);
            Select("pack.tar");
            Assert.AreEqual("ok", App.Send("command CopyArchiveContents"));
            App.SendUntil("actions", r => r.Contains("PasteEnabled"), ActionTimeout);
            GoTo($"{folder}/out", 0);
            Assert.AreEqual("ok", App.Send("command Paste"));
            var copied = WaitFor(() => Shell($"cat '{folder}/out/a.txt' '{folder}/out/sub/b.txt' 2>/dev/null"), r => r.Contains('a') && r.Contains('b'));
            StringAssert.Matches(copied, new System.Text.RegularExpressions.Regex("a\\s+b"));

            // Not offered while the clipboard holds the archive's contents, as in the Windows app
            GoTo(folder, 2);
            Select("pack.tar");
            Assert.DoesNotContain("IsExtractHereEnabled", App.Send("actions"));
            Select("out");
            Assert.AreEqual("ok", App.Send("command Copy"));
            Select("pack.tar");
            App.SendUntil("actions", r => r.Contains("IsExtractHereEnabled"), ActionTimeout);
            Assert.AreEqual("ok", App.Send("command ExtractArchiveHere"));
            var extracted = WaitFor(() => Shell($"cat '{folder}/a.txt' '{folder}/sub/b.txt' 2>/dev/null"), r => r.Contains('a') && r.Contains('b'));
            StringAssert.Matches(extracted, new System.Text.RegularExpressions.Regex("a\\s+b"));
            WaitAt(folder, 4);
            StringAssert.Contains(App.SendUntil("operations", r => r.Contains("Extract:Completed"), ActionTimeout), "Extract:Completed");
        }
        finally
        {
            Shell($"rm -rf '{folder}'");
        }
    }

    /// <summary>
    /// The archive menus offer the formats whose compression the phone's tar names and whose tool it has,
    /// read here from the phone itself; a phone without zstd gets no .tar.zst.
    /// </summary>
    [TestMethod]
    public void Archive_OffersOnlyTheDevicesFormats()
    {
        GoTo(_root, TopCount);

        var help = Shell("tar --help 2>&1");
        List<string> expected = [".tar"];
        foreach (var (extension, tool) in new[] { (".tar.gz", "gzip"), (".tar.bz2", "bzip2"), (".tar.xz", "xz"), (".tar.zst", "zstd") })
        {
            if (Regex.IsMatch(help, $@"\b{tool}\b") && Shell($"command -v {tool}").Trim().Length > 0)
                expected.Add(extension);
        }

        Assert.AreEqual(string.Join(' ', expected), App.Send("tarformats"));
    }

    /// <summary>Compress to makes a .tar.gz of the selection; inside it, paste, rename, new folder and delete repack it.</summary>
    [TestMethod]
    public void Archive_CompressAndEditInsideTar()
    {
        var folder = $"{_root}/arc2";
        var archive = $"{folder}/pack.tar.gz";
        Shell($"mkdir -p '{folder}/sub' && echo a > '{folder}/a.txt' && echo b > '{folder}/sub/b.txt' && echo c > '{folder}/c.txt'");
        string Members() => Shell($"tar -tzf '{archive}' 2>/dev/null");

        try
        {
            GoTo(folder, 3);
            Select("a.txt|sub");
            Assert.AreEqual("ok", App.Send("compress .tar.gz sel"));
            Assert.AreEqual("ok", App.Send("commitname pack.tar.gz"));
            var packed = WaitFor(Members, r => r.Contains("sub/b.txt"));
            StringAssert.Contains(packed, "a.txt");
            WaitAt(folder, 4);
            StringAssert.Contains(App.SendUntil("operations", r => r.Contains("Compress:Completed"), ActionTimeout), "Compress:Completed");

            // Paste a file from outside into the archive
            Select("c.txt");
            Assert.AreEqual("ok", App.Send("command Copy"));
            Assert.AreEqual("ok", App.Send("activate pack.tar.gz"));
            WaitAt($"{archive}/", 2);
            Assert.AreEqual("ok", App.SendUntil("command Paste", r => r == "ok", ActionTimeout));
            WaitAt($"{archive}/", 3);
            StringAssert.Contains(Members(), "c.txt");

            Select("c.txt");
            Assert.AreEqual("ok", App.Send("command Rename"));
            Assert.AreEqual("ok", App.Send("commitname d.txt"));
            var renamed = WaitFor(Members, r => r.Contains("d.txt"));
            Assert.IsFalse(renamed.Contains("c.txt"), renamed);
            WaitAt($"{archive}/", 3);

            // The count is the same before the rename's reload, which would drop an item added before it
            App.SendUntil("operations", r => r.Contains("Rename:Completed:Rename: c.txt"), ActionTimeout);
            App.SendUntil("state", r => r.Contains("listing=False"), ActionTimeout);
            App.SendUntil("select d.txt", r => r == "ok", ActionTimeout);

            Assert.AreEqual("ok", App.Send("command NewFolder"));
            Assert.AreEqual("ok", App.Send("commitname made"));
            StringAssert.Contains(WaitFor(Members, r => r.Contains("made")), "made");
            WaitAt($"{archive}/", 4);

            Select("a.txt");
            // File actions stay off until the reload after the new folder ends
            Assert.AreEqual("ok", App.SendUntil("command Delete", r => r == "ok", ActionTimeout));
            WaitDialog(open: true);
            Assert.AreEqual("ok", App.Send("dialogaccept"));
            var deleted = WaitFor(Members, r => !r.Split('\n').Any(l => l.Trim() == "a.txt"));
            Assert.IsFalse(deleted.Split('\n').Any(l => l.Trim() == "a.txt"), deleted);
            WaitAt($"{archive}/", 3);

            var operations = App.SendUntil("operations", r => r.Contains("Delete:Completed"), ActionTimeout);
            foreach (var type in new[] { "Copy", "Rename", "Update", "Delete" })
            {
                StringAssert.Contains(operations, $"{type}:Completed", operations);
            }
        }
        finally
        {
            CloseDialog();
            Shell($"rm -rf '{folder}'");
        }
    }

    /// <summary>Into a tar: a drag onto it and an upload; out of it: a pull; and a member edited in the preview.</summary>
    [TestMethod]
    public void Archive_DragUploadPullAndPreviewEdit()
    {
        var folder = $"{_root}/arc3";
        var archive = $"{folder}/pack.tar";
        Shell($"mkdir -p '{folder}/src' && echo m > '{folder}/src/m.txt' && echo d > '{folder}/moved.txt'"
            + $" && cd '{folder}/src' && tar -cf '{archive}' m.txt && cd / && rm -r '{folder}/src'");
        string Members() => Shell($"tar -tf '{archive}' 2>/dev/null");

        var local = Path.Combine(Path.GetTempPath(), $"adbx_arc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(local);
        var upload = Path.Combine(local, "uploaded.txt");
        File.WriteAllText(upload, "u");
        var pulled = Path.Combine(local, "pulled");
        Directory.CreateDirectory(pulled);

        try
        {
            GoTo(folder, 2);
            var from = RowPoint("moved.txt");
            var to = RowPoint("pack.tar");
            App.Drag(int.Parse(from[0]), int.Parse(from[1]), int.Parse(to[0]), int.Parse(to[1]));
            StringAssert.Contains(WaitFor(Members, r => r.Contains("moved.txt")), "moved.txt", App.Send("dragtrace"));
            Assert.AreEqual("gone", WaitFor(() => Shell($"[ -e '{folder}/moved.txt' ] && echo here || echo gone").Trim(), r => r == "gone"));
            WaitAt(folder, 1);

            Assert.AreEqual("ok", App.Send("activate pack.tar"));
            WaitAt($"{archive}/", 2);
            Assert.AreEqual("ok", App.Send($"push {upload}"));
            StringAssert.Contains(WaitFor(Members, r => r.Contains("uploaded.txt")), "uploaded.txt");
            WaitAt($"{archive}/", 3);

            Select("m.txt");
            Assert.AreEqual("ok", App.Send($"pull {pulled}"));
            var pulledFile = Path.Combine(pulled, "m.txt");
            Assert.AreEqual("m", WaitFor(() => File.Exists(pulledFile) ? File.ReadAllText(pulledFile).Trim() : "", r => r.Length > 0));

            WithPane("preview", () =>
            {
                Select("m.txt");
                var loaded = App.SendUntil("pane", r => r.Contains("preview=Text") && r.Contains("text=m"), PaneTimeout);
                StringAssert.Contains(loaded, "readonly=False", loaded);

                Assert.AreEqual("ok", App.Send("pane type Z"));
                App.SendUntil("pane", r => r.Contains("unsaved=True"), PaneTimeout);
                Assert.AreEqual("ok", App.Send("pane save"));
                App.SendUntil("pane", r => r.Contains("unsaved=False"), ActionTimeout);

                Assert.AreEqual("m\nZ", WaitFor(() => Shell($"tar -xOf '{archive}' m.txt").Replace("\r", "").TrimEnd('\n'), r => r.Contains('Z')));
            });
        }
        finally
        {
            Shell($"rm -rf '{folder}'");
            Directory.Delete(local, recursive: true);
        }
    }
}

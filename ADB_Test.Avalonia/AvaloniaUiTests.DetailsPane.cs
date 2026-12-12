using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

/// <summary>The details and preview pane: what it shows for one item, several, none, and editing a text file.</summary>
public partial class AvaloniaUiTests
{
    // The stat for the owner and dates takes well under a second on the phone
    private static readonly TimeSpan PaneTimeout = TimeSpan.FromSeconds(5);

    [TestMethod]
    public void Pane_Details_DescribeOneFile()
    {
        WithPane("details", () =>
        {
            Select(FileA);

            var pane = App.SendUntil("pane", r => r.Contains($"header={FileA} ") && r.Contains("perms=") && !r.Contains("perms= | mounts=0"), PaneTimeout);

            StringAssert.Contains(pane, "note=False", pane);
            StringAssert.Contains(pane, $"={_root};", pane);
            StringAssert.Matches(pane, new System.Text.RegularExpressions.Regex(@"perms=[^|]*rw"), pane);
        });
    }

    /// <summary>A folder's size and content are counted on the device when View size is pressed, as the Windows app's.</summary>
    [TestMethod]
    public void Pane_Details_ViewSizeCountsTheFolder()
    {
        WithPane("details", () =>
        {
            Select(FolderName);

            var before = App.SendUntil("pane", r => r.Contains($"header={FolderName} ") && r.EndsWith("viewsize=True"), PaneTimeout);
            StringAssert.EndsWith(before, "viewsize=True", before);

            Assert.AreEqual("ok", App.Send("pane viewsize"));
            var after = App.SendUntil("pane", r => r.Contains($"header={FolderName} ") && r.EndsWith("viewsize=False"), PaneTimeout);
            StringAssert.Matches(after, new System.Text.RegularExpressions.Regex(@"rows=.*=\d.*\d"), after);
        });
    }

    [TestMethod]
    public void Pane_Details_SeveralItemsShowTheNote()
    {
        WithPane("details", () =>
        {
            Select($"{FileA}|{FileB}");

            var pane = App.SendUntil("pane", r => r.Contains("note=True"), PaneTimeout);

            StringAssert.Contains(pane, "header=2 ", pane);
        });
    }

    [TestMethod]
    public void Pane_Details_NothingSelectedDescribesTheFolder()
    {
        WithPane("details", () =>
        {
            Select("");

            var name = Path.GetFileName(_root);
            var pane = App.SendUntil("pane", r => r.Contains($"header={name} "), PaneTimeout);

            StringAssert.Contains(pane, $"header={name} ", pane);
            StringAssert.Contains(pane, "note=False", pane);
        });
    }

    [TestMethod]
    public void Pane_Preview_FolderHasNoPreview()
    {
        WithPane("preview", () =>
        {
            Select(FolderName);

            var pane = App.SendUntil("pane", r => r.Contains("preview=Message"), PaneTimeout);

            StringAssert.Contains(pane, "preview=Message", pane);
        });
    }

    [TestMethod]
    public void Pane_Preview_EditsAndSavesText()
    {
        WithPane("preview", () =>
        {
            try
            {
                Select(FileA);

                var loaded = App.SendUntil("pane", r => r.Contains("preview=Text") && r.Contains("text=a"), PaneTimeout);
                StringAssert.Contains(loaded, "unsaved=False", loaded);

                Assert.AreEqual("ok", App.Send("pane type Z"));
                var edited = App.SendUntil("pane", r => r.Contains("unsaved=True"), PaneTimeout);
                StringAssert.Contains(edited, "unsaved=True", edited);

                Assert.AreEqual("ok", App.Send("pane save"));
                var saved = App.SendUntil("pane", r => r.Contains("unsaved=False"), ActionTimeout);
                StringAssert.Contains(saved, "unsaved=False", saved);

                Assert.AreEqual("a\nZ", Shell($"cat '{_root}/{FileA}'").Replace("\r", "").TrimEnd('\n'));
            }
            finally
            {
                Shell($"echo a > '{_root}/{FileA}'");
            }
        });
    }

    /// <summary>Opens the pane in <paramref name="mode"/>, runs the test, then closes it in details mode for the others.</summary>
    private static void WithPane(string mode, Action test)
    {
        Assert.AreEqual("ok", App.Send($"pane {mode}"));
        Assert.AreEqual("ok", App.Send("pane open"));

        try
        {
            test();
        }
        finally
        {
            App.Send("pane details");
            App.Send("pane close");
            Select("");
        }
    }
}

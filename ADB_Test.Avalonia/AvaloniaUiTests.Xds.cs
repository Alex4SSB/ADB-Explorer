using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    /// <summary>
    /// A file dragged out of the window into Nemo is saved by XDS: Nemo names its folder, and the file is pulled there.
    /// Needs Nemo, so it runs on Mint and other systems that have it.
    /// </summary>
    [TestMethod]
    public void Xds_DragIntoNemoPullsTheFile()
    {
        if (!File.Exists("/usr/bin/nemo"))
            Assert.Inconclusive("Nemo isn't installed.");

        if (!App.SendUntil("xds", r => !r.StartsWith("pending", StringComparison.Ordinal), ActionTimeout).StartsWith("Supported", StringComparison.Ordinal))
            Assert.Inconclusive($"XDS isn't usable here: {App.Send("xds")}");

        const string name = "xds_me.txt";
        Shell($"echo xds > '{_root}/{name}'");
        GoTo($"{_root}/{FolderName}", 1);
        GoTo(_root, TopCount + 1);

        var target = Directory.CreateTempSubdirectory("adbx-xds-").FullName;
        using var nemo = StartNemo(target);
        try
        {
            var from = RowPoint(name);
            App.DragOut(int.Parse(from[0]), int.Parse(from[1]), 1150, 500);

            var saved = Path.Combine(target, name);
            static string Content(string path) => File.Exists(path) ? File.ReadAllText(path).Trim() : "";

            // The pull creates the file before it writes it
            for (var wait = Stopwatch.StartNew(); Content(saved) != "xds" && wait.Elapsed < ActionTimeout; Thread.Sleep(200))
            {
            }

            Assert.AreEqual("xds", Content(saved), $"trace: {App.Send("dragtrace")} | {App.Send("xdstrace")}");
        }
        finally
        {
            nemo.Kill(entireProcessTree: true);
            Shell($"rm -f '{_root}/{name}'");
            Directory.Delete(target, true);
        }
    }

    /// <summary>Files copied in Nemo and pasted in the app are pushed to the open folder.</summary>
    [TestMethod]
    public void Nemo_PasteFromNemoPushes() => FromNemo("nemo_paste.txt", (source, window) =>
    {
        App.KeyTo(window, "ctrl+a");
        App.KeyTo(window, "ctrl+c");

        // The app hears of the copy while Nemo still has focus, as on Windows
        App.SendUntil("sysclip", r => r == "nemo_paste.txt", ActionTimeout);
        Assert.AreEqual("nemo_paste.txt", App.Send("sysclip"), "The copy in Nemo didn't reach the app");

        // Activating the app reads the system clipboard. Below the rows, as a selected folder would be the one pasted into
        var row = RowPoint(FolderName);
        App.Click(int.Parse(row[0]), int.Parse(row[1]) + 120);
        Thread.Sleep(500);
        App.Key("ctrl+v");
    });

    /// <summary>A file dragged from Nemo onto the app's list is pushed to the open folder.</summary>
    [TestMethod]
    public void Nemo_DropFromNemoPushes() => FromNemo("nemo_drop.txt", (source, window) =>
    {
        App.KeyTo(window, "ctrl+a");
        var (left, top) = App.ScreenOrigin();
        var to = RowPoint(FolderName);

        // Nemo's first icon, right of its side pane and below its toolbar
        App.DragScreen(NemoX + 250, NemoY + 140, left + int.Parse(to[0]), top + int.Parse(to[1]) + 120);
    });

    private const int NemoX = 800;
    private const int NemoY = 0;

    private static void FromNemo(string name, Action<string, string> act)
    {
        if (!File.Exists("/usr/bin/nemo"))
            Assert.Inconclusive("Nemo isn't installed.");

        GoTo(_root, TopCount);
        var source = Directory.CreateTempSubdirectory("adbx-nemo-").FullName;
        File.WriteAllText(Path.Combine(source, name), "pushed");
        using var nemo = StartNemo(source);
        try
        {
            var window = App.WindowOfClass("nemo", TimeSpan.FromSeconds(30))!;

            // Select all in any other folder would push the files there, such as the test app's own data folders
            var folder = Path.GetFileName(source);
            for (var wait = Stopwatch.StartNew(); !App.WindowName(window).StartsWith(folder, StringComparison.Ordinal) && wait.Elapsed < ActionTimeout; Thread.Sleep(200))
            {
            }

            Assert.StartsWith(folder, App.WindowName(window), "Nemo didn't open the test's folder");
            act(source, window);

            var pushed = false;
            for (var wait = Stopwatch.StartNew(); !pushed && wait.Elapsed < ActionTimeout; Thread.Sleep(200))
            {
                pushed = Shell($"cat '{_root}/{name}' 2>/dev/null").Trim() == "pushed";
            }

            if (!pushed)
                App.Screenshot(Path.Combine(Path.GetTempPath(), $"adbx-{name}.png"));

            Assert.IsTrue(pushed, $"{name} wasn't pushed; trace: {App.Send("dragtrace")}");

            // Only the test's file arrives
            var listed = Shell($"ls -A '{_root}'").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            CollectionAssert.DoesNotContain(listed, folder, string.Join(' ', listed));
        }
        finally
        {
            nemo.Kill(entireProcessTree: true);
            Shell($"rm -f '{_root}/{name}'");
            Directory.Delete(source, true);
            RemoveStrayPushes();
        }
    }

    /// <summary>Folders of the test's own machine that a wrong selection could push to the phone; none are the user's.</summary>
    private static void RemoveStrayPushes()
        => Shell("cd /sdcard/Download && rm -rf adbx-ui-test-* adbx-nemo-* adbx-xds-*");

    // Nemo on the right half, the app on the left
    private static Process StartNemo(string folder)
    {
        var nemo = App.StartOnDisplay("dbus-run-session", "--", "nemo", "--no-desktop", folder);
        App.Place(null, 0, 0, 760, 860);
        var window = App.WindowOfClass("nemo", TimeSpan.FromSeconds(30));
        if (window is null)
        {
            nemo.Kill(entireProcessTree: true);
            Assert.Fail("Nemo's window didn't show");
        }

        App.Place(window, NemoX, NemoY, 580, 860);
        Thread.Sleep(1000);

        return nemo;
    }
}

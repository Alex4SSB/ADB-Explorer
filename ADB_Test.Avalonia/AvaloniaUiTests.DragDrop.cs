using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    [TestMethod]
    public void Drag_FileOntoFolderMovesIt() => DragOntoFolder();

    /// <summary>The press that starts the drag also moves focus to that pane.</summary>
    [TestMethod]
    public void Drag_InUnfocusedSplitPane() => WithTabs(() =>
    {
        App.Send("tabs split");
        App.SendUntil("tabs", r => r.Contains("split=side/second/"), ActionTimeout);
        DragOntoFolder(firstPane: true);
    });

    private static void DragOntoFolder(bool firstPane = false)
    {
        const string name = "drag_me.txt";
        Shell($"echo d > '{_root}/{name}'");
        GoTo($"{_root}/{FolderName}", 1);
        GoTo(_root, TopCount + 1);

        // The first pane lists the new file too, then the second takes focus back
        if (firstPane)
        {
            App.Send("tabs focus 0");
            GoTo($"{_root}/{FolderName}", 1);
            GoTo(_root, TopCount + 1);
            App.Send("tabs focus 1");
            App.SendUntil("tabs", r => r.Contains("split=side/second/"), ActionTimeout);
        }

        try
        {
            var pane = firstPane ? " 0" : "";
            var from = RowPoint(name + pane);
            var to = RowPoint(FolderName + pane);
            App.Drag(int.Parse(from[0]), int.Parse(from[1]), int.Parse(to[0]), int.Parse(to[1]));

            var moved = false;
            for (var wait = Stopwatch.StartNew(); !moved && wait.Elapsed < ActionTimeout; Thread.Sleep(200))
            {
                moved = Shell($"ls '{_root}/{FolderName}'").Contains(name);
            }

            Assert.IsTrue(moved, $"from {string.Join(' ', from)} to {string.Join(' ', to)}, trace: {App.Send("dragtrace")}");
        }
        finally
        {
            Shell($"rm -f '{_root}/{name}' '{_root}/{FolderName}/{name}'");
            GoTo($"{_root}/{FolderName}", 1);
        }
    }

    /// <summary>Escape during a drag cancels it: the file stays where it was.</summary>
    [TestMethod]
    public void Drag_EscapeCancels() => DragCancelled(() => App.Key("Escape"));

    /// <summary>The drag image follows the pointer out of the window, rather than being cut at its edge.</summary>
    [TestMethod]
    public void Drag_ImageLeavesTheWindow()
    {
        var hints = "";
        var edge = 0;
        DragCancelled(() =>
        {
            var window = App.ScreenBounds();
            edge = window.X + window.Width;
            App.Move(window.Width + 60, 300);
            hints = App.SendUntil("draghints", r => ImageLeft(r) > edge, ActionTimeout);
            App.Key("Escape");
        });

        Assert.IsGreaterThan(edge, ImageLeft(hints), hints);

        static int ImageLeft(string hints)
            => int.TryParse(hints.Split("at=")[^1].Split(',')[0], out var left) ? left : -1;
    }

    /// <summary>A right click during a drag cancels it, and opens no menu under the pointer.</summary>
    [TestMethod]
    public void Drag_RightClickCancels()
    {
        DragCancelled(() => App.ClickHere(3));

        Assert.AreEqual("none", App.Send("menu"), "The right click reached the list");
    }

    private static void DragCancelled(Action cancel)
    {
        const string name = "drag_cancel.txt";
        Shell($"echo d > '{_root}/{name}'");
        GoTo($"{_root}/{FolderName}", 1);
        GoTo(_root, TopCount + 1);

        try
        {
            var from = RowPoint(name);
            var to = RowPoint(FolderName);
            App.Drag(int.Parse(from[0]), int.Parse(from[1]), int.Parse(to[0]), int.Parse(to[1]), cancel);

            var result = App.SendUntil("dragtrace", r => r.Contains("result="), ActionTimeout);
            Assert.Contains("result=None", result, result);
            Assert.DoesNotContain(name, Shell($"ls '{_root}/{FolderName}'"));
        }
        finally
        {
            App.Key("Escape");
            Shell($"rm -f '{_root}/{name}' '{_root}/{FolderName}/{name}'");
            GoTo($"{_root}/{FolderName}", 1);
        }
    }

    private static string[] RowPoint(string row)
    {
        var point = App.SendUntil($"rowpoint {row}", r => !r.StartsWith("error"), ActionTimeout);
        Assert.DoesNotStartWith("error", point, $"tabs: {App.Send("tabs")}");

        return point.Split(' ');
    }
}

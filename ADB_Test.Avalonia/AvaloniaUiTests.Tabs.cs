using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

/// <summary>Explorer tabs and split view: opening, closing, switching, and each pane keeping its own location.</summary>
public partial class AvaloniaUiTests
{
    [TestMethod]
    public void Tabs_CtrlT_OpensAndCtrlW_Closes()
    {
        WithTabs(() =>
        {
            Focus("list");
            App.Key("ctrl+t");

            var opened = App.SendUntil("tabs", r => r.StartsWith("count=2 active=1 shown=2 "), ActionTimeout);
            StringAssert.StartsWith(opened, "count=2 active=1 shown=2 ", opened);

            // The new tab shows the drives, so the hidden list can't take focus; the window gets the key
            App.Key("ctrl+w");

            var closed = App.SendUntil("tabs", r => r.StartsWith("count=1 active=0 shown=1 "), ActionTimeout);
            StringAssert.StartsWith(closed, "count=1 active=0 shown=1 ", closed);
            WaitAt(_root, TopCount);
        });
    }

    [TestMethod]
    public void Tabs_EachKeepsItsLocation()
    {
        WithTabs(() =>
        {
            App.Send("tabs dup");
            WaitAt(_root, TopCount);

            GoTo($"{_root}/{FolderName}", 1);

            App.Send("tabs select 0");
            WaitAt(_root, TopCount);

            App.Send("tabs select 1");
            WaitAt($"{_root}/{FolderName}", 1);

            var tabs = App.Send("tabs");
            StringAssert.Contains(tabs, $"=:{_root} | ", tabs);
            StringAssert.EndsWith(tabs, $"{FolderName}=:{_root}/{FolderName}", tabs);
        });
    }

    /// <summary>A point the app reports, read until two reads agree, so a strip still laying out a new tab isn't measured.</summary>
    private static (int X, int Y) Point(string command)
    {
        var previous = "";
        var reply = App.SendUntil(command, r =>
        {
            var stable = !r.StartsWith("error") && r == previous;
            previous = r;
            if (!stable)
                Thread.Sleep(50);

            return stable;
        }, ActionTimeout);
        var parts = reply.Split(' ');

        return (int.Parse(parts[0]), int.Parse(parts[1]));
    }

    /// <summary>A tab dragged along the strip takes its new place.</summary>
    [TestMethod]
    public void Tabs_DragReorders()
    {
        GoTo($"{_root}/{FolderName}", 1);

        WithTabs(() =>
        {
            App.Send("tabs new");
            StringAssert.StartsWith(App.SendUntil("tabs", r => r.StartsWith("count=2 "), ActionTimeout), "count=2 ");
            var from = Point("tabpoint 1");
            var to = Point("tabpoint 0");

            App.Drag(from.X, from.Y, to.X, to.Y);

            var tabs = App.SendUntil("tabs", r => r.EndsWith($"/{FolderName}"), ActionTimeout);
            Assert.EndsWith($"/{FolderName}", tabs, tabs);
            Assert.DoesNotContain("active=-1", tabs, tabs);
        });
    }

    /// <summary>A folder dropped on the tab strip opens in a new tab.</summary>
    [TestMethod]
    public void Tabs_FolderDroppedOnStripOpens()
    {
        GoTo(_root, TopCount);

        WithTabs(() =>
        {
            var row = Point($"rowpoint {FolderName}");
            var tab = Point("tabpoint 0");

            App.Drag(row.X, row.Y, tab.X, tab.Y);

            var tabs = App.SendUntil("tabs", r => r.StartsWith("count=2 "), ActionTimeout);
            StringAssert.StartsWith(tabs, "count=2 ", tabs);
            Assert.Contains($"/{FolderName}", tabs, tabs);
        });
    }

    /// <summary>A drive card from the drive view dropped on the tab strip opens that drive in a new tab.</summary>
    [TestMethod]
    public void Tabs_DriveDroppedOnStripOpens()
    {
        WithTabs(() =>
        {
            Assert.AreEqual("ok", App.Send("command ShowDrives"));
            App.SendUntil("drivepoint 0", r => !r.StartsWith("error", StringComparison.Ordinal), ActionTimeout);
            var drive = Point("drivepoint 0");
            var tab = Point("tabpoint 0");

            App.Drag(drive.X, drive.Y, tab.X, tab.Y);

            var tabs = App.SendUntil("tabs", r => r.StartsWith("count=2 "), ActionTimeout);
            StringAssert.StartsWith(tabs, "count=2 ", $"{tabs} trace: {App.Send("dragtrace")}");
        });
    }

    /// <summary>A tab dropped on its own pane splits that tab.</summary>
    [TestMethod]
    public void Tabs_DragOntoPaneSplits()
    {
        WithTabs(() =>
        {
            var from = Point("tabpoint 0");
            var pane = Point("panepoint 0");

            App.Drag(from.X, from.Y, pane.X, pane.Y);

            var tabs = App.SendUntil("tabs", r => !r.Contains("split=none"), ActionTimeout);
            Assert.DoesNotContain("split=none", tabs, tabs);
        });
    }

    /// <summary>A right click anywhere on a tab opens its menu, as in the Windows app.</summary>
    [TestMethod]
    public void Tabs_RightClickOpensMenu()
    {
        var point = App.SendUntil("tabpoint 0", r => !r.StartsWith("error"), ActionTimeout).Split(' ');

        try
        {
            App.Click(int.Parse(point[0]), int.Parse(point[1]), button: 3);

            Assert.AreEqual("open", App.SendUntil("menu", r => r == "open", ActionTimeout));
        }
        finally
        {
            App.Key("Escape");
        }
    }

    /// <summary>An inactive tab opens its menu too, without becoming active, as in the Windows app.</summary>
    [TestMethod]
    public void Tabs_RightClickInactiveTabOpensMenu()
    {
        WithTabs(() =>
        {
            App.Send("tabs new");
            App.SendUntil("tabs", r => r.StartsWith("count=2 "), ActionTimeout);
            App.Send("tabs select 0");
            var point = Point("tabpoint 1");
            Assert.AreEqual("none", App.SendUntil("menu", r => r == "none", TimeSpan.FromSeconds(2)), App.Send("menudetail"));

            try
            {
                App.Click(point.X, point.Y, button: 3);

                Assert.AreEqual("open", App.SendUntil("menu", r => r == "open", ActionTimeout));
                StringAssert.Contains(App.Send("tabs"), "active=0");
            }
            finally
            {
                App.Key("Escape");
            }
        });
    }

    /// <summary>A dragged tab shows its image, the strip's pill over the strip, and over a pane the half it splits with its tooltip.</summary>
    [TestMethod]
    public void Tabs_DragShowsHints()
    {
        GoTo(_root, TopCount);

        WithTabs(() =>
        {
            var row = Point($"rowpoint {FolderName}");
            App.Send("tabs new");
            App.SendUntil("tabs", r => r.StartsWith("count=2 "), ActionTimeout);
            App.Send("tabs select 0");
            var tab = Point("tabpoint 1");
            var first = Point("tabpoint 0");
            string? overStrip = null, overPane = null;

            App.Drag(tab.X, tab.Y, row.X, row.Y, () => overPane = App.Send("draghints"));
            App.SendUntil("draghints", r => r.Contains("ghost=False"), ActionTimeout);
            // The drop merged the tab into a split: a second tab again for the strip drag
            App.Send("tabs unsplit");
            App.Send("tabs new");
            App.SendUntil("tabs", r => r.StartsWith("count=2 "), ActionTimeout);
            App.Send("tabs select 0");
            tab = Point("tabpoint 1");
            first = Point("tabpoint 0");
            App.Drag(tab.X, tab.Y, first.X, first.Y, () => overStrip = App.Send("draghints"));

            StringAssert.Contains(overStrip, "ghost=True", overStrip);
            StringAssert.Contains(overStrip, "pill=True", overStrip);
            StringAssert.Contains(overPane, "split=", overPane);
            Assert.DoesNotContain("split=none", overPane!, overPane);
            Assert.DoesNotContain("label=none", overPane!, overPane);
            StringAssert.Contains(App.SendUntil("draghints", r => r.Contains("ghost=False"), ActionTimeout), "split=none pill=False");
        });
    }

    [TestMethod]
    public void Tabs_CtrlTab_Cycles()
    {
        WithTabs(() =>
        {
            App.Send("tabs dup");
            App.Send("tabs select 0");

            Focus("list");
            App.Key("ctrl+Tab");
            var next = App.SendUntil("tabs", r => r.StartsWith("count=2 active=1 "), ActionTimeout);
            StringAssert.StartsWith(next, "count=2 active=1 ", next);

            Focus("list");
            App.Key("ctrl+Tab");
            var wrapped = App.SendUntil("tabs", r => r.StartsWith("count=2 active=0 "), ActionTimeout);
            StringAssert.StartsWith(wrapped, "count=2 active=0 ", wrapped);
        });
    }

    [TestMethod]
    public void Split_ShowsTwoPanesThatNavigateApart()
    {
        WithTabs(() =>
        {
            App.Send("tabs split");
            var split = App.SendUntil("tabs", r => r.Contains("split=side/second/views2/"), ActionTimeout);
            StringAssert.Contains(split, $"split=side/second/views2/second:{_root} ", split);

            // The split pane starts where the tab was; going into a folder there leaves the first pane alone
            GoTo($"{_root}/{FolderName}", 1);

            App.Send("tabs focus 0");
            WaitAt(_root, TopCount);
            StringAssert.Contains(App.Send("tabs"), $"split=side/first/views2/second:{_root}/{FolderName} ");

            App.Send("tabs focus 1");
            WaitAt($"{_root}/{FolderName}", 1);
        });
    }

    [TestMethod]
    public void Split_SwapOrientAndClose()
    {
        WithTabs(() =>
        {
            App.Send("tabs split");
            GoTo($"{_root}/{FolderName}", 1);

            App.Send("tabs swap");
            var swapped = App.SendUntil("tabs", r => r.Contains($"second:{_root} "), ActionTimeout);
            StringAssert.Contains(swapped, $"second:{_root} ", swapped);

            App.Send("tabs orient");
            var stacked = App.SendUntil("tabs", r => r.Contains("split=stacked/"), ActionTimeout);
            StringAssert.Contains(stacked, "split=stacked/", stacked);

            App.Send("tabs unsplit");
            var closed = App.SendUntil("tabs", r => r.Contains("split=none"), ActionTimeout);
            StringAssert.StartsWith(closed, "count=1 active=0 shown=1 split=none", closed);
        });
    }

    [TestMethod]
    public void Split_ClickFocusesThePane()
    {
        WithTabs(() =>
        {
            App.Send("tabs split");
            App.SendUntil("tabs", r => r.Contains("split=side/second/"), ActionTimeout);

            var point = App.SendUntil("panepoint 0", r => !r.StartsWith("error"), ActionTimeout).Split(' ');
            App.Click(int.Parse(point[0]), int.Parse(point[1]));
            var first = App.SendUntil("tabs", r => r.Contains("split=side/first/"), ActionTimeout);
            StringAssert.Contains(first, "split=side/first/", $"clicked {string.Join(' ', point)}, press: {App.Send("lastpress")} :: {App.Send("splitbounds")}");
        });
    }

    /// <summary>Runs the test from one tab, then closes every tab but the first for the others.</summary>
    private static void WithTabs(Action test)
    {
        StringAssert.StartsWith(App.Send("tabs"), "count=1 ");

        try
        {
            test();
        }
        finally
        {
            App.Send("tabs unsplit");
            while (!App.Send("tabs").StartsWith("count=1 "))
            {
                App.Send("tabs select 1");
                App.Send("tabs close");
            }

            App.Send("tabs select 0");
        }
    }
}

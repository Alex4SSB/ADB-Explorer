using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    /// <summary>Enter on a selected folder opens it, as in the Windows app.</summary>
    [TestMethod]
    public void Enter_OpensSelectedFolder()
    {
        GoTo(_root, TopCount);
        Select(FolderName);
        Focus("list");

        App.Key("Return");

        WaitAt($"{_root}/{FolderName}", 1);
    }

    /// <summary>The mouse's back and forward buttons step through the pane's history.</summary>
    [TestMethod]
    public void MouseButtons_GoBackAndForward()
    {
        GoTo(_root, TopCount);
        GoTo($"{_root}/{FolderName}", 1);
        var point = App.SendUntil("panepoint", r => !r.StartsWith("error"), ActionTimeout).Split(' ');

        App.Click(int.Parse(point[0]), int.Parse(point[1]), button: 8);
        WaitAt(_root, TopCount);

        App.Click(int.Parse(point[0]), int.Parse(point[1]), button: 9);
        WaitAt($"{_root}/{FolderName}", 1);
    }

    /// <summary>A page opened from a folder is a step in the tab's history: it names the tab, and Back returns to the folder.</summary>
    [TestMethod]
    public void Page_IsStepInTabHistory()
    {
        GoTo($"{_root}/{FolderName}", 1);

        Assert.AreEqual("ok", App.Send("page Settings"));
        var tabs = App.Send("tabs");
        Assert.DoesNotContain($"{FolderName}=", tabs, tabs);

        Assert.AreEqual("ok", App.Send("nav back"));
        Assert.Contains("page=None", App.SendUntil("state", r => r.Contains("page=None"), ActionTimeout));
        WaitAt($"{_root}/{FolderName}", 1);
        Assert.Contains($"{FolderName}=", App.Send("tabs"));
    }

    /// <summary>
    /// The Devices page is a history step too: it's listed in the history menu, and Back from a folder reaches it.
    /// As the Windows app's menu, the current step isn't listed.
    /// </summary>
    [TestMethod]
    public void DevicesPage_IsInHistory()
    {
        Assert.AreEqual("ok", App.Send("page Devices"));
        Assert.AreEqual("ok", App.Send("page None"));
        GoTo($"{_root}/{FolderName}", 1);

        const string devices = "Devices";
        var history = App.Send("history").Split('|');
        Assert.Contains(devices, history, string.Join('|', history));
        Assert.DoesNotContain($"{_root}/{FolderName}", history, string.Join('|', history));

        // Leaving the page may have recorded the folder it showed before as a step of its own
        for (var step = 0; step < 2 && !App.Send("state").Contains("page=Devices"); step++)
            Assert.AreEqual("ok", App.SendUntil("nav back", r => r == "ok", ActionTimeout));

        Assert.Contains("page=Devices", App.SendUntil("state", r => r.Contains("page=Devices"), ActionTimeout));
        history = App.Send("history").Split('|');
        Assert.DoesNotContain(devices, history, string.Join('|', history));
        Assert.Contains($"{_root}/{FolderName}", history, string.Join('|', history));

        bool isBack()
        {
            var state = App.SendUntil("state", r => r.Contains("listing=False"), ActionTimeout);
            return state.Contains("page=None") && state.Contains($"location=:{_root}/{FolderName} ");
        }

        for (var step = 0; step < 2 && !isBack(); step++)
            Assert.AreEqual("ok", App.SendUntil("nav forward", r => r == "ok", ActionTimeout));

        WaitAt($"{_root}/{FolderName}", 1);
    }

    /// <summary>An action run from its key moves its button's icon, as the Windows app's: F5 turns Refresh's.</summary>
    [TestMethod]
    public void ActionAnimation_PlaysOnShortcut()
    {
        GoTo(_root, TopCount);
        Focus("list");

        App.Key("F5");

        Assert.AreEqual("moving", App.SendUntil("iconmoving S_MENU_REFRESH", r => r == "moving", TimeSpan.FromSeconds(1)));
    }

    /// <summary>The history chevron opens a menu of the places visited.</summary>
    [TestMethod]
    public void History_DropdownOpens()
    {
        GoTo(_root, TopCount);
        GoTo($"{_root}/{FolderName}", 1);
        var point = App.SendUntil("buttonpoint S_NAV_HISTORY", r => !r.StartsWith("error"), ActionTimeout).Split(' ');

        try
        {
            App.Click(int.Parse(point[0]), int.Parse(point[1]));

            Assert.AreEqual("open", App.SendUntil("menu", r => r == "open", ActionTimeout));
        }
        finally
        {
            App.Key("Escape");
        }
    }

    /// <summary>A middle click on a folder opens it in a new tab, as in the Windows app.</summary>
    [TestMethod]
    public void MiddleClick_OpensFolderInNewTab()
    {
        GoTo(_root, TopCount);
        var point = App.SendUntil($"rowpoint {FolderName}", r => !r.StartsWith("error"), ActionTimeout).Split(' ');

        WithTabs(() =>
        {
            App.Click(int.Parse(point[0]), int.Parse(point[1]), button: 2);

            var tabs = App.SendUntil("tabs", r => r.StartsWith("count=2 "), ActionTimeout);
            StringAssert.StartsWith(tabs, "count=2 ", tabs);
        });
    }
}


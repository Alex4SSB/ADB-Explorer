using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ADB_Test.Avalonia;

/// <summary>
/// Drives the Debug build of the Avalonia app on a connected phone (the default adb server).
/// Run on Linux: set ADB_EXPLORER_UI_TESTS=1 (ADB_EXPLORER_TEST_DEVICE picks a serial, ADB_EXPLORER_TEST_FOLDER a device folder
/// other than Download), build ADB Explorer.Avalonia in Debug, then dotnet test ADB_Test.Avalonia
/// </summary>
[TestClass]
[DoNotParallelize]
public partial class AvaloniaUiTests
{
    private const string RootPrefix = "adbx_ui_test_";
    private const string FolderName = "sub_dir";
    private const string FileA = "a.txt";
    private const string FileB = "b_file.txt";
    private const string DeepFile = "needle_deep.txt";
    private const int TopCount = 3;

    // The phone lists in about 2 s; a search of a small tree and a one-file pull take about as long
    private static readonly TimeSpan DeviceTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(10);

    private static AvaloniaApp? _app;
    private static string? _serial;
    private static string _root = "";
    private static string? _skipReason;

    public TestContext TestContext { get; set; } = null!;

    private static AvaloniaApp App => _app!;

    [ClassInitialize]
    public static void ClassInitialize(TestContext _)
    {
        if (Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS") != "1")
        {
            _skipReason = "Set ADB_EXPLORER_UI_TESTS=1 to run the device UI tests.";
            return;
        }

        var wanted = Environment.GetEnvironmentVariable("ADB_EXPLORER_TEST_DEVICE");
        _serial = OnlineSerials().FirstOrDefault(s => wanted is null ? !s.Contains(':') : s == wanted);

        if (_serial is null)
        {
            _skipReason = "No phone on USB.";
            return;
        }

        var folder = Environment.GetEnvironmentVariable("ADB_EXPLORER_TEST_FOLDER") ?? "/sdcard/Download";
        if (Shell($"[ -d '{folder}' ] && echo ok").Trim() != "ok")
        {
            _skipReason = $"The phone has no {folder}; its storage is locked from a restart until it's first unlocked.";
            return;
        }

        // Underscores, which the breadcrumbs once hid as access keys
        _root = $"{folder}/{RootPrefix}{Guid.NewGuid():N}"[..(folder.Length + 24)];
        Shell($"mkdir -p '{_root}/{FolderName}' && echo a > '{_root}/{FileA}' && echo b > '{_root}/{FileB}' && echo n > '{_root}/{FolderName}/{DeepFile}'");

        try
        {
            _app = AvaloniaApp.Start(new Dictionary<string, object>
            {
                // Delete always asks then, and a test that fails mid-way leaves a dialog rather than deleting
                ["EnableRecycle"] = false,
            });

            Assert.AreEqual("ok", App.SendUntil($"device {_serial}", r => r == "ok", DeviceTimeout), "The app didn't list the phone");
        }
        catch (AssertInconclusiveException ex)
        {
            _skipReason = ex.Message;
            Release();
        }
        catch
        {
            Release();
            throw;
        }
    }

    [ClassCleanup]
    public static void ClassCleanup() => Release();

    [TestInitialize]
    public void OpenRoot()
    {
        if (_skipReason is not null)
            Assert.Inconclusive(_skipReason);

        CloseDialog();
        GoTo(_root, TopCount);
    }

    [TestCleanup]
    public void ShotOnFailure()
    {
        if (_app is null || TestContext.CurrentTestOutcome is UnitTestOutcome.Passed or UnitTestOutcome.Inconclusive)
            return;

        var shot = Path.Combine(TestContext.TestResultsDirectory ?? Path.GetTempPath(), $"{TestContext.TestName}.png");
        App.Send($"shot {shot}");
        TestContext.AddResultFile(shot);
        TestContext.WriteLine($"State: {App.Send("state")}{Environment.NewLine}Actions: {App.Send("actions")}{Environment.NewLine}Focus: {App.Send("focused")}");
    }

    [TestMethod]
    public void Crumbs_ShowUnderscores()
    {
        var crumbs = App.Send("crumbs").Split('|');

        CollectionAssert.Contains(crumbs, Path.GetFileName(_root), string.Join('|', crumbs));
    }

    [TestMethod]
    public void Nav_BackForwardAndUp()
    {
        GoTo($"{_root}/{FolderName}", 1);

        Assert.AreEqual("ok", App.Send("nav up"));
        WaitAt(_root, TopCount);

        Assert.AreEqual("ok", App.Send("nav back"));
        WaitAt($"{_root}/{FolderName}", 1);

        Assert.AreEqual("ok", App.Send("nav forward"));
        WaitAt(_root, TopCount);
    }

    [TestMethod]
    public void Select_SetsFileActions()
    {
        Select(FileA);
        var file = Actions();
        CollectionAssert.IsSubsetOf(new[] { "DeleteEnabled", "PullEnabled", "RenameEnabled", "CutEnabled" }, file, string.Join(' ', file));

        Select($"{FileA}|{FileB}");
        var two = Actions();
        CollectionAssert.DoesNotContain(two, "RenameEnabled", string.Join(' ', two));
        CollectionAssert.Contains(two, "DeleteEnabled", string.Join(' ', two));

        Select("");
        var none = Actions();
        CollectionAssert.DoesNotContain(none, "DeleteEnabled", string.Join(' ', none));
        CollectionAssert.DoesNotContain(none, "PullEnabled", string.Join(' ', none));
    }

    [TestMethod]
    public void Search_FindsFileInSubfolder()
    {
        try
        {
            Assert.AreEqual("ok", App.Send("search needle"));

            var state = App.SendUntil("state", r => r.Contains("search=True") && r.Contains("listing=False") && ItemCount(r) == 1, ActionTimeout);

            Assert.AreEqual(1, ItemCount(state), state);
            StringAssert.Contains(state, $"/{FolderName}/{DeepFile}", state);
        }
        finally
        {
            App.Send("search ");
        }
    }

    /// <summary>Search results name themselves in the navigation box and on the tab, as the Windows app's.</summary>
    [TestMethod]
    public void Search_ShowsInBoxAndTab()
    {
        try
        {
            // Typed into the box, as a user searches, not set on the view model
            Assert.AreEqual("ok", App.Send("searchscope all"));
            OpenSearch();
            App.Type("needle");
            App.SendUntil("state", r => r.Contains("search=True") && r.Contains("listing=False"), ActionTimeout);

            // As drawn: the device and a "Search results in" crumb, the same tab label, and Open file location for a result
            var crumbs = App.Send("crumbs");
            var tabText = App.Send("tabtext");
            var folder = _root[(_root.LastIndexOf('/') + 1)..];
            Assert.IsTrue(crumbs.Split('|') is [_, var results] && results.Contains(folder), crumbs);
            Assert.IsTrue(tabText.Contains(folder) && !tabText.Contains("needle"), tabText);

            Select(DeepFile);
            CollectionAssert.Contains(Actions(), "IsOpenItemLocationEnabled");
        }
        finally
        {
            App.Send("search ");
            App.Send("searchscope folder");
        }
    }

    /// <summary>A query in the current-folder scope is a search too: its label and Content view, but no other location to open.</summary>
    [TestMethod]
    public void Search_FolderFilterIsSearchMode()
    {
        try
        {
            Assert.AreEqual("ok", App.Send("searchscope folder"));
            OpenSearch();
            App.Type(FileA[..3]);

            var folder = _root[(_root.LastIndexOf('/') + 1)..];
            var crumbs = App.SendUntil("crumbs", r => !r.Contains('|'), ActionTimeout);
            Assert.Contains(folder, crumbs);
            Assert.Contains(folder, App.Send("tabtext"));
            StringAssert.Contains(App.Send("state"), "viewSize=Content", App.Send("state"));

            Select(FileA);
            CollectionAssert.DoesNotContain(Actions(), "IsOpenItemLocationEnabled");
        }
        finally
        {
            App.Send("search ");
        }

        StringAssert.Contains(App.SendUntil("crumbs", r => r.Contains('|'), ActionTimeout), "|");
    }

    [TestMethod]
    public void Pull_CopiesSelectionToPC()
    {
        var target = Directory.CreateTempSubdirectory("adbx-ui-pull-").FullName;

        try
        {
            Select(FileA);
            Assert.AreEqual("ok", App.Send($"pull {target}"));

            var pulled = Path.Combine(target, FileA);
            var deadline = DateTime.UtcNow + ActionTimeout;

            while (!(File.Exists(pulled) && new FileInfo(pulled).Length > 0) && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(250);
            }

            Assert.IsTrue(File.Exists(pulled), $"{FileA} wasn't pulled");
            Assert.AreEqual("a", File.ReadAllText(pulled).Trim());
        }
        finally
        {
            Directory.Delete(target, true);
        }
    }

    /// <summary>
    /// A pull onto a taken name, skipped, says so on the Operations page as "1 of 2",
    /// and the entry's source link opens its device folder, as the Windows app's.
    /// </summary>
    [TestMethod]
    public void Operations_SkippedCountAndSourceLink()
    {
        var target = Directory.CreateTempSubdirectory("adbx-ui-ops-").FullName;

        try
        {
            File.WriteAllText(Path.Combine(target, FileA), "taken");
            Select($"{FileA}|{FileB}");
            Assert.AreEqual("ok", App.Send($"pull {target}"));
            Assert.AreNotEqual("none", WaitDialog(open: true), "The pull didn't ask about the taken name");
            Assert.AreEqual("ok", App.Send("conflict Skip"));

            var operations = App.SendUntil("operations", r => r.Split('|').Last().StartsWith($"Pull:Completed:Pull: {FileB}:"), ActionTimeout);
            StringAssert.EndsWith(operations, ":1", operations);
            Assert.AreEqual("taken", File.ReadAllText(Path.Combine(target, FileA)));
            Assert.IsTrue(File.Exists(Path.Combine(target, FileB)), $"{FileB} wasn't pulled");

            Assert.AreEqual("ok", App.Send("page Operations"));
            Assert.AreEqual("ok", App.Send("opsopen source"));
            StringAssert.Contains(App.SendUntil("state", r => r.Contains("page=Explorer "), ActionTimeout), $"location=:{_root} ");
        }
        finally
        {
            Directory.Delete(target, true);
        }
    }

    /// <summary>Dot-named items show only with Show hidden items on, as in the Windows app.</summary>
    [TestMethod]
    public void List_HiddenItemsFollowTheToggle()
    {
        Shell($"touch '{_root}/.hidden_item'");

        try
        {
            Assert.AreEqual("ok", App.Send("showhidden false"));
            GoTo(_root, TopCount);

            Assert.AreEqual("ok", App.Send("showhidden true"));
            App.SendUntil("state", r => r.Contains($" items={TopCount + 1} "), ActionTimeout);
            StringAssert.Contains(App.Send("state"), $" items={TopCount + 1} ");

            Assert.AreEqual("ok", App.Send("showhidden false"));
            StringAssert.Contains(App.SendUntil("state", r => r.Contains($" items={TopCount} "), ActionTimeout), $" items={TopCount} ");
        }
        finally
        {
            App.Send("showhidden false");
            Shell($"rm -f '{_root}/.hidden_item'");
        }
    }

    [TestMethod]
    public void Key_CtrlA_SelectsAllInListOnly()
    {
        Select(FileA);
        Focus("list");
        App.Key("ctrl+a");
        WaitSelected(TopCount);

        Select(FileA);
        OpenSearch();
        App.Key("ctrl+a");
        Thread.Sleep(500);
        Assert.AreEqual(1, Selected(), "Ctrl+A in the search box selected list items");
    }

    [TestMethod]
    public void Key_CtrlF_FocusesSearchBox() => OpenSearch();

    [TestMethod]
    public void Key_Delete_AsksInListAndEscapeCancels()
    {
        Select(FileA);
        Focus("list");

        App.Key("Delete");
        Assert.AreNotEqual("none", WaitDialog(open: true), "Delete didn't ask");
        Assert.AreEqual("dialog", App.Send("focused"), "The dialog didn't take focus");

        App.Key("Escape");
        Assert.AreEqual("none", WaitDialog(open: false), "Escape didn't close the dialog");

        Assert.AreEqual("a", Shell($"cat '{_root}/{FileA}'").Trim(), "The file was deleted after Escape");
    }

    [TestMethod]
    public void Key_WhileDialogOpen_DoesntReachList()
    {
        Select(FileA);
        Focus("list");
        App.Key("Delete");
        var title = WaitDialog(open: true);
        Assert.AreNotEqual("none", title);

        foreach (var key in new[] { "ctrl+a", "Delete", "alt+Up", "BackSpace", "F2", "F5" })
        {
            App.Key(key);
            Thread.Sleep(200);

            var state = App.Send("state");
            StringAssert.Contains(state, $":{_root} ", $"{key} behind the dialog navigated");
            Assert.AreEqual(1, Selected(), $"{key} behind the dialog changed the selection");
            Assert.AreEqual(title, App.Send("dialog"), $"{key} behind the dialog closed or replaced it");
            StringAssert.Contains(state, "renaming=False", $"{key} behind the dialog began a rename");
        }
    }

    [TestMethod]
    public void Key_F2_RenamesOnlyWithSelection()
    {
        Select("");
        Focus("list");
        App.Key("F2");
        Thread.Sleep(300);
        StringAssert.Contains(App.Send("state"), "renaming=False", "F2 with nothing selected began a rename");

        Select(FileB);
        Focus("list");
        App.Key("F2");
        WaitRenaming(true);
        Assert.AreEqual("rename", App.Send("focused"), "F2 didn't put focus in the rename box");

        App.Key("Escape");
        WaitRenaming(false);
        Assert.AreEqual("b", Shell($"cat '{_root}/{FileB}'").Trim(), "Escape didn't cancel the rename");
    }

    [TestMethod]
    public void Key_DuringRename_StayInRenameBox()
    {
        AssertKeysStayInside("the rename box", "rename", () =>
        {
            Select(FileB);
            Focus("list");
            App.Key("F2");
            WaitRenaming(true);
            Assert.AreEqual("rename", App.Send("focused"), "F2 didn't put focus in the rename box");
        },
        // F2 in the rename box commits it, as MainWindow.OnRenameKeyDown means it to
        "F2");

        App.Key("Escape");
        WaitRenaming(false);
    }

    /// <summary>The toolbar's Rename ends a rename it started, as F2 does.</summary>
    [TestMethod]
    public void Rename_ToolbarButtonTogglesRename()
    {
        Select(FileB);
        var point = App.Send($"buttonpoint S_MENU_RENAME").Split(' ');
        App.Click(int.Parse(point[0]), int.Parse(point[1]));
        WaitRenaming(true);

        App.Click(int.Parse(point[0]), int.Parse(point[1]));
        WaitRenaming(false);
        WaitAt(_root, TopCount);
    }

    [TestMethod]
    public void Key_InSearchBox_StayInside()
    {
        try
        {
            AssertKeysStayInside("the search box", "search", () =>
            {
                Select(FileA);
                OpenSearch();
            });
        }
        finally
        {
            App.Send("search ");
        }
    }

    [TestMethod]
    public void Key_InPathBox_StayInside()
    {
        AssertKeysStayInside("the path box", "path", () =>
        {
            Select(FileA);
            Focus("path");
        });
    }

    [TestMethod]
    public void Key_AltUpAndBackspace_GoUpFromList()
    {
        GoTo($"{_root}/{FolderName}", 1);
        Focus("list");
        App.Key("alt+Up");
        WaitAt(_root, TopCount);

        GoTo($"{_root}/{FolderName}", 1);
        Focus("list");
        App.Key("BackSpace");
        WaitAt(_root, TopCount);

        App.Key("alt+Left");
        WaitAt($"{_root}/{FolderName}", 1);
    }

    /// <summary>Editing keys and file gestures pressed in a text box: none reaches the list, the navigation or a dialog.</summary>
    private static void AssertKeysStayInside(string where, string focus, Action enter, params string[] except)
    {
        enter();

        string[] keys = [.. new[] { "ctrl+a", "Delete", "BackSpace", "alt+Up", "alt+Left", "alt+Right", "F2", "shift+Delete", "F5", "ctrl+shift+n" }.Except(except)];
        var selected = Selected();
        List<string> leaks = [];

        foreach (var key in keys)
        {
            App.Key(key);
            Thread.Sleep(200);

            var state = App.Send("state");
            var focused = App.Send("focused");
            var dialog = App.Send("dialog");

            List<string> effects = [];
            if (!state.Contains($":{_root} "))
                effects.Add("navigated");

            if (dialog != "none")
                effects.Add($"opened dialog '{dialog}'");

            if (Selected() != selected)
                effects.Add("changed the selection");

            if (focused != focus)
                effects.Add($"moved focus to {focused}");

            if (effects.Count == 0)
                continue;

            leaks.Add($"{key}: {string.Join(", ", effects)}");

            // Back where the next key is tried from
            CloseDialog();
            GoTo(_root, TopCount);
            enter();
        }

        Assert.IsEmpty(leaks, $"Keys in {where} acted outside it: {string.Join("; ", leaks)}");
    }

    private static void GoTo(string path, int count)
    {
        Assert.AreEqual("ok", App.Send($"path {path}"));

        // Right after the device opens, its own first navigation can still replace this one
        if (!App.SendUntil("state", r => IsAt(r, path, count), ListTimeout).Contains($":{path} "))
            Assert.AreEqual("ok", App.Send($"path {path}"));

        WaitAt(path, count);
    }

    private static void WaitAt(string path, int count)
    {
        var state = App.SendUntil("state", r => IsAt(r, path, count), ListTimeout);

        Assert.IsTrue(IsAt(state, path, count), state);
    }

    private static bool IsAt(string state, string path, int count)
        => state.Contains($":{path} ") && state.Contains("listing=False") && ItemCount(state) == count;

    private static void Select(string names) => Assert.AreEqual("ok", App.Send($"select {names}"));

    private static void Focus(string target)
    {
        var reply = App.SendUntil($"focus {target}", r => r == "ok", ActionTimeout);

        Assert.AreEqual("ok", reply, reply);
    }

    /// <summary>Ctrl+F from the list, as a user opens the search box.</summary>
    private static void OpenSearch()
    {
        Focus("list");

        // Ctrl+F closes an open box, so one left open by an earlier test is closed first
        if (App.Send("searchopen") == "open")
        {
            App.Key("ctrl+f");
            App.SendUntil("searchopen", r => r == "closed", ActionTimeout);
        }

        App.Key("ctrl+f");

        var focused = App.SendUntil("focused", r => r == "search", ActionTimeout);
        Assert.AreEqual("search", focused, "Ctrl+F didn't put focus in the search box");
    }

    private static string[] Actions() => App.Send("actions").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static int Selected()
    {
        var match = SelectedRegex().Match(App.Send("state"));

        return match.Success ? int.Parse(match.Groups[1].Value) : -1;
    }

    private static void WaitSelected(int count)
    {
        var deadline = DateTime.UtcNow + ActionTimeout;

        while (Selected() != count && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
        }

        Assert.AreEqual(count, Selected());
    }

    private static void WaitRenaming(bool on)
    {
        var state = App.SendUntil("state", r => r.Contains($"renaming={on}"), ActionTimeout);

        StringAssert.Contains(state, $"renaming={on}", state);
    }

    private static string WaitDialog(bool open) => App.SendUntil("dialog", r => (r != "none") == open, ActionTimeout);

    private static void CloseDialog()
    {
        if (App.Send("dialog") == "none")
            return;

        App.Key("Escape");
        WaitDialog(open: false);
    }

    private static int ItemCount(string state)
    {
        var match = ItemsRegex().Match(state);

        return match.Success ? int.Parse(match.Groups[1].Value) : -1;
    }

    private static void PressKey(string keys) => App.Key(keys);

    private static string[] OnlineSerials()
        => [.. Adb("devices").Split('\n')
            .Select(l => l.Split('\t'))
            .Where(p => p.Length == 2 && p[1].Trim() == "device" && !p[0].Contains("._adb-tls-"))
            .Select(p => p[0].Trim())];

    private static string Shell(string command) => ShellOn(_serial!, command);

    private static string ShellOn(string serial, string command) => Adb("-s", serial, "shell", command);

    /// <summary>Some phones don't ship unzip; the app lists no zips and reads no APKs on them.</summary>
    private static bool HasUnzip() => Shell("command -v unzip").Trim().Length > 0;

    private static string Adb(params string[] args)
    {
        var info = new ProcessStartInfo("adb", args) { RedirectStandardOutput = true, UseShellExecute = false };

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        return output;
    }

    private static void Release()
    {
        _app?.Dispose();
        _app = null;

        if (_serial is not null && _root.Contains($"/{RootPrefix}"))
        {
            Shell($"rm -rf '{_root}'");
            RemoveStrayPushes();
        }
    }

    [GeneratedRegex(@"items=(\d+)")]
    private static partial Regex ItemsRegex();

    [GeneratedRegex(@"selected=(\d+)")]
    private static partial Regex SelectedRegex();
}

#nullable enable

using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace ADB_Test;

/// <summary>
/// Drives the Debug build of the WPF app on a connected phone through its debug pipe, off screen, on the default adb server.
/// Run: set ADB_EXPLORER_UI_TESTS=1 (ADB_EXPLORER_TEST_DEVICE picks a serial), build ADB Explorer in Debug,
/// then dotnet test --filter WpfDeviceUiTests
/// </summary>
[TestClass]
[DoNotParallelize]
public partial class WpfDeviceUiTests
{
    private const string FolderName = "sub_dir";
    private const string FileA = "a.txt";
    private const string FileB = "b_file.txt";
    private const string DeepFile = "needle_deep.txt";
    private const int TopCount = 3;

    // The phone lists in about 2 s; a search of a small tree and a one-file pull take about as long
    private static readonly TimeSpan DeviceTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(10);

    private static DebugApp? _app;
    private static string? _serial;
    private static string _root = "";
    private static string? _skipReason;

    public TestContext TestContext { get; set; } = null!;

    private static DebugApp App => _app!;

    [ClassInitialize]
    public static void ClassInitialize(TestContext _)
    {
        if (Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS") != "1")
        {
            _skipReason = "Set ADB_EXPLORER_UI_TESTS=1 to run the device UI tests.";
            return;
        }

        try
        {
            var wanted = Environment.GetEnvironmentVariable("ADB_EXPLORER_TEST_DEVICE");
            _serial = OnlineSerials().FirstOrDefault(s => wanted is null ? !s.Contains(':') : s == wanted);
        }
        catch
        {
            _serial = null;
        }

        if (string.IsNullOrEmpty(_serial))
        {
            _skipReason = "No phone on USB.";
            return;
        }

        _root = $"/sdcard/Download/adbx-ui-test-{Guid.NewGuid():N}"[..40];
        Shell($"mkdir -p '{_root}/{FolderName}' && echo a > '{_root}/{FileA}' && echo b > '{_root}/{FileB}' && echo n > '{_root}/{FolderName}/{DeepFile}'");

        try
        {
            _app = DebugApp.Start(RunningAdb(), new System.Collections.Generic.Dictionary<string, object>
            {
                // Delete always asks then, and a test that fails mid-way leaves a dialog rather than deleting
                ["EnableRecycle"] = false,
            });

            Assert.AreEqual("ok", App.SendUntil($"device {_serial}", r => r == "ok", DeviceTimeout), "The app didn't list the phone");
            App.SendUntil("state", r => r.Contains("driveView=True") && !DrivesRegex().IsMatch(r), DeviceTimeout);
            GoTo(_root, TopCount);
            WaitListSettled();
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

    /// <summary>The first folder is listed again soon after the app starts, which clears a selection made before.</summary>
    private static void WaitListSettled()
    {
        var kept = 0;
        for (var deadline = DateTime.UtcNow + ActionTimeout; kept < 8 && DateTime.UtcNow < deadline; Thread.Sleep(250))
        {
            if (Selected() == 1)
            {
                kept++;
                continue;
            }

            kept = 0;
            App.Send($"select {FileA}");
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
        App.Send("pane close");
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
        TestContext.WriteLine($"State: {App.Send("state")}{Environment.NewLine}Actions: {App.Send("actions")}");
    }

    [TestMethod]
    public void Devices_UsbAndWifiShareOneDevice()
    {
        var devices = App.Send("devices");
        var phone = devices.Split(';').FirstOrDefault(d => d.Contains("Local:Ok"));

        Assert.IsNotNull(phone, devices);

        if (!phone.Contains("Service:"))
            Assert.Inconclusive($"The phone has no Wi-Fi connection: {devices}");

        StringAssert.Contains(phone, "Service:Ok", devices);
    }

    /// <summary>With nothing going on, the app doesn't keep laying itself out, which takes a whole core.</summary>
    [TestMethod]
    public void Idle_LeavesTheProcessorAlone()
    {
        // The listing, icons and animations finish first
        var share = 1.0;
        for (var i = 0; i < 10 && share > 0.3; i++)
        {
            var before = App.ProcessorTime;
            Thread.Sleep(1000);
            share = (App.ProcessorTime - before).TotalSeconds;
        }

        Assert.IsLessThanOrEqualTo(0.3, share, "Processor time per second");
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
        CollectionAssert.DoesNotContain(file, "IsSingleFolder");

        Select(FolderName);
        CollectionAssert.Contains(Actions(), "IsSingleFolder");

        Select($"{FileA}|{FileB}");
        var two = Actions();
        CollectionAssert.DoesNotContain(two, "RenameEnabled");
        CollectionAssert.Contains(two, "DeleteEnabled");

        Select("");
        var none = Actions();
        CollectionAssert.DoesNotContain(none, "DeleteEnabled");
        CollectionAssert.DoesNotContain(none, "PullEnabled");
    }

    [TestMethod]
    public void Search_FindsFileInSubfolder()
    {
        Assert.AreEqual("ok", App.Send("search needle"));

        var state = App.SendUntil("state", r => r.Contains("search=True") && r.Contains("listing=False") && ItemCount(r) == 1, ActionTimeout);

        Assert.AreEqual(1, ItemCount(state), state);
        // Results carry the media path, /storage/emulated/0 for /sdcard
        StringAssert.Contains(state, $"{_root["/sdcard".Length..]}/{FolderName}/{DeepFile}", state);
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

    [TestMethod]
    public void Key_CtrlA_SelectsAllInListOnly()
    {
        Focus("list");
        App.Send("key Ctrl+A");
        WaitSelected(TopCount);

        Select("");
        OpenSearch();
        App.Send("key Ctrl+A");
        Thread.Sleep(500);
        Assert.AreEqual(0, Selected(), "Ctrl+A in the search box selected list items");
    }

    [TestMethod]
    public void Key_CtrlF_FocusesSearchBox()
    {
        OpenSearch();
    }

    [TestMethod]
    public void Key_InSearchBox_StayInside()
    {
        AssertKeysStayInside("the search box", "search", () =>
        {
            Select(FileA);
            OpenSearch();
        });
    }

    [TestMethod]
    public void Key_Delete_AsksInListAndEscapeCancels()
    {
        Select(FileA);
        Focus("list");

        App.Send("key Delete");
        Assert.AreNotEqual("none", WaitDialog(open: true), "Delete didn't ask");

        var escape = App.Send("key Escape");
        Assert.AreEqual("none", WaitDialog(open: false), $"Escape didn't close the dialog: {escape}");

        Assert.AreEqual("a", Shell($"cat '{_root}/{FileA}'").Trim(), "The file was deleted after Escape");
    }

    [TestMethod]
    public void Key_WhileDialogOpen_DoesntReachList()
    {
        Select(FileA);
        Focus("list");
        App.Send("key Delete");
        var title = WaitDialog(open: true);
        Assert.AreNotEqual("none", title);

        App.Send("key Ctrl+A");
        App.Send("key Delete");
        Thread.Sleep(500);

        Assert.AreEqual(1, Selected(), "Ctrl+A behind the dialog changed the selection");
        Assert.AreEqual(title, App.Send("dialog"), "A key behind the dialog replaced it");
    }

    [TestMethod]
    public void Key_InPreviewEditor_DoesntReachList()
    {
        AssertKeysStayInside("the preview editor", "preview", () =>
        {
            Assert.AreEqual("ok", App.Send("pane preview"));
            Select(FileA);

            var focused = App.SendUntil("focus preview", r => r == "ok", ActionTimeout);
            Assert.AreEqual("ok", focused, $"The preview editor didn't take focus: {focused}");
        });

        CollectionAssert.DoesNotContain(Actions(), "IsExplorerEditing", "F2 in the preview began a rename");
    }

    [TestMethod]
    public void Key_DuringRename_StayInRenameBox()
    {
        AssertKeysStayInside("the rename box", "rename", () =>
        {
            Select(FileB);
            Focus("list");
            App.Send("key F2");
            WaitAction("IsExplorerEditing", true);
            Assert.AreEqual("rename", App.Send("focused"), "F2 didn't put focus in the rename box");
        },
        // F2 in the rename box cancels it, as RenameBox.FileKeyDown means it to
        "F2");

        CollectionAssert.Contains(Actions(), "IsExplorerEditing", "A key during the rename ended it");

        App.Send("key Escape");
        WaitAction("IsExplorerEditing", false);
        Assert.AreEqual("b", Shell($"cat '{_root}/{FileB}'").Trim(), "The keys renamed or changed the file");
    }

    /// <summary>Text editing keys and file gestures pressed in a text box: none reaches the list, the navigation or a dialog.</summary>
    private static void AssertKeysStayInside(string where, string focus, Action enter, params string[] except)
    {
        enter();

        // Not Ctrl+V: it would read the user's clipboard; Ctrl+X in a text box only touches it when text is selected
        string[] gestures = [.. new[] { "Ctrl+A", "Delete", "Back", "Alt+Up", "Alt+Left", "Alt+Right", "F2", "Shift+Delete", "Ctrl+R" }.Except(except)];
        var selected = Selected();
        System.Collections.Generic.List<string> leaks = [];

        foreach (var gesture in gestures)
        {
            App.Send($"key {gesture}");
            Thread.Sleep(200);

            var state = App.Send("state");
            var focused = App.Send("focused");
            var dialog = App.Send("dialog");

            System.Collections.Generic.List<string> effects = [];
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

            leaks.Add($"{gesture}: {string.Join(", ", effects)}");

            // Back where the next gesture is tried from
            CloseDialog();
            GoTo(_root, TopCount);
            enter();
        }

        Assert.IsEmpty(leaks, $"Keys in {where} acted outside it: {string.Join("; ", leaks)}");
    }

    [TestMethod]
    public void Key_F2_RenamesOnlyWithSelection()
    {
        Select("");
        Focus("list");
        App.Send("key F2");
        Thread.Sleep(300);
        CollectionAssert.DoesNotContain(Actions(), "IsExplorerEditing", "F2 with nothing selected began a rename");

        Select(FileB);
        Focus("list");
        App.Send("key F2");
        WaitAction("IsExplorerEditing", true);

        App.Send("key Escape");
        WaitAction("IsExplorerEditing", false);
        Assert.AreEqual("b", Shell($"cat '{_root}/{FileB}'").Trim(), "Escape didn't cancel the rename");
    }

    [TestMethod]
    public void Key_BackspaceAndAltUp_NavigateFromListOnly()
    {
        GoTo($"{_root}/{FolderName}", 1);
        Focus("list");
        App.Send("key Alt+Up");
        WaitAt(_root, TopCount);

        Select(FolderName);
        Focus("list");
        App.Send("key Back");
        WaitAt($"{_root}/{FolderName}", 1);

        OpenSearch();
        App.Send("key Back");
        Thread.Sleep(500);
        StringAssert.Contains(App.Send("state"), $":{_root}/{FolderName} ", "Backspace in the search box went back");
    }

    private static void GoTo(string path, int count)
    {
        Assert.AreEqual("ok", App.Send($"path {path}"));

        // Right after the device opens, its own first navigation can still replace this one
        if (!App.SendUntil("state", r => IsAt(r, path, count), ListTimeout).Contains($":{path} "))
            Assert.AreEqual("ok", App.Send($"path {path}"));

        WaitAt(path, count);
    }

    private static bool IsAt(string state, string path, int count)
        => state.Contains($":{path} ") && state.Contains("listing=False") && ItemCount(state) == count;

    /// <summary>Ctrl+F from the list, as a user opens the search box.</summary>
    private static void OpenSearch()
    {
        Focus("list");
        App.Send("key Ctrl+F");

        // Ctrl+F toggles the box: a box left open closes, and the second press opens it
        var focused = App.SendUntil("focused", r => r == "search", TimeSpan.FromSeconds(1));
        if (focused != "search")
        {
            Focus("list");
            App.Send("key Ctrl+F");
            focused = App.SendUntil("focused", r => r == "search", ActionTimeout);
        }

        Assert.AreEqual("search", focused, "Ctrl+F didn't put focus in the search box");
    }

    private static void WaitAt(string path, int count)
    {
        var state = App.SendUntil("state", r => r.Contains($":{path} ") && r.Contains("listing=False") && ItemCount(r) == count, ListTimeout);

        Assert.IsTrue(state.Contains($":{path} ") && ItemCount(state) == count, state);
    }

    private static void Select(string names) => Assert.AreEqual("ok", App.Send($"select {names}"));

    private static void Focus(string target)
    {
        // Right after the device opens, the explorer page can still be on its way in
        var reply = App.SendUntil($"focus {target}", r => r == "ok", ActionTimeout);

        Assert.AreEqual("ok", reply, reply);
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

    private static void WaitAction(string name, bool on)
    {
        var reply = App.SendUntil("actions", r => r.Split(' ').Contains(name) == on, ActionTimeout);

        Assert.AreEqual(on, reply.Split(' ').Contains(name), $"{name} isn't {on}: {reply}");
    }

    private static string WaitDialog(bool open) => App.SendUntil("dialog", r => (r != "none") == open, ActionTimeout);

    private static void CloseDialog()
    {
        if (App.Send("dialog") == "none")
            return;

        App.Send("key Escape");
        WaitDialog(open: false);
    }

    private static int ItemCount(string state)
    {
        var match = ItemsRegex().Match(state);

        return match.Success ? int.Parse(match.Groups[1].Value) : -1;
    }

    private static void PressKey(string keys) => App.Send($"key {keys}");

    private static string[] OnlineSerials()
        => [.. new AdbClient().GetDevices().Where(d => d.State is DeviceState.Online && !d.Serial.Contains("._adb-tls-")).Select(d => d.Serial)];

    private static string Shell(string command) => ShellOn(_serial!, command);

    private static string ShellOn(string serial, string command)
    {
        var info = new ProcessStartInfo(RunningAdb(), ["-s", serial, "shell", command])
        {
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        return output;
    }

    /// <summary>The adb of the server already running, so the app doesn't restart it with another version.</summary>
    private static string RunningAdb()
        => Process.GetProcessesByName("adb").Select(p => p.MainModule?.FileName).FirstOrDefault(f => f is not null) ?? "adb";

    private static void Release()
    {
        _app?.Dispose();
        _app = null;

        if (!string.IsNullOrEmpty(_serial) && _root.StartsWith("/sdcard/Download/adbx-ui-test-"))
            Shell($"rm -rf '{_root}' '{_root}-media'");
    }

    [GeneratedRegex(@"items=(\d+)")]
    private static partial Regex ItemsRegex();

    [GeneratedRegex(@"selected=(\d+)")]
    private static partial Regex SelectedRegex();

    [GeneratedRegex(@"drives=0? ")]
    private static partial Regex DrivesRegex();
}

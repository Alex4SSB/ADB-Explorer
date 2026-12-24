using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    private const string AppsLocation = "[PackageDrive]";

    private const string RecyclePath = "/sdcard/.Trash-AdbExplorer";

    /// <summary>The Apps drive lists every package pm lists (system ones included by default), named by their ids.</summary>
    [TestMethod]
    public void AppsDrive_ListsPackages()
    {
        var expected = Shell("pm list packages").Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

        Assert.AreEqual("ok", App.Send($"path {AppsLocation}"));
        var state = App.SendUntil("state", r => r.Contains($":{AppsLocation} ") && r.Contains("listing=False") && ItemCount(r) > 0, DeviceTimeout);

        Assert.AreEqual(expected, ItemCount(state), state);
        StringAssert.Contains(App.Send("crumbs"), "|", "The drive's crumb follows the device's");

        var first = state[(state.IndexOf("first=", StringComparison.Ordinal) + "first=".Length)..].Trim();

        Select(first);
        var actions = Actions();
        CollectionAssert.IsSubsetOf(new[] { "UninstallPackageEnabled", "IsOpenApkLocationEnabled", "IsCopyItemPathEnabled", "PullEnabled" }, actions, string.Join(' ', actions));
        CollectionAssert.DoesNotContain(actions, "DeleteEnabled", string.Join(' ', actions));
        CollectionAssert.DoesNotContain(actions, "RenameEnabled", string.Join(' ', actions));
    }

    /// <summary>
    /// With thumbnails on, the Apps drive reads launcher icons and app names from the APKs, as the Windows app does:
    /// nearly every installed (user) app gets an icon, every load finishes, and ids give way to names.
    /// System packages are mostly overlays without launcher icons, so they aren't counted.
    /// </summary>
    [TestMethod]
    public void AppsDrive_LoadsIconsAndNames()
    {
        if (!HasUnzip())
            Assert.Inconclusive("The phone has no unzip, which icons are read with.");

        var previous = App.Send("thumbsmode OnPhotoDir");
        try
        {
            Assert.AreEqual("ok", App.Send($"path {AppsLocation}"));
            App.SendUntil("state", r => r.Contains($":{AppsLocation} ") && r.Contains("listing=False") && ItemCount(r) > 0, DeviceTimeout);

            // Preloading pulls every app's icon, a few seconds per hundred apps on first run
            var counts = App.SendUntil("appicons", r => Counts(r) is [_, var done, _, var total, _, _] && total > 0 && done == total, AppIconsTimeout);
            var parsed = Counts(counts);

            Assert.HasCount(6, parsed, counts);
            Assert.IsGreaterThan(0, parsed[5], $"the device has installed apps: {counts}");
            Assert.IsGreaterThanOrEqualTo(parsed[5] * 9 / 10, parsed[4], $"nearly every installed app has a launcher icon: {counts}; without: {App.Send("appicons missing")}");
            Assert.IsGreaterThan(parsed[3] / 2, parsed[2], $"most apps are named from their APKs: {counts}");
        }
        finally
        {
            App.Send($"thumbsmode {previous}");
        }
    }

    private static readonly TimeSpan AppIconsTimeout = TimeSpan.FromSeconds(330);

    private static int[] Counts(string reply)
        => [.. reply.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => int.TryParse(v, out var n) ? n : -1)];

    /// <summary>A folder's crumbs are the device, its drive by name, then each folder, as the Windows app splits them.</summary>
    [TestMethod]
    public void Crumbs_SplitByDrive()
    {
        GoTo($"{_root}/{FolderName}", 1);

        var crumbs = App.Send("crumbs").Split('|');

        CollectionAssert.AreEqual(new[] { "Download", Path.GetFileName(_root), FolderName }, crumbs[^3..], string.Join('|', crumbs));
        Assert.HasCount(5, crumbs, string.Join('|', crumbs));
    }

    /// <summary>Restore moves a selected recycled item back; an item already at its path asks first.</summary>
    [TestMethod]
    public void Restore_MovesBackAndAsksOnConflict()
    {
        var recycleName = $"{{{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}}}";
        var original = $"{_root}/restored.txt";
        var recycled = $"{RecyclePath}/{recycleName}";
        var index = $"{RecyclePath}/.{recycleName}.index";
        Shell($"mkdir -p '{RecyclePath}' && echo r > '{recycled}' && printf '%s\\n' '{recycleName}|{original}|20260101T000000' > '{index}' && echo taken > '{original}'");

        try
        {
            GoTo(RecyclePath, BinCount());
            Select("restored.txt");

            // The original path is taken: the Windows app's replace / cancel choice
            Assert.AreEqual("ok", App.Send("command Restore"));
            Assert.AreNotEqual("none", App.SendUntil("dialog", r => r != "none", ActionTimeout));
            CloseDialog();
            StringAssert.Contains(Shell($"cat '{original}'"), "taken");

            Shell($"rm '{original}'");
            GoTo(RecyclePath, BinCount());
            Select("restored.txt");
            Assert.AreEqual("ok", App.Send("command Restore"));

            var restored = WaitFor(() => Shell($"cat '{original}' 2>/dev/null"), r => r.Contains('r'));
            StringAssert.Contains(restored, "r");
            Assert.AreEqual("gone", Shell($"[ -e '{index}' ] && echo here || echo gone").Trim());
        }
        finally
        {
            Shell($"rm -f '{recycled}' '{index}' '{original}'");
        }
    }

    /// <summary>The bin's items as the app lists them: everything but the index files.</summary>
    private static int BinCount()
        => Shell($"ls -A '{RecyclePath}'").Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(n => !n.Trim().EndsWith(".index", StringComparison.Ordinal));

    private static string WaitFor(Func<string> read, Func<string, bool> accept)
    {
        var deadline = DateTime.UtcNow + ActionTimeout;
        var value = read();
        while (!accept(value) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(200);
            value = read();
        }

        return value;
    }
}

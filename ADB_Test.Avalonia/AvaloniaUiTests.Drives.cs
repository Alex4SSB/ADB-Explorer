using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    /// <summary>A drive card dragged from the drive view shows the drive's own drag image.</summary>
    [TestMethod]
    public void Drives_CardDragShowsAnImage()
    {
        Assert.AreEqual("ok", App.Send("command ShowDrives"));
        App.SendUntil("drivepoint 0", r => !r.StartsWith("error", StringComparison.Ordinal), ActionTimeout);
        var card = Point("drivepoint 0");

        var ghost = "";
        App.Drag(card.X, card.Y, card.X + 150, card.Y + 120, () => ghost = App.Send("ghost"));
        App.Key("Escape");

        Assert.AreEqual("shown", ghost, App.Send("dragtrace"));
        Assert.AreEqual("none", App.Send("ghost"), "The image stayed after the drag");
    }

    /// <summary>
    /// The bin's card offers Empty Recycle Bin in its menu, and selected, enables Delete, as in the Windows app.
    /// Only checked, never run: the device's own bin stays as it was.
    /// </summary>
    [TestMethod]
    public void Drives_BinCardOffersEmptying()
    {
        var recycleName = $"{{{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}}}";
        var recycled = $"{RecyclePath}/{recycleName}";
        var index = $"{RecyclePath}/.{recycleName}.index";
        Shell($"mkdir -p '{RecyclePath}' && echo r > '{recycled}' && printf '%s\\n' '{recycleName}|{_root}/binned.txt|20260101T000000' > '{index}'");

        Assert.AreEqual("ok", App.Send("recycle on"));
        try
        {
            // Opening the bin's folder counts its items, then the drive view shows its card
            GoTo(RecyclePath, BinCount());
            Assert.AreEqual("ok", App.Send("command ShowDrives"));
            var found = App.SendUntil("drivepoint trash", r => !r.StartsWith("error", StringComparison.Ordinal), ActionTimeout);
            Assert.IsFalse(found.StartsWith("error", StringComparison.Ordinal), found);
            var card = Point("drivepoint trash");

            // The count the card shows decides whether there's anything to empty
            var count = App.SendUntil("bincount", r => long.TryParse(r, out var n) && n > 0, ActionTimeout);
            Assert.IsTrue(long.TryParse(count, out var items) && items > 0, $"bin count: '{count}'");

            App.Click(card.X, card.Y, 3);
            var menu = App.SendUntil("drivemenu", r => r.Length > 0, ActionTimeout);
            App.Key("Escape");
            Assert.Contains("Empty Recycle Bin", menu, menu);

            App.Click(card.X, card.Y);
            var actions = App.SendUntil("actions", r => r.Split(' ').Contains("DeleteEnabled"), ActionTimeout);
            Assert.IsTrue(actions.Split(' ').Contains("DeleteEnabled"), actions);
        }
        finally
        {
            App.Send("recycle off");
            Shell($"rm -f '{recycled}' '{index}'");
        }
    }
}

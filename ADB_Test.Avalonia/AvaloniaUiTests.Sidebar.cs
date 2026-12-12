using System.Diagnostics;
using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    /// <summary>Clicking one tree row, then another, leaves only the clicked row selected, as a single-select tree.</summary>
    [TestMethod]
    public void Sidebar_TreeClicksSelectOneRow()
    {
        Assert.AreEqual("ok", App.Send("page None"));

        // From the tree's top, wherever earlier tests left it
        Assert.AreEqual("ok", App.Send("treerows top"));
        var rows = App.SendUntil("treerows", r => r.Split('|').Length >= 2, ActionTimeout).Split('|');
        Assert.IsGreaterThanOrEqualTo(2, rows.Length, "The tree needs two rows");

        // The top rows, by name: selecting one may scroll the tree a little
        var targets = rows.Take(2).Select(r => r.Split(' ', 4)).Select(p => (X: int.Parse(p[0], CultureInfo.InvariantCulture), Y: int.Parse(p[1], CultureInfo.InvariantCulture), Name: p[3])).ToList();
        Assert.AreNotEqual(targets[0].Name, targets[1].Name, string.Join('|', rows));

        static string[] SelectedNames(string reply)
            => [.. reply.Split('|').Select(r => r.Split(' ', 4)).Where(p => p.Length == 4 && p[2] == "True").Select(p => p[3])];

        foreach (var target in new[] { targets[1], targets[0], targets[1] })
        {
            // Where the row is now
            var now = App.Send("treerows").Split('|').Select(r => r.Split(' ', 4)).First(p => p[3] == target.Name);
            App.Click(int.Parse(now[0], CultureInfo.InvariantCulture), int.Parse(now[1], CultureInfo.InvariantCulture));

            var state = App.SendUntil("treerows", r => SelectedNames(r) is [{ } only] && only == target.Name, ActionTimeout);

            CollectionAssert.AreEqual(new[] { target.Name }, SelectedNames(state), $"After clicking {target.Name}: {state}");
        }
    }

    /// <summary>The page drawer slides open: its height passes through values between closed and open.</summary>
    [TestMethod]
    public void Sidebar_PageDrawerSlidesOpen()
    {
        Assert.AreEqual("ok", App.Send("page None"));

        // Away from the footer first, so it starts closed
        App.Move(700, 300);
        var closed = Height(App.SendUntil("footer", r => r.Contains("hovered=False") && r.Contains("set=NaN"), ActionTimeout));

        var point = App.Send("footer point").Split(' ');
        App.Move(int.Parse(point[0], CultureInfo.InvariantCulture), int.Parse(point[1], CultureInfo.InvariantCulture));

        // Sampled while it opens; the slide takes a few hundred ms
        List<double> heights = [];
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(1.5))
        {
            heights.Add(Height(App.Send("footer")));
        }

        var open = heights[^1];
        App.Move(700, 300);

        Assert.IsGreaterThan(closed, open, $"The drawer didn't open: {string.Join(' ', heights)}");
        Assert.IsTrue(heights.Any(h => h > closed + 1 && h < open - 1), $"No height between {closed} and {open}: {string.Join(' ', heights)}");
    }

    private static double Height(string footer) => double.Parse(Field(footer, "height"), CultureInfo.InvariantCulture);
}

using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    /// <summary>The settings search, as the Windows app's: cards of every group by their text, and none for nonsense.</summary>
    [TestMethod]
    public void Settings_SearchFindsCardsAcrossGroups()
    {
        Assert.AreEqual("ok", App.Send("page Settings"));

        try
        {
            // As the Windows app: the search view lists every shown card, the app's own first, the rest by name
            var all = App.Send("settingssearch ").Split('|');
            Assert.AreEqual("ADB Explorer", all[0], string.Join('|', all));
            CollectionAssert.AreEqual(all.Skip(1).Order(StringComparer.CurrentCulture).ToList(), all.Skip(1).ToList(), string.Join('|', all));

            var found = App.Send("settingssearch adb");
            Assert.AreNotEqual("", found, "Nothing found for adb");
            Assert.IsLessThan(all.Length, found.Split('|').Length, found);
            Assert.IsTrue(found.Split('|').Any(d => d.Contains("adb", StringComparison.OrdinalIgnoreCase)), found);

            Assert.AreEqual("", App.Send("settingssearch qqqzzzxx"));
        }
        finally
        {
            App.Send("settingssearch off");
            App.Send("page None");
        }
    }

    /// <summary>
    /// The header's buttons, clicked: the search button swaps the groups for the search view and back,
    /// and Reset app settings asks, as the Windows app, with Confirm and Restart; it's cancelled here.
    /// </summary>
    [TestMethod]
    public void Settings_HeaderSearchAndResetButtons()
    {
        Assert.AreEqual("ok", App.Send("page Settings"));

        try
        {
            var at = ClickButton("S_SEARCH_VIEW");
            Assert.AreEqual("searching=True", App.SendUntil("settingssearch ?", r => r == "searching=True", ActionTimeout), $"clicked at {at}");

            at = ClickButton("S_EXIT_SEARCH");
            Assert.AreEqual("searching=False", App.SendUntil("settingssearch ?", r => r == "searching=False", ActionTimeout), $"clicked at {at}");

            ClickButton("S_RESET_SETTINGS_TITLE");
            var keys = App.SendUntil("dialogkeys", r => r != "none", ActionTimeout);
            Assert.AreEqual("S_RESET_SETTINGS_TITLE|S_CONFIRM|S_RESTART", keys);
        }
        finally
        {
            App.Send("dialogcancel");
            App.Send("settingssearch off");
            App.Send("page None");
        }
    }

    private static string ClickButton(string tipKey)
    {
        // The page slides in when opened: click once the button has stopped moving
        var last = "";
        var answer = App.SendUntil($"buttonpoint {tipKey}", r =>
        {
            var settled = r == last && !r.StartsWith("error");
            last = r;
            return settled;
        }, ActionTimeout);
        Assert.IsFalse(answer.StartsWith("error"), answer);

        var point = answer.Split(' ');
        App.Click(int.Parse(point[0], CultureInfo.InvariantCulture), int.Parse(point[1], CultureInfo.InvariantCulture));

        return answer;
    }

    /// <summary>
    /// The settings groups' pill: drawn beside the selected row, centered on it, 3x16 in the accent color, after it
    /// flies down through every group and back up; the rows' own pills stay hidden. Checked with motion on.
    /// </summary>
    [TestMethod]
    public void Settings_GroupPillMarksTheSelectedGroup()
    {
        Assert.AreEqual("ok", App.Send("page Settings"));

        try
        {
            var groups = int.Parse(Field(App.SendUntil("settingspill", r => r.Contains("groups="), ActionTimeout), "groups"), CultureInfo.InvariantCulture);
            Assert.IsGreaterThan(1, groups, "Too few settings groups to move the pill");

            foreach (var index in Enumerable.Range(0, groups).Append(0))
            {
                Assert.AreEqual("ok", App.Send($"settingspill {index}"));

                // The flight starts and ends 16 tall, so wait for it to be over the row; the asserts report where it stopped
                var state = App.SendUntil("settingspill", r => r.Contains($"index={index} ") && Settled(r), ActionTimeout);

                var row = Numbers(Field(state, "row"));
                var pill = Numbers(Field(state, "pill"));
                Assert.AreEqual(row[0] + 4, pill[0], 0.5, $"Pill not at the row's left edge: {state}");
                Assert.AreEqual(row[1] + row[3] / 2, pill[1] + pill[3] / 2, 1, $"Pill not centered on group {index}: {state}");
                Assert.AreEqual(3, pill[2], 0.01, state);
                Assert.AreEqual("1", Field(state, "opacity"), state);
                Assert.AreEqual("2", Field(state, "radius"), state);
                Assert.AreEqual(Field(state, "accent"), Field(state, "fill"), state);
                Assert.AreEqual("0", Field(state, "rowpills"), state);
            }
        }
        finally
        {
            App.Send("page None");
        }
    }

    private static bool Settled(string reply)
    {
        var row = Numbers(Field(reply, "row"));
        var pill = Numbers(Field(reply, "pill"));

        return pill[3] == 16 && Field(reply, "opacity") == "1" && Math.Abs(row[1] + row[3] / 2 - (pill[1] + pill[3] / 2)) <= 1;
    }

    private static string Field(string reply, string name)
        => reply.Split(' ').First(p => p.StartsWith(name + "=", StringComparison.Ordinal))[(name.Length + 1)..];

    private static double[] Numbers(string text)
        => [.. text.Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture))];
}

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    /// <summary>A move onto taken names asks as the Windows app does: skip, replace, or decide for each file.</summary>
    [TestMethod]
    public void Move_OntoTakenNames_SkipReplaceOrDecideEach()
    {
        var folder = $"{_root}/conflicts";
        Shell($"mkdir -p '{folder}/src' '{folder}/dst' && echo new > '{folder}/src/a.txt' && echo new > '{folder}/src/b.txt' && echo c > '{folder}/src/c.txt'"
            + $" && echo old > '{folder}/dst/a.txt' && echo old > '{folder}/dst/b.txt' && touch -d 2020-01-01T00:00:00 '{folder}/dst/a.txt' '{folder}/dst/b.txt'");
        string Read(string path) => Shell($"cat '{folder}/{path}' 2>/dev/null").Trim();

        string MoveIntoDestination(string names, int destinationCount)
        {
            Select(names);
            Assert.AreEqual("ok", App.Send("command Cut"));
            GoTo($"{folder}/dst", destinationCount);
            Assert.AreEqual("ok", App.SendUntil("command Paste", r => r == "ok", ActionTimeout));
            var title = WaitDialog(open: true);
            Assert.AreNotEqual("none", title, "The move didn't ask about the taken name");

            return title;
        }

        try
        {
            // Skip: the free name moves, the taken one stays where it was
            GoTo($"{folder}/src", 3);
            MoveIntoDestination("a.txt|c.txt", 2);
            Assert.AreEqual("ok", App.Send("conflict Skip"));
            WaitFor(() => Read("dst/c.txt"), r => r == "c");
            Assert.AreEqual("new", Read("src/a.txt"));
            Assert.AreEqual("old", Read("dst/a.txt"));

            // Replace
            GoTo($"{folder}/src", 2);
            MoveIntoDestination("a.txt", 3);
            Assert.AreEqual("ok", App.Send("dialogaccept"));
            WaitFor(() => Read("dst/a.txt"), r => r == "new");
            Assert.AreEqual("", Read("src/a.txt"));

            // Decide each: the newer source is picked first
            GoTo($"{folder}/src", 1);
            var choiceTitle = MoveIntoDestination("b.txt", 3);
            Assert.AreEqual("ok", App.Send("conflict PerFile"));
            App.SendUntil("dialog", r => r != "none" && r != choiceTitle, ActionTimeout);
            Assert.AreEqual("ok", App.Send("dialogaccept"));
            WaitFor(() => Read("dst/b.txt"), r => r == "new");
        }
        finally
        {
            Shell($"rm -rf '{folder}'");
        }
    }
}

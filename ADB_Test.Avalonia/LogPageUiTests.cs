using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;

namespace ADB_Test.Avalonia;

/// <summary>
/// The command log page with a long log, in the Debug build of the Avalonia app. Needs no phone.
/// Run on Linux: set ADB_EXPLORER_UI_TESTS=1, build ADB Explorer.Avalonia in Debug, then dotnet test --filter LogPageUiTests
/// </summary>
[TestClass]
[DoNotParallelize]
public class LogPageUiTests
{
    private const int EntryCount = 10_000;
    private const string MaxShown = "1000";

    // Showing the longest text takes well under a second
    private static readonly TimeSpan ShowTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxFreeze = TimeSpan.FromSeconds(2);

    public TestContext TestContext { get; set; } = null!;

    private static Dictionary<string, string> Parse(string state) => state.Split(';')
        .Select(part => part.Split('=', 2))
        .Where(part => part.Length == 2)
        .ToDictionary(part => part[0], part => part[1]);

    private static int Number(Dictionary<string, string> state, string name) => int.Parse(state[name]);

    private static bool IsAtEnd(Dictionary<string, string> state)
        => Math.Abs(Number(state, "extent") - Number(state, "viewport") - Number(state, "offset")) <= 1;

    /// <summary>Whether the last line is the newest: a filled entry's number, or a command the app ran since.</summary>
    private static bool IsNewest(Dictionary<string, string> state)
        => !state["last"].Contains("entry ") || state["last"].Contains($"entry {state["log"]} ");

    private static AvaloniaApp StartApp()
    {
        if (Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS") != "1")
            Assert.Inconclusive("Set ADB_EXPLORER_UI_TESTS=1 to run the UI tests.");

        var app = AvaloniaApp.Start(new Dictionary<string, object> { ["EnableLog"] = true });
        Assert.AreEqual("ok", app.Send("page Log"));

        return app;
    }

    /// <summary>Waits for the page to show a state, and checks that the app answered all along.</summary>
    private Dictionary<string, string> WaitFor(AvaloniaApp app, Func<Dictionary<string, string>, bool> accept)
    {
        var longest = TimeSpan.Zero;
        var total = Stopwatch.StartNew();
        Dictionary<string, string> state;
        string reply;
        bool isAccepted;

        do
        {
            var answer = Stopwatch.StartNew();
            reply = app.Send("log");
            longest = answer.Elapsed > longest ? answer.Elapsed : longest;
            state = Parse(reply);
            isAccepted = state.ContainsKey("log") && accept(state);
        }
        while (!isAccepted && total.Elapsed < ShowTimeout);

        TestContext.WriteLine($"{total.ElapsedMilliseconds} ms, longest answer {longest.TotalMilliseconds:0} ms: {reply}");
        Assert.IsTrue(isAccepted, reply);
        Assert.IsLessThan(MaxFreeze, longest);

        return state;
    }

    [TestMethod]
    public void LongLog_ShowsTheNewest_WithoutFreezing()
    {
        using var app = StartApp();

        Assert.AreEqual("ok", app.Send($"log fill {EntryCount}"));

        WaitFor(app, s => Number(s, "log") >= EntryCount && s["shown"] == MaxShown && IsNewest(s) && IsAtEnd(s));
    }

    [TestMethod]
    public void LogFile_ShowsWhatFits_AndWritesEverything()
    {
        using var app = StartApp();
        var file = Path.Combine(app.DataFolder, "commands.log");

        app.Send("log fill 500");
        WaitFor(app, s => Number(s, "log") >= 500 && Number(s, "extent") > Number(s, "viewport"));

        // The button itself, with the file dialog answered
        Assert.AreEqual("ok", app.Send($"picked {file}"));
        Assert.AreEqual("ok", app.Send("log press"));
        var fitted = WaitFor(app, s => s["file"] == file && IsNewest(s) && Number(s, "extent") <= Number(s, "viewport"));
        Assert.IsGreaterThan(3, Number(fitted, "shown"));
        Assert.AreEqual("True", fitted["switch"]);
        Assert.AreEqual($"Writing the log to {file}", fitted["tooltip"]);

        app.Send("log fill 3000");
        WaitFor(app, s => Number(s, "log") >= 3500 && IsNewest(s) && Number(s, "extent") <= Number(s, "viewport"));

        Assert.AreEqual("ok", app.Send("log press"));
        var state = WaitFor(app, s => s["file"] == "" && s["shown"] == MaxShown && IsAtEnd(s));
        Assert.AreEqual("False", state["switch"]);
        Assert.AreEqual("Write log to a file…", state["tooltip"]);

        Assert.AreEqual(3500, File.ReadAllLines(file).Count(line => line.Contains("⁞ entry ")));
    }

    [TestMethod]
    public void LogFile_ThatCantBeWritten_LeavesTheSwitchOff()
    {
        using var app = StartApp();

        app.Send($"picked {Path.Combine(app.DataFolder, "missing", "commands.log")}");
        app.Send("log press");

        Assert.AreEqual("Error Writing File", app.SendUntil("dialog", r => r != "none", ShowTimeout));
        Assert.AreEqual("False", Parse(app.Send("log"))["switch"]);
    }
}

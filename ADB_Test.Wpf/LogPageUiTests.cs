#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ADB_Test;

/// <summary>
/// The command log page with a long log, in the Debug build of the WPF app, off screen. Needs adb, but no phone.
/// Run: set ADB_EXPLORER_UI_TESTS=1, build ADB Explorer in Debug, then dotnet test --filter LogPageUiTests
/// </summary>
[TestClass]
[TestCategory("Device")]
[DoNotParallelize]
public class LogPageUiTests
{
    private const int EntryCount = 10_000;

    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(10);

    // Building the longest text shown takes well under a second
    private static readonly TimeSpan ShowTimeout = TimeSpan.FromSeconds(5);

    // Windows calls a window hung after 5 s without an answer
    private static readonly TimeSpan MaxFreeze = TimeSpan.FromSeconds(2);

    public TestContext TestContext { get; set; } = null!;

    private static Dictionary<string, string> Parse(string state) => state.Split(';')
        .Select(part => part.Split('=', 2))
        .Where(part => part.Length == 2)
        .ToDictionary(part => part[0], part => part[1]);

    private static bool IsAtEnd(Dictionary<string, string> state)
        => Math.Abs(int.Parse(state["extent"]) - int.Parse(state["viewport"]) - int.Parse(state["offset"])) <= 1;

    /// <summary>Whether the last line is the log's newest: a filled entry's number, or a command the app ran since.</summary>
    private static bool IsNewest(Dictionary<string, string> state)
        => !state["last"].Contains("entry ") || state["last"].Contains($"entry {state["log"]} ");

    private static DebugApp StartApp()
    {
        if (Environment.GetEnvironmentVariable("ADB_EXPLORER_UI_TESTS") != "1")
            Assert.Inconclusive("Set ADB_EXPLORER_UI_TESTS=1 to run the UI tests.");

        var adb = Process.GetProcessesByName("adb").Select(p => p.MainModule?.FileName).FirstOrDefault(f => f is not null);
        if (adb is null)
            Assert.Inconclusive("No adb server is running.");

        var app = DebugApp.Start(adb!, new Dictionary<string, object> { ["EnableLog"] = true });

        // The app opens its first page once adb is checked, over any page shown before that
        StringAssert.Contains(app.SendUntil("page", r => r.Contains("DevicesPage"), StartTimeout), "DevicesPage");

        return app;
    }

    /// <summary>Waits for the page to show a state, and checks that the app answered all along.</summary>
    private Dictionary<string, string> WaitFor(DebugApp app, Func<Dictionary<string, string>, bool> accept)
    {
        var longest = TimeSpan.Zero;
        var total = Stopwatch.StartNew();
        Dictionary<string, string> state;
        string reply;

        do
        {
            var answer = Stopwatch.StartNew();
            reply = app.Send("log");
            state = Parse(reply);
            longest = answer.Elapsed > longest ? answer.Elapsed : longest;
        }
        while (!(state.ContainsKey("log") && accept(state)) && total.Elapsed < ShowTimeout);

        TestContext.WriteLine($"{total.ElapsedMilliseconds} ms, longest answer {longest.TotalMilliseconds:0} ms: {reply}");
        Assert.IsTrue(state.ContainsKey("log") && accept(state), reply);
        Assert.IsLessThan(MaxFreeze, longest);

        return state;
    }

    [TestMethod]
    public void LongLog_OpensAndGrows_WithoutFreezing()
    {
        using var app = StartApp();

        Assert.AreEqual("ok", app.Send($"log fill {EntryCount}"));
        Assert.AreEqual("ok", app.Send("page log"));
        WaitFor(app, s => int.Parse(s["log"]) >= EntryCount && s["shown"] == "1000" && IsAtEnd(s));

        // Entries coming in while the page is open
        Assert.AreEqual("ok", app.Send($"log fill {EntryCount}"));
        var state = WaitFor(app, s => int.Parse(s["log"]) >= 2 * EntryCount && s["last"].Contains("entry") && IsAtEnd(s));

        Assert.AreEqual("1000", state["shown"]);

        // One entry at a time on a full page, as while the app is used
        for (var i = 0; i < 20; i++)
        {
            var next = $"entry {int.Parse(Parse(app.Send("log"))["log"]) + 1} ";
            app.Send("log fill 1");
            WaitFor(app, s => s["last"].Contains(next) || int.Parse(s["log"]) > int.Parse(next.Split(' ')[1]));
        }
    }

    [TestMethod]
    public void LogFile_ShowsWhatFits_AndWritesEverything()
    {
        using var app = StartApp();
        var file = Path.Combine(app.DataFolder, "commands.log");

        app.Send("page log");
        app.Send("log fill 500");
        WaitFor(app, s => int.Parse(s["log"]) >= 500 && int.Parse(s["extent"]) > int.Parse(s["viewport"]));

        Assert.AreEqual("ok", app.Send($"log file {file}"));
        var fitted = WaitFor(app, s => s["file"] == file && int.Parse(s["extent"]) <= int.Parse(s["viewport"]));
        Assert.IsGreaterThan(3, int.Parse(fitted["shown"]));
        Assert.AreEqual("True", fitted["switch"]);
        Assert.AreEqual($"Writing the log to {file}", fitted["tooltip"]);

        app.Send("log fill 3000");
        WaitFor(app, s => int.Parse(s["log"]) >= 3500 && IsNewest(s) && int.Parse(s["extent"]) <= int.Parse(s["viewport"]));

        Assert.AreEqual("ok", app.Send("log file off"));
        var state = WaitFor(app, s => s["file"] == "" && int.Parse(s["extent"]) > int.Parse(s["viewport"]) && IsAtEnd(s));
        Assert.AreEqual("False", state["switch"]);
        Assert.AreEqual("Write log to a file…", state["tooltip"]);

        var lines = File.ReadAllLines(file);
        Assert.AreEqual(3500, lines.Count(line => line.Contains("⁞ entry ")));
        Assert.IsLessThanOrEqualTo(int.Parse(state["log"]), lines.Length);
    }
}

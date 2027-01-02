using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ADB_Test;

[TestClass]
public class CommandLogFileTests
{
    // Long enough that no test sees a timed write it doesn't wait for
    private static readonly TimeSpan NoFlush = TimeSpan.FromHours(1);

    private readonly string _folder = Directory.CreateTempSubdirectory("adbx-log-test-").FullName;
    private readonly LogCollection _log = [];

    private string FilePath => Path.Combine(_folder, "commands.log");

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_folder, true);

    private string[] Read()
    {
        using StreamReader reader = new(new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));

        return reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    private string[] ReadContents() => [.. Read().Select(line => line.Split(" ⁞ ")[1])];

    [TestMethod]
    public void Start_WritesTheLogSoFar_AndStopWritesTheRest()
    {
        CommandLogFile file = new(_log, NoFlush);
        _log.Add(new("before", new DateTime(2026, 1, 2, 3, 4, 5)));

        file.Start(FilePath);
        StringAssert.StartsWith(Read().Single(), "2026-01-02 03");

        _log.Add(new("during"));
        CollectionAssert.AreEqual(new[] { "before" }, ReadContents(), "New entries wait for the next write");

        file.Stop();
        _log.Add(new("after"));

        Assert.IsFalse(file.IsActive);
        CollectionAssert.AreEqual(new[] { "before", "during" }, ReadContents());
    }

    [TestMethod]
    public void Entries_AreWrittenOnTheTimer()
    {
        CommandLogFile file = new(_log, TimeSpan.FromMilliseconds(50));
        file.Start(FilePath);
        _log.Add(new("timed"));

        Assert.IsTrue(SpinWait.SpinUntil(() => Read().Length == 1, TimeSpan.FromSeconds(2)));
        file.Stop();
    }

    [TestMethod]
    public void ExistingFile_IsContinued()
    {
        File.WriteAllText(FilePath, $"kept ⁞ kept{Environment.NewLine}");
        CommandLogFile file = new(_log, NoFlush);
        _log.Add(new("new"));

        file.Start(FilePath);
        file.Stop();

        CollectionAssert.AreEqual(new[] { "kept", "new" }, ReadContents());
    }

    [TestMethod]
    public void SameFileAgain_RepeatsNothing_AndAddsWhatItMissed()
    {
        CommandLogFile file = new(_log, NoFlush);
        _log.Add(new("one"));
        file.Start(FilePath);
        file.Stop();

        _log.Add(new("two"));
        file.Start(FilePath);
        file.Stop();

        CollectionAssert.AreEqual(new[] { "one", "two" }, ReadContents());
    }

    [TestMethod]
    public void ClearingTheLog_KeepsEntriesWaitingToBeWritten()
    {
        CommandLogFile file = new(_log, NoFlush);
        file.Start(FilePath);
        _log.Add(new("one"));
        _log.Clear();
        _log.Add(new("two"));
        file.Stop();

        CollectionAssert.AreEqual(new[] { "one", "two" }, ReadContents());
    }

    [TestMethod]
    public void Start_ThrowsAndStaysOff_WhenTheFileCantBeOpened()
    {
        CommandLogFile file = new(_log, NoFlush);

        Assert.Throws<IOException>(() => file.Start(Path.Combine(_folder, "missing", "commands.log")));
        Assert.IsFalse(file.IsActive);
    }

    [TestMethod]
    public void SameFileAgain_AfterItWasDeleted_GetsTheWholeLog()
    {
        CommandLogFile file = new(_log, NoFlush);
        _log.Add(new("one"));
        file.Start(FilePath);
        file.Stop();
        File.Delete(FilePath);

        _log.Add(new("two"));
        file.Start(FilePath);
        file.Stop();

        CollectionAssert.AreEqual(new[] { "one", "two" }, ReadContents());
    }

    // A locked part of a file fails its writes on Windows only
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void FailedWrite_StopsAndReports_AndStartingAgainLosesNothing()
    {
        CommandLogFile file = new(_log, NoFlush);
        Exception? error = null;
        file.Failed += e => error = e;

        _log.Add(new("one"));
        file.Start(FilePath);
        _log.Add(new("two"));

        using (FileStream other = new(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            other.Lock(0, long.MaxValue);
            file.Stop();
        }

        Assert.IsInstanceOfType<IOException>(error);
        Assert.IsFalse(file.IsActive);

        file.Start(FilePath);
        file.Stop();

        CollectionAssert.AreEqual(new[] { "one", "two" }, ReadContents());
    }

    [TestMethod]
    public void EntriesFromManyThreads_AreAllLoggedAndWrittenInOrder()
    {
        CommandLogFile file = new(_log, TimeSpan.FromMilliseconds(5));

        // With two handlers, an add during another thread's add would throw
        _log.CollectionChanged += (_, _) => { };
        file.Start(FilePath);

        Parallel.For(0, 8, thread =>
        {
            for (var i = 0; i < 1000; i++)
                _log.Add(new($"{thread}-{i}"));
        });
        file.Stop();

        Assert.AreEqual(8000, _log.Count);
        CollectionAssert.AreEqual(_log.Select(entry => entry.Content).ToArray(), ReadContents());
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static ADB_Explorer.Helpers.MergeConflicts;

namespace ADB_Test;

/// <summary>Which items of a copy meet existing ones, and what is left out when some are to be skipped.</summary>
[TestClass]
public class MergeConflictsTests
{
    private static readonly HashSet<string> None = [];

    [TestMethod]
    public void IndexArchiveFolder_ListsBelowTheFolder()
    {
        ArchiveEntry[] entries =
        [
            Entry("docs", true),
            Entry("docs/a.txt", false),
            Entry("docs/sub/", true),
            Entry("docs/sub/b.txt", false),
            Entry("docs2/c.txt", false),
        ];

        var index = IndexArchiveFolder(entries, "docs", StringComparer.Ordinal);
        CollectionAssert.AreEquivalent(new[] { "a.txt", "sub", "sub/b.txt" }, index.Keys.ToArray());
        Assert.IsTrue(index["sub"].IsDirectory);
        Assert.IsFalse(index["a.txt"].IsDirectory);

        Assert.AreEqual(5, IndexArchiveFolder(entries, "", StringComparer.Ordinal).Count, "The whole archive");
    }

    [TestMethod]
    public void IsKept_LeavesOutWhatIsntReplaced()
    {
        DestEntry file = new(true, false, 1, null);
        DestEntry folder = new(true, true, null, null);
        HashSet<string> replaced = ["a"];

        Assert.IsTrue(IsKept("a", false, default, None), "Nothing is there");
        Assert.IsTrue(IsKept("a", true, folder, None), "A folder merges into a folder");
        Assert.IsFalse(IsKept("a", false, file, None));
        Assert.IsFalse(IsKept("a", true, file, None), "A folder doesn't take a file's place unasked");
        Assert.IsTrue(IsKept("a", true, file, replaced));
    }

    [TestMethod]
    public void SkippedInside_IsRelativeToTheFolder()
    {
        HashSet<string> conflicts = ["dir/a.txt", "dir/sub/b.txt", "dir2/c.txt", "top.txt"];
        HashSet<string> replaced = ["dir/a.txt"];

        CollectionAssert.AreEqual(new[] { "sub/b.txt" }, SkippedInside("dir", replaced, conflicts));
        Assert.AreEqual(0, SkippedInside("dir", conflicts, conflicts).Length);
    }

    [TestMethod]
    [Timeout(5000)]
    public async Task Resolve_AsksOnlyAboutTakenNames()
    {
        var target = Path.Combine(Path.GetTempPath(), $"adbx-merge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(target);
        try
        {
            File.WriteAllText(Path.Combine(target, "taken.txt"), "old");
            string[] names = ["taken.txt", "free.txt"];
            List<string> asked = [];

            async Task<string[]> Resolve(IReadOnlySet<string> answer)
            {
                var outcome = await MergeConflicts.Resolve(
                    names, name => new ConflictCandidate(name, name, false, 9, DateTime.UtcNow.AddDays(-1)), target,
                    name => GetLocalDestEntry(target, name), sourceIsLocal: true, targetIsLocal: true, deviceId: null, StringComparer.Ordinal,
                    conflicts =>
                    {
                        asked.AddRange(conflicts.Select(c => c.Name));
                        return Task.FromResult(answer);
                    });

                return outcome?.Items.ToArray();
            }

            CollectionAssert.AreEqual(new[] { "free.txt" }, await Resolve(None), "Skipped");
            CollectionAssert.AreEqual(names, await Resolve(new HashSet<string> { "taken.txt" }), "Replaced");
            Assert.IsNull(await Resolve(null), "Cancelled");
            CollectionAssert.AreEqual(new[] { "taken.txt", "taken.txt", "taken.txt" }, asked);

            names = ["free.txt"];
            CollectionAssert.AreEqual(names, await Resolve(null), "Nothing to ask");
        }
        finally
        {
            Directory.Delete(target, true);
        }
    }

    private static ArchiveEntry Entry(string path, bool isDirectory) => new(path, isDirectory, 1, null);
}

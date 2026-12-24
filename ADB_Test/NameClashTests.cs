using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static ADB_Explorer.Helpers.MergeConflicts;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Test;

/// <summary>
/// Items taken together from several folders, as from search results: those of one name are asked about
/// like files that are already in the target, and what isn't chosen is never transferred.
/// </summary>
[TestClass]
public class NameClashTests
{
    private string _root = "";

    private string Target => Path.Combine(_root, "target");

    [TestInitialize]
    public void CreateFolders()
    {
        _root = Directory.CreateTempSubdirectory("adbx-clash-").FullName;
        Directory.CreateDirectory(Target);
    }

    [TestCleanup]
    public void DeleteFolders() => Directory.Delete(_root, recursive: true);

    [TestMethod]
    public async Task DifferentNames_AreNotAskedAbout()
    {
        string[] items = [Add("a/one.txt"), Add("b/deep/two.txt")];

        var outcome = await Resolve(items, _ => throw new AssertFailedException("Nothing clashes"));
        CollectionAssert.AreEqual(items, outcome!.Value.Items.ToArray());
    }

    [TestMethod]
    public async Task SameName_IsAsked_WithBothFolders()
    {
        string[] items = [Add("a/x.txt", "1"), Add("b/deep/x.txt", "22")];

        IReadOnlyList<ConflictComparisonInfo> asked = [];
        await Resolve(items, rows =>
        {
            asked = rows;
            return [];
        });

        Assert.AreEqual(1, asked.Count);
        Assert.AreEqual("x.txt", asked[0].Name);
        Assert.AreEqual(2, asked[0].SourceSize);
        Assert.AreEqual(1, asked[0].DestSize);
        Assert.AreEqual(Path.Combine(_root, "b", "deep"), asked[0].SourceFolder);
        Assert.AreEqual(Path.Combine(_root, "a"), asked[0].DestFolder);
    }

    [TestMethod]
    public async Task SameName_ReplaceTakesTheLater_SkipTheFirst()
    {
        string[] items = [Add("a/x.txt"), Add("b/x.txt"), Add("a/other.txt")];

        var replaced = await Resolve(items, All);
        CollectionAssert.AreEqual(new[] { items[1], items[2] }, replaced!.Value.Items.ToArray());
        Assert.AreEqual(1, replaced.Value.Answers.SkippedCount);

        var skipped = await Resolve(items, _ => []);
        CollectionAssert.AreEqual(new[] { items[0], items[2] }, skipped!.Value.Items.ToArray());
        Assert.AreEqual(1, skipped.Value.Answers.SkippedCount);

        Assert.IsNull(await Resolve(items, _ => null), "Cancelled");
    }

    [TestMethod]
    public async Task ThreeOfAName_LeaveOne()
    {
        string[] items = [Add("a/x.txt"), Add("b/x.txt"), Add("c/x.txt")];

        CollectionAssert.AreEqual(new[] { items[2] }, (await Resolve(items, All))!.Value.Items.ToArray());
        CollectionAssert.AreEqual(new[] { items[0] }, (await Resolve(items, _ => []))!.Value.Items.ToArray());

        // Only the second is chosen
        CollectionAssert.AreEqual(new[] { items[1] }, (await Resolve(items, rows => [rows[0].Key]))!.Value.Items.ToArray());
    }

    [TestMethod]
    public async Task NameTakenInTheTargetToo_SkippingAll_LeavesTheTargets()
    {
        Add("target/x.txt", "old");
        string[] items = [Add("a/x.txt"), Add("b/x.txt")];

        IReadOnlyList<ConflictComparisonInfo> asked = [];
        var skipped = await Resolve(items, rows =>
        {
            asked = rows;
            return [];
        });

        Assert.AreEqual(2, asked.Count);
        Assert.IsNull(asked[0].DestFolder, "The target's file is the one it's compared with");
        Assert.AreEqual(0, skipped!.Value.Items.Count);

        // The first over the target's, the second skipped
        var first = await Resolve(items, rows => [rows[0].Key]);
        CollectionAssert.AreEqual(new[] { items[0] }, first!.Value.Items.ToArray());
        Assert.IsTrue(first.Value.Answers.IsReplaced(items[0], "x.txt"));
    }

    [TestMethod]
    public async Task CaseOnlyDifference_ClashesWhereCaseIsIgnored()
    {
        string[] items = [Add("a/Photo.jpg"), Add("b/photo.JPG")];

        var asked = 0;
        await Resolve(items, rows =>
        {
            asked = rows.Count;
            return [];
        }, StringComparer.InvariantCultureIgnoreCase);
        Assert.AreEqual(1, asked);

        var kept = await Resolve(items, _ => throw new AssertFailedException("Two names"), StringComparer.Ordinal);
        Assert.AreEqual(2, kept!.Value.Items.Count);
    }

    [TestMethod]
    public async Task SameNamedFolders_Merge_AndOnlyTheirFilesAreAsked()
    {
        Add("a/dir/same.txt");
        Add("a/dir/onlyA.txt");
        Add("b/dir/same.txt");
        Add("b/dir/sub/onlyB.txt");
        string[] items = [Path.Combine(_root, "a", "dir"), Path.Combine(_root, "b", "dir")];

        IReadOnlyList<ConflictComparisonInfo> asked = [];
        var replaced = await Resolve(items, rows =>
        {
            asked = rows;
            return All(rows);
        });

        Assert.AreEqual(1, asked.Count);
        Assert.AreEqual(Path.Combine("dir", "same.txt"), asked[0].Name);

        CollectionAssert.AreEqual(items, replaced!.Value.Items.ToArray());
        CollectionAssert.AreEqual(new[] { "onlyA.txt" }, Kept(replaced.Value, items[0]));
        CollectionAssert.AreEqual(new[] { "same.txt", "sub/onlyB.txt" }, Kept(replaced.Value, items[1]));

        var skipped = await Resolve(items, _ => []);
        CollectionAssert.AreEqual(new[] { "onlyA.txt", "same.txt" }, Kept(skipped!.Value, items[0]));
        CollectionAssert.AreEqual(new[] { "sub/onlyB.txt" }, Kept(skipped.Value, items[1]));
    }

    [TestMethod]
    public async Task FolderAndFileOfAName_LeaveOneOfThem()
    {
        Add("a/x/in.txt");
        string[] items = [Path.Combine(_root, "a", "x"), Add("b/x")];

        CollectionAssert.AreEqual(new[] { items[1] }, (await Resolve(items, All))!.Value.Items.ToArray());
        CollectionAssert.AreEqual(new[] { items[0] }, (await Resolve(items, _ => []))!.Value.Items.ToArray());
    }

    [TestMethod]
    public async Task OtherItems_KeepTheirOwnAnswers()
    {
        Add("target/taken.txt", "old");
        string[] items = [Add("a/x.txt"), Add("b/x.txt"), Add("a/taken.txt"), Add("b/free.txt")];

        // Replaces only the one the target has
        var outcome = await Resolve(items, rows => [rows.Single(r => r.Name == "taken.txt").Key]);
        CollectionAssert.AreEqual(new[] { items[0], items[2], items[3] }, outcome!.Value.Items.ToArray());
        Assert.IsTrue(outcome.Value.Answers.IsReplaced(items[2], "taken.txt"));
    }

    [TestMethod]
    public async Task OtherKinds_AreDisplaced_WhereTheItemGoesInstead()
    {
        // In the target: a file and a folder each, on their own and inside a merged folder
        Add("target/file", "old");
        Add("target/folder/in.txt", "old");
        Add("target/dir/file", "old");
        Add("target/dir/folder/in.txt", "old");
        Add("a/file/new.txt");
        Add("a/folder");
        Add("a/dir/file/new.txt");
        Add("a/dir/folder");
        string[] items = [.. new[] { "file", "folder", "dir" }.Select(name => Path.Combine(_root, "a", name))];

        var replaced = (await Resolve(items, All))!.Value;
        string[] Displaced(MergeOutcome<string> outcome, int item) => [.. outcome.Answers.DisplacedBy(items[item], Target).Select(path => Path.GetRelativePath(Target, path))];

        CollectionAssert.AreEqual(new[] { "file" }, Displaced(replaced, 0));
        CollectionAssert.AreEqual(new[] { "folder" }, Displaced(replaced, 1));
        CollectionAssert.AreEquivalent(new[] { Path.Combine("dir", "file"), Path.Combine("dir", "folder") }, Displaced(replaced, 2));

        // Skipped, only a folder inside a merged one still takes a file's place
        var skipped = (await Resolve(items, _ => []))!.Value;
        Assert.AreEqual(0, Displaced(skipped, 0).Length + Displaced(skipped, 1).Length);
        CollectionAssert.AreEqual(new[] { Path.Combine("dir", "file") }, Displaced(skipped, 2));

        // The same with a second folder to merge
        Add("b/dir/other.txt");
        items = [items[2], Path.Combine(_root, "b", "dir")];
        replaced = (await Resolve(items, All))!.Value;
        CollectionAssert.AreEquivalent(new[] { Path.Combine("dir", "file"), Path.Combine("dir", "folder") }, Displaced(replaced, 0));
        Assert.AreEqual(0, Displaced(replaced, 1).Length);

        // Either of two folders may arrive first where a file is
        Add("b/dir/file/other.txt");
        replaced = (await Resolve(items, All))!.Value;
        CollectionAssert.AreEqual(new[] { Path.Combine("dir", "file") }, Displaced(replaced, 1));
    }

    [TestMethod]
    public async Task ItemsAlreadyInTheTarget_ArentAskedAbout_AndComeFirst()
    {
        string[] items = [Add("a/x.txt"), Add("target/x.txt", "old")];

        IReadOnlyList<ConflictComparisonInfo> asked = [];
        var outcome = await Resolve(items, rows =>
        {
            asked = rows;
            return All(rows);
        }, isInPlace: path => path == items[1]);

        Assert.AreEqual(1, asked.Count);
        Assert.IsNull(asked[0].DestFolder);
        CollectionAssert.AreEqual(new[] { items[1], items[0] }, outcome!.Value.Items.ToArray(), "It's copied before it's replaced");
    }


    [TestMethod]
    public void PerFileRows_TellTheirFolders_FromTheCommonOne()
    {
        DateTime date = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var rows = ConflictItemDecision.ListOf(
        [
            Row("x.txt", "1", date, date) with { SourceFolder = "/sdcard/files/two/deep", DestFolder = "/sdcard/files/one" },
            Row("y.txt", "2", date, date) with { SourceFolder = "/sdcard/files" },
        ]);

        Assert.AreEqual("/sdcard/files", ConflictItemDecision.HeaderSource(rows, "/other"));
        CollectionAssert.AreEqual(new[] { "files/two/deep", "files" }, rows.Select(r => r.SourceFolder).ToArray());
        CollectionAssert.AreEqual(new[] { "files/one", null }, rows.Select(r => r.DestFolder).ToArray());

        // One folder for all is the header's alone
        rows = ConflictItemDecision.ListOf([Row("x.txt", "1", date, date) with { SourceFolder = "/sdcard/files" }]);
        Assert.IsNull(rows[0].SourceFolder);
        Assert.AreEqual("/sdcard/files", ConflictItemDecision.HeaderSource(rows, "/sdcard/files"));
    }

    [TestMethod]
    public void PerFileRows_OfOneName_TakeOneReplacement()
    {
        DateTime older = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var rows = ConflictItemDecision.ListOf(
        [
            Row("x.txt", "1", older.AddDays(2), older),
            Row("x.txt", "2", older.AddDays(1), older),
            Row("y.txt", "3", older.AddDays(1), older),
        ]);

        CollectionAssert.AreEqual(new[] { true, false, true }, rows.Select(r => r.Replace).ToArray(), "The newest is picked first");

        rows[1].Replace = true;
        CollectionAssert.AreEqual(new[] { false, true, true }, rows.Select(r => r.Replace).ToArray());
        CollectionAssert.AreEqual(new[] { true, false, false }, rows.Select(r => r.Skip).ToArray());

        rows[1].Skip = true;
        CollectionAssert.AreEqual(new[] { false, false, true }, rows.Select(r => r.Replace).ToArray(), "None of them has to be");
    }

    [TestMethod]
    [DataRow("/sdcard/b", "/sdcard/b/x.txt", DisplayName = "First folder's path is shorter")]
    [DataRow("/sdcard/b", "/sdcard/much/deeper/folder/x.txt", DisplayName = "First folder's path is shorter than the item's")]
    [DataRow("/sdcard/a/very/deep/folder/of/its/own", "/sdcard/x.txt", DisplayName = "First folder's path is longer")]
    public void BatchItems_LandUnderTheirOwnNames(string parent, string path)
    {
        SyncFile root = new(parent, FileType.Folder);
        SyncFile file = new(path, FileType.File);
        SyncFile folder = new("/other/dir", FileType.Folder);
        SyncFile inner = new("/other/dir/sub/in.txt", FileType.File);
        folder.Children.Add(inner);
        root.Children.AddRange([file, folder]);

        var names = SyncTransfer.BatchTargets(root, top => top.FullName);
        Assert.AreEqual("x.txt", names[file]);
        Assert.AreEqual("dir", names[folder]);
        Assert.AreEqual("dir/sub/in.txt", names[inner]);
    }

    private static ConflictComparisonInfo Row(string name, string key, DateTime source, DateTime dest)
        => new(name, false, 1, source, 1, dest, false) { Key = key };

    private static HashSet<string> All(IReadOnlyList<ConflictComparisonInfo> rows) => [.. rows.Select(r => r.Key)];

    private string Add(string relative, string content = "content")
    {
        var path = Path.Combine([_root, .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);

        return path;
    }

    /// <summary>The files of a folder that are transferred, relative to it.</summary>
    private static string[] Kept(MergeOutcome<string> outcome, string folder)
    {
        var tree = SyncFile.FromLocal(folder);
        var (replaced, conflicts) = outcome.Answers.SetsOf(folder);
        FilterSyncTreeByConflictResolution(tree, Path.GetFileName(folder), replaced, conflicts, Path.DirectorySeparatorChar);

        return [.. tree.AllChildren().Where(f => !f.IsDirectory)
            .Select(f => Path.GetRelativePath(folder, f.FullPath).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];
    }

    private Task<MergeOutcome<string>?> Resolve(string[] items, Func<IReadOnlyList<ConflictComparisonInfo>, HashSet<string>?> answer, StringComparer? comparer = null, Func<string, bool>? isInPlace = null)
        => MergeConflicts.Resolve(
            items,
            path =>
            {
                var name = Path.GetFileName(path);
                var entry = GetLocalDestEntry(Path.GetDirectoryName(path)!, name);

                return new(path, name, entry.IsDirectory, entry.Size, entry.MtimeUtc);
            },
            Target,
            name => GetLocalDestEntry(Target, name),
            sourceIsLocal: true,
            targetIsLocal: true,
            deviceId: null,
            comparer ?? StringComparer.Ordinal,
            rows => Task.FromResult<IReadOnlySet<string>?>(answer(rows)),
            isInPlace: isInPlace);
}

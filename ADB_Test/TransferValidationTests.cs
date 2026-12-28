#nullable enable

using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ADB_Test;

/// <summary>Comparing an operation's files with their sources, from their hashes.</summary>
[TestClass]
public class TransferValidationTests
{
    private static TransferredFile File(string name, string sourceFolder = "/source", string targetFolder = "/target")
        => new($"{sourceFolder}/{name}", $"{targetFolder}/{name}");

    private static Dictionary<FileSpot, FileHash> Hashes(params (string Path, string Hash)[] hashes)
        => hashes.ToDictionary(item => new FileSpot(item.Path), item => FileHash.Of(item.Hash));

    [TestMethod]
    public void MatchingFiles_Pass()
    {
        var result = TransferValidation.Compare([File("a"), File("b")],
            Hashes(("/source/a", "aa"), ("/source/b", "bb")),
            Hashes(("/target/a", "AA"), ("/target/b", "bb")));

        Assert.IsTrue(result.IsPassed);
    }

    [TestMethod]
    public void SourceWithoutHashes_IsntValidated()
    {
        var result = TransferValidation.Compare([File("a"), File("b")], Hashes(), Hashes(("/target/a", "aa"), ("/target/b", "bb")));

        Assert.IsFalse(result.IsPossible);
        Assert.IsFalse(result.IsPassed);
        Assert.IsFalse(result.IsEmpty, "There were files");
    }

    [TestMethod]
    public void NothingToCompare_DoesntPass()
    {
        var result = TransferValidation.Compare([], Hashes(), Hashes());

        Assert.IsTrue(result.IsEmpty);
        Assert.IsFalse(result.IsPassed);
    }

    [TestMethod]
    public void EachFailure_TellsItsReason()
    {
        var source = Hashes(("/source/same", "aa"), ("/source/differs", "aa"), ("/source/missing", "aa"), ("/source/unreadable", "aa"));
        var target = Hashes(("/target/same", "aa"), ("/target/differs", "bb"), ("/target/no source", "aa"));
        target["/target/unreadable"] = FileHash.Unreadable;

        var result = TransferValidation.Compare([File("same"), File("differs"), File("missing"), File("unreadable"), File("no source")], source, target);

        CollectionAssert.AreEqual(
            new[] { ValidationState.Passed, ValidationState.Mismatch, ValidationState.Missing, ValidationState.Unreadable, ValidationState.NoSource },
            result.Files.Select(file => file.State).ToArray());
        Assert.IsFalse(result.IsPassed);
    }

    /// <summary>A link in an archive has no content, so it neither passes nor fails.</summary>
    [TestMethod]
    public void LinkInAnArchive_IsLeftOut()
    {
        var source = Hashes(("/source/a", "aa"));
        source["/source/link"] = FileHash.Link;

        var result = TransferValidation.Compare([File("a"), File("link")], source, Hashes(("/target/a", "aa")));

        Assert.IsTrue(result.IsPassed);
        Assert.AreEqual(1, result.Files.Count);
    }

    [TestMethod]
    public void SkippedFiles_ArentCompared()
    {
        var files = TransferValidation.Pairs("/source/folder", ["/source/folder/a", "/source/folder/sub/skipped", "/source/folder/sub/b"], "/target/folder", ["sub/skipped"]);

        CollectionAssert.AreEquivalent(
            new[] { File("folder/a"), File("folder/sub/b") },
            files.ToArray());
    }

    /// <summary>Files of one name from several folders are each compared with their own source.</summary>
    [TestMethod]
    public void BatchFromSeveralFolders_ComparesEachWithItsOwnSource()
    {
        TransferredFile[] files = [new("/one/name", "/target/name"), new("/two/name", "/target/name (2)")];
        var source = Hashes(("/one/name", "aa"), ("/two/name", "bb"));

        Assert.IsTrue(TransferValidation.Compare(files, source, Hashes(("/target/name", "aa"), ("/target/name (2)", "bb"))).IsPassed);

        var swapped = TransferValidation.Compare(files, source, Hashes(("/target/name", "bb"), ("/target/name (2)", "aa")));
        Assert.AreEqual(2, swapped.Failed.Count());
    }

    [TestMethod]
    public void FilesOnThisComputer_AreCompared()
    {
        var folder = Directory.CreateTempSubdirectory("adbx-validation-").FullName;
        try
        {
            string PathOf(string name, string content)
            {
                var path = Path.Combine(folder, name);
                System.IO.File.WriteAllText(path, content);

                return path;
            }

            TransferredFile same = new(PathOf("a", "one"), PathOf("a copy", "one"));
            TransferredFile differs = new(PathOf("b", "one"), PathOf("b copy", "two"));

            var result = TransferValidation.Validate([same, differs], null, null, CancellationToken.None);

            Assert.IsTrue(result.IsPossible);
            Assert.AreEqual(differs, result.Failed.Single().File);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    #region Sending files again

    /// <summary>Resends over a made-up target, whose files pass once <paramref name="sendsNeeded"/> more sends were made.</summary>
    private static async Task<(ValidationResult Result, int Sends)> Resend(int retries, int sendsNeeded, Func<IReadOnlyList<TransferredFile>, IReadOnlyList<TransferredFile>>? sent = null)
    {
        var sends = 0;
        ValidationResult Validate(IReadOnlyList<TransferredFile> files) => new([.. files.Select(file =>
        {
            var differs = file.Source.Path.EndsWith("bad") && sends < sendsNeeded;

            return new ValidatedFile(file, differs ? ValidationState.Mismatch : ValidationState.Passed);
        })]);

        var result = await TransferValidation.Resend(Validate([File("good"), File("bad")]), retries, failed =>
        {
            Assert.AreEqual(File("bad"), failed.Single(), "Only what differs is sent again");
            sends++;

            return Task.FromResult(sent?.Invoke(failed) ?? failed);
        }, Validate);

        return (result, sends);
    }

    [TestMethod]
    [DataRow(0, 1, 0, false)]
    [DataRow(1, 1, 1, true)]
    [DataRow(3, 2, 2, true)]
    [DataRow(2, 5, 2, false)]
    public async Task FilesThatDiffer_AreSentAgainUpToTheRetryCount(int retries, int sendsNeeded, int expectedSends, bool isPassed)
    {
        var (result, sends) = await Resend(retries, sendsNeeded);

        Assert.AreEqual(expectedSends, sends);
        Assert.AreEqual(isPassed, result.IsPassed);
        Assert.AreEqual(2, result.Files.Count);
    }

    [TestMethod]
    public async Task FileThatFailsToTransferAgain_StaysFailed()
    {
        var (result, sends) = await Resend(retries: 3, sendsNeeded: 1, sent: _ => []);

        Assert.AreEqual(1, sends);
        Assert.IsFalse(result.IsPassed);
    }

    /// <summary>With no source to send from, sending again is pointless.</summary>
    [TestMethod]
    public async Task FileWithoutASource_IsntSentAgain()
    {
        ValidationResult failed = new([new(File("a"), ValidationState.NoSource), new(File("b"), ValidationState.Passed)]);

        var result = await TransferValidation.Resend(failed, 3, _ => throw new AssertFailedException("Sent again"), _ => throw new AssertFailedException("Checked again"));

        Assert.AreEqual(failed, result);
    }

    /// <summary>Two names that are one file on the target replace each other, however often they're sent.</summary>
    [TestMethod]
    public async Task FilesThatReplaceEachOther_NeverPass()
    {
        TransferredFile lower = File("name"), upper = File("NAME");
        var onTarget = upper;
        ValidationResult Validate(IReadOnlyList<TransferredFile> files)
            => new([.. files.Select(file => new ValidatedFile(file, file == onTarget ? ValidationState.Passed : ValidationState.Mismatch))]);

        var result = await TransferValidation.Resend(Validate([lower, upper]), 1, failed =>
        {
            onTarget = failed.Single();

            return Task.FromResult(failed);
        }, Validate);

        Assert.IsFalse(result.IsPassed);
    }

    #endregion

    private sealed class CanceledOperation() : FileOperationBase(null!, null!)
    {
        public List<bool> Validating { get; } = [];

        public ValidationResult? Result { init => Validation = value; }

        public override SyncFile AndroidPath => (SyncFile)FilePath;

        protected override IReadOnlyList<TransferredFile> ListTransferred(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return [];
        }

        public void Run() => ValidateBeforeCompletion(new CancellationToken(canceled: true));

        protected override void SetValidating(bool value) => Validating.Add(value);

        protected override void ShowValidation(ValidationResult result) { }

        public override void Start() { }

        public override void ClearChildren() { }

        public override void AddUpdates(IEnumerable<FileOpProgressInfo> newUpdates) { }

        public override void AddUpdates(params FileOpProgressInfo[] newUpdates) { }
    }

    [TestMethod]
    public void CanceledValidation_DoesntStayInProgress()
    {
        CanceledOperation operation = new() { ValidatesWhenDone = true };

        Assert.ThrowsExactly<OperationCanceledException>(operation.Run);
        CollectionAssert.AreEqual(new[] { true, false }, operation.Validating);
        Assert.IsFalse(operation.MayRemoveSource);
    }

    [TestMethod]
    [DataRow(ValidationState.Passed, true)]
    [DataRow(ValidationState.NoSource, true)]
    [DataRow(ValidationState.Unreadable, true)]
    [DataRow(ValidationState.Mismatch, false)]
    [DataRow(ValidationState.Missing, false)]
    public void Move_KeepsItsSourceOnlyWhenFilesDiffer(ValidationState state, bool mayRemove)
    {
        ValidationResult result = new([new(File("a"), ValidationState.Passed), new(File("b"), state)]);

        Assert.AreEqual(mayRemove, new CanceledOperation { ValidatesWhenDone = true, Result = result }.MayRemoveSource);
    }

    [TestMethod]
    public void MoveThatCantBeValidated_RemovesItsSource()
        => Assert.IsTrue(new CanceledOperation { ValidatesWhenDone = true, Result = ValidationResult.NotPossible }.MayRemoveSource);

    [TestMethod]
    public void MissingTarget_IsToldWithoutASourceHash()
    {
        var result = TransferValidation.Compare([File("a")], new Dictionary<FileSpot, FileHash> { ["/source/a"] = FileHash.Unreadable }, Hashes());

        Assert.AreEqual(ValidationState.Missing, result.Files.Single().State);
    }

    [TestMethod]
    [DataRow(ValidationState.Unreadable)]
    [DataRow(ValidationState.NoSource)]
    public async Task ResentFileThatCantBeCheckedAgain_KeepsTheDifference(ValidationState state)
    {
        ValidationResult failed = new([new(File("a"), ValidationState.Mismatch)]);

        var result = await TransferValidation.Resend(failed, 1, Task.FromResult, sent => new([.. sent.Select(file => new ValidatedFile(file, state))]));

        Assert.IsTrue(result.HasDifferences);
    }

    [TestMethod]
    public async Task ErrorWhileSendingAgain_KeepsTheFailure()
    {
        ValidationResult failed = new([new(File("a"), ValidationState.Mismatch)]);

        var result = await TransferValidation.Resend(failed, 3, _ => throw new IOException(), _ => ValidationResult.NotPossible);

        Assert.IsTrue(result.HasDifferences);
    }
}

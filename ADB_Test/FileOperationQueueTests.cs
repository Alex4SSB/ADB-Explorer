using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using static ADB_Explorer.Services.FileOperationBase;

namespace ADB_Test;

[TestClass]
public class FileOperationQueueTests
{
    /// <summary>An operation that runs until the test ends it.</summary>
    private sealed class FakeOperation(OperationType type, LogicalDeviceViewModel device)
        : FileOperationBase(new SyncFile("/sdcard/a", AbstractFile.FileType.Folder), device)
    {
        public int Starts { get; private set; }

        public override SyncFile AndroidPath => (SyncFile)FilePath;

        public override void Start()
        {
            OperationName = type;
            Starts++;
            Status = OperationStatus.InProgress;
        }

        public void End(OperationStatus status) => Status = status;

        public override void ClearChildren() { }

        protected override void ShowValidation(ValidationResult result) { }

        public override void AddUpdates(IEnumerable<FileOpProgressInfo> newUpdates) { }

        public override void AddUpdates(params FileOpProgressInfo[] newUpdates) { }

        // The queue groups by type before starting, so the type is known from the start
        public FakeOperation Typed()
        {
            OperationName = type;

            return this;
        }
    }

    private static readonly LogicalDeviceViewModel Phone = new(LogicalDevice.From(
        new DeviceSnapshot("SERIALABC", "Phone", DeviceStatus.Ok, DeviceType.Local, RootStatus.Unchecked, "", default)));

    private int _savedMaxOps;

    [TestInitialize]
    public void SetUp()
    {
        _savedMaxOps = CoreData.Settings.MaxSimultaneousOps;
        CoreData.Settings.MaxSimultaneousOps = 2;
    }

    [TestCleanup]
    public void TearDown() => CoreData.Settings.MaxSimultaneousOps = _savedMaxOps;

    [TestMethod]
    public void Pulls_RunUpToTheLimit_ThenTheNextStarts()
    {
        FileOperationQueue<FakeOperation> queue = new();
        List<FakeOperation> pulls = [.. Enumerable.Range(0, 3).Select(_ => new FakeOperation(OperationType.Pull, Phone).Typed())];

        queue.AddOperations(pulls);

        Assert.AreEqual(2, pulls.Count(p => p.Status is OperationStatus.InProgress));
        Assert.AreEqual(OperationStatus.Waiting, pulls[2].Status);

        pulls[0].End(OperationStatus.Completed);

        Assert.AreEqual(OperationStatus.InProgress, pulls[2].Status);
        Assert.IsTrue(queue.IsActive);
    }

    [TestMethod]
    public void OtherOperations_RunOneAtATime()
    {
        FileOperationQueue<FakeOperation> queue = new();
        var first = new FakeOperation(OperationType.Delete, Phone).Typed();
        var second = new FakeOperation(OperationType.Delete, Phone).Typed();

        queue.AddOperations([first, second]);

        Assert.AreEqual(OperationStatus.InProgress, first.Status);
        Assert.AreEqual(OperationStatus.Waiting, second.Status);

        first.End(OperationStatus.Failed);

        Assert.AreEqual(OperationStatus.InProgress, second.Status);
        Assert.IsTrue(queue.AnyFailedOperations);

        second.End(OperationStatus.Completed);

        Assert.IsFalse(queue.HasIncompleteOperations);
        Assert.AreEqual(1, second.Starts);
    }
}

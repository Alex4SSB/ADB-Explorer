#nullable enable

using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using AdvancedSharpAdbClient.Receivers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Test;

/// <summary>Validating finished operations against a connected phone, without the app's window.</summary>
[TestClass]
[TestCategory("Device")]
[DoNotParallelize]
public class ValidationDeviceTests
{
    // Pseudo-accented names, with an emoji, to cover non-ASCII names end to end
    private static string N(string name) => TestNames.Pseudo(name);

    private static readonly string Remote = $"/sdcard/{N("adbx-validation-tests")}";
    // Its names are case sensitive, unlike the user storage's
    private static readonly string CaseSensitive = $"/data/local/tmp/{N("adbx-validation-tests")}";
    private static readonly string A = N("a.txt");
    private static readonly string B = N("b.txt");

    private static DeviceData? _device;
    private string _local = "";

    [ClassInitialize]
    public static void ClassInitialize(TestContext _)
    {
        // App's static ctor (reached through App.SafeInvoke) would kill adb when the test host exits
        Data.Settings = new AppSettings { KillAdbOnExit = false };
        AdbService.VerifyAdbVersion(AdbExplorerConst.ADB_PROCESS);

        try
        {
            var serial = Environment.GetEnvironmentVariable("ADB_EXPLORER_TEST_DEVICE");
            _device = new AdbClient().GetDevices()
                .FirstOrDefault(d => d.State is DeviceState.Online && !d.Serial.Contains("._adb-tls-") && (serial is null || d.Serial == serial));
        }
        catch
        {
            _device = null;
        }
    }

    [TestInitialize]
    public void Setup()
    {
        if (_device is not { } device)
        {
            Assert.Inconclusive("An online adb device is required.");
            return;
        }

        ShellCommands.FindCommands(device.Serial);
        Data.Settings.AutoRetryFailedItems = 0;
        Shell($"rm -rf {Remote} {CaseSensitive}; mkdir -p {Remote} && echo one > {Remote}/{A} && echo two > {Remote}/{B}");
        _local = Directory.CreateTempSubdirectory("adbx-validation-").FullName;
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (_device is null)
            return;

        Shell($"rm -rf {Remote} {CaseSensitive}");
        ShellCommands.FindCommands(_device.Serial);
        Directory.Delete(_local, true);
    }

    [TestMethod]
    public void SourceThatIsGone_IsNotValidated() => RunSta(() =>
    {
        var op = Pull(new SyncFile($"{Remote}/{A}") { Size = 4 }, Path.Combine(_local, A));
        Shell($"rm {Remote}/{A}");
        Validate(op);

        Assert.IsFalse(op.IsValidated, "Nothing was compared");
    });

    [TestMethod]
    public void SkippedFile_IsNotCompared() => RunSta(() =>
    {
        File.WriteAllText(Path.Combine(_local, B), "the user's own");

        // As the conflict dialog leaves the tree: without the skipped file
        SyncFile folder = new(Remote, FileType.Folder);
        folder.Children.Add(new($"{Remote}/{A}") { Size = 4 });
        var op = Pull(folder, _local);
        Validate(op);

        Assert.IsTrue(op.IsValidated, (op.StatusInfo as FailedOpProgressViewModel)?.Error);
    });

    [TestMethod]
    public void Pull_ValidatesWhenDone() => RunSta(() =>
    {
        var op = Pull(Folder(Remote, A, B), _local, validates: true);

        Assert.IsTrue(op.IsValidated, Error(op));
        Assert.AreEqual(2, op.Validation!.Files.Count);
    });

    [TestMethod]
    public void PushedMove_RemovesItsSourceOnlyWhenEveryFileInItWasPushed() => RunSta(() =>
    {
        var source = LocalFolder();
        var op = FileSyncOperation.PushFile(source, new SyncFile($"{Remote}/{N("new")}", FileType.Folder), Device(), Dispatcher.CurrentDispatcher);
        op.DropEffects = System.Windows.DragDropEffects.Move;
        Run(op, validates: true);

        Assert.IsTrue(op.IsValidated, Error(op));
        Assert.IsTrue(op.MayRemovePushed(source));

        File.WriteAllText(Path.Combine(_local, "late.txt"), "added after the folder was read");
        Assert.IsFalse(op.MayRemovePushed(source), "A file that wasn't pushed");
    });

    [TestMethod]
    public void Move_RemovesItsSourceOnceItMatched() => RunSta(() =>
    {
        var op = Move(Folder(Remote, A, B), $"{Remote}-moved");

        Assert.IsTrue(op.IsValidated, Error(op));
        Assert.AreEqual("", Shell($"ls -d {Remote} 2>/dev/null").Trim());
        Shell($"rm -rf {Remote}-moved");
    });

    /// <summary>Two names that are one on the target: all files are transferred, but one of them is lost.</summary>
    [TestMethod]
    [DataRow(0)]
    [DataRow(2, DisplayName = "Sending them again doesn't pass them either")]
    public void MoveThatDiffers_KeepsItsSource(int retries) => RunSta(() =>
    {
        Data.Settings.AutoRetryFailedItems = retries;
        Shell($"mkdir -p {CaseSensitive} && echo one > {CaseSensitive}/twin.txt && echo two > {CaseSensitive}/TWIN.txt");
        var op = Move(Folder(CaseSensitive, "twin.txt", "TWIN.txt"), $"{Remote}/{N("moved")}");

        Assert.AreEqual(FileOperationBase.OperationStatus.Completed, op.Status);
        Assert.IsTrue(op.IsFullyTransferred, "Only the validation keeps the source");
        Assert.IsFalse(op.IsValidated);
        Assert.IsInstanceOfType<FailedOpProgressViewModel>(op.StatusInfo);
        Assert.AreEqual(1, op.Children.Count(), "The file that differs is listed");
        Assert.AreEqual(2, Shell($"ls -1 {CaseSensitive}").Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    });

    [TestMethod]
    public void MoveThatCantBeValidated_RemovesItsSource() => RunSta(() =>
    {
        ShellCommands.DeviceCommands[_device!.Serial] = new();
        var op = Move(Folder(Remote, A, B), $"{Remote}-moved");

        Assert.IsTrue(op.IsFullyTransferred);
        Assert.IsFalse(op.IsValidated);
        Assert.AreEqual(ADB_Explorer.Strings.Resources.S_FILEOP_NOT_VALIDATED, (op.StatusInfo as CompletedShellProgressViewModel)?.Message);
        Assert.AreEqual("", Shell($"ls -d {Remote} 2>/dev/null").Trim());
        Shell($"rm -rf {Remote}-moved");
    });

    [TestMethod]
    public void MoveWithTheSettingOff_IsntValidated() => RunSta(() =>
    {
        var op = Move(Folder(Remote, A, B), $"{Remote}-moved", validates: false);

        Assert.IsNull(op.Validation);
        Assert.IsInstanceOfType<CompletedSyncProgressViewModel>(op.StatusInfo);
        Assert.AreEqual("", Shell($"ls -d {Remote} 2>/dev/null").Trim());
        Shell($"rm -rf {Remote}-moved");
    });

    /// <summary>A move deletes what isn't listed, so a listing that lacks files mustn't look like a folder with none.</summary>
    [TestMethod]
    public void FolderThatCantBeListed_IsNotTakenAsEmpty()
    {
        Shell($"mkdir -p {CaseSensitive}/empty {CaseSensitive}/full && echo one > {CaseSensitive}/full/{A} && ln -s {A} {CaseSensitive}/full/link");
        string[] Files(string name) => [.. TransferValidation.PlacedFiles(_device!.Serial, [new($"{CaseSensitive}/{name}", true, "/target", [])], CancellationToken.None)
            .Select(file => file.Target.Path)];

        Assert.AreEqual(0, Files("empty").Length);
        CollectionAssert.AreEqual(new[] { $"/target/{A}" }, Files("full"), "A link has nothing to compare");
        Assert.ThrowsExactly<IOException>(() => Files("gone"));
    }

    [TestMethod]
    public void CopyOnTheDevice_IsValidated() => RunSta(() =>
    {
        FileMoveOperation op = new(new FileClass(new FilePath(Remote, fileType: FileType.Folder)), new SyncFile($"{Remote}-copy", FileType.Folder), Device(), Dispatcher.CurrentDispatcher, System.Windows.DragDropEffects.Copy);
        Run(op, validates: true);
        Shell($"rm -rf {Remote}-copy");

        Assert.IsTrue(op.IsValidated, Error(op));
        Assert.AreEqual(2, op.Validation!.Files.Count);
    });

    [TestMethod]
    [DataRow("a.tar", "tar -cf")]
    [DataRow("dot slash.tar", "tar -cf", true)]
    [DataRow("it's.tar.gz", "tar -czf")]
    public void TarMembers_AreHashedLikeTheirFiles(string archive, string command, bool isDotSlash = false)
    {
        var names = isDotSlash ? "." : $"{A} {B}";
        Shell($"cd {Remote} && echo x > \"$(printf 'sp ace')\" && {command} \"../adbx-validation {archive}\" {names} && mv \"../adbx-validation {archive}\" .");
        var path = $"{Remote}/adbx-validation {archive}";

        foreach (var mode in new[] { ValidationHashMode.Crc32, ValidationHashMode.Md5 }.Where(mode => ShellCommands.SupportsHashMode(_device!.Serial, mode)))
        {
            var hashes = FileHashes.Get(_device!.Serial, [$"{Remote}/{A}", $"{Remote}/{B}", new(A, path), new(B, path), new("gone", path)], mode, CancellationToken.None)!;

            Assert.AreEqual(FileHashState.Hashed, hashes[$"{Remote}/{A}"].State);
            Assert.AreEqual(hashes[$"{Remote}/{A}"], hashes[new(A, path)], $"{mode}");
            Assert.AreEqual(hashes[$"{Remote}/{B}"], hashes[new(B, path)], $"{mode}");
            Assert.AreEqual(FileHash.Missing, hashes[new("gone", path)]);
        }
    }

    /// <summary>A file spoiled on the target is sent again, once, and then passes.</summary>
    [TestMethod]
    [DataRow(1, true)]
    [DataRow(0, false)]
    public async Task FileThatDiffers_IsSentAgain(int retries, bool isPassed)
    {
        var spoiled = false;
        SyncTransfer transfer = new(SyncDirection.Pull, Device(), Folder(Remote, A, B), _local)
        {
            Validates = true,
            AutoRetries = retries,
            OnValidating = isStarting =>
            {
                if (!isStarting || spoiled)
                    return;

                spoiled = true;
                File.WriteAllText(Path.Combine(_local, A), "spoiled");
            },
        };

        var result = await transfer.RunAsync(CancellationToken.None);

        Assert.IsTrue(spoiled);
        Assert.AreEqual(isPassed, result.Validation!.IsPassed, result.Validation.Message());
        Assert.AreEqual(2, result.Completed);
        Assert.AreEqual(0, result.Failed);
        Assert.AreEqual(isPassed ? "one" : "spoiled", File.ReadAllText(Path.Combine(_local, A)).Trim());
    }

    private static void Validate(FileOperation op)
    {
        op.Validate().ContinueWith(_ => { });
        PumpUntil(() => op.StatusInfo is not CompletedSyncProgressViewModel);
        PumpUntil(() => !op.IsValidating);
    }

    private static string? Error(FileOperation op) => (op.StatusInfo as FailedOpProgressViewModel)?.Error ?? (op.StatusInfo as CompletedShellProgressViewModel)?.Message;

    private static SyncFile Folder(string path, params string[] names)
    {
        SyncFile folder = new(path, FileType.Folder);
        folder.Children.AddRange(names.Select(name => new SyncFile($"{path}/{name}") { Size = 4 }));

        return folder;
    }

    private SyncFile LocalFolder()
    {
        SyncFile folder = new(_local, FileType.Folder) { PathType = FilePathType.Windows };
        foreach (var name in new[] { A, B })
        {
            var path = Path.Combine(_local, name);
            File.WriteAllText(path, name);
            folder.Children.Add(new(path) { PathType = FilePathType.Windows, Size = new FileInfo(path).Length });
        }

        return folder;
    }

    private static LogicalDeviceViewModel Device()
    {
        var device = _device!;

        return new(LogicalDevice.From(new DeviceSnapshot(device.Serial, device.Model, DeviceStatus.Ok, DeviceType.Local, RootStatus.Unchecked, "", device)));
    }

    private static FileSyncOperation Pull(SyncFile source, string target, bool validates = false)
    {
        var type = source.IsDirectory ? FileType.Folder : FileType.File;
        var op = FileSyncOperation.PullFile(source, new SyncFile(target, type) { PathType = FilePathType.Windows }, Device(), Dispatcher.CurrentDispatcher);
        Run(op, validates);
        Assert.AreEqual(FileOperationBase.OperationStatus.Completed, op.Status, Error(op));

        return op;
    }

    /// <summary>As between two devices, with the one connected as both.</summary>
    private static FileTransferOperation Move(SyncFile source, string target, bool validates = true)
    {
        FileTransferOperation op = new(source, new SyncFile(target, FileType.Folder), Device(), Device(), true, Dispatcher.CurrentDispatcher)
        {
            SourceFiles = FolderTrees.FilePaths(source).ToHashSet(),
        };
        Run(op, validates);

        return op;
    }

    /// <summary>Runs the operation as the queue does, until its result shows.</summary>
    private static void Run(FileOperation op, bool validates)
    {
        op.ValidatesWhenDone = validates;
        op.Start();
        PumpUntil(() => op.StatusInfo is CompletedSyncProgressViewModel or CompletedShellProgressViewModel or FailedOpProgressViewModel or CanceledOpProgressViewModel);

        // What it queued after that
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Thread.Sleep(100);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }

    private static void PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(11);
        while (!condition())
        {
            Assert.IsTrue(DateTime.UtcNow < deadline, "Timed out");
            DispatcherFrame frame = new();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(20);
        }
    }

    /// <summary>On a thread with a dispatcher, where the validation's own continuations run.</summary>
    private static void RunSta(Action action)
    {
        Exception? error = null;
        Thread thread = new(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                action();
            }
            catch (Exception e)
            {
                error = e;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null)
            throw new AssertFailedException(error.Message, error);
    }

    private static string Shell(string command)
    {
        ConsoleOutputReceiver receiver = new();
        new AdbClient().ExecuteRemoteCommand(command, _device!, receiver, Encoding.UTF8);

        return receiver.ToString();
    }
}

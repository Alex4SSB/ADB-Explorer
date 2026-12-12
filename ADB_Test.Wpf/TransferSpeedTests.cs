using ADB_Explorer.Models;
using ADB_Explorer.Services;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ADB_Test;

/// <summary>
/// Live push/pull throughput benchmarks against a single connected device.
/// Default payload files are at least <see cref="MinBytesPerFile"/> (4 MiB) each;
/// the 50k × 80 KiB scenario is an explicit small-file exception.
/// Run push: dotnet test --filter Push_ParallelTransferSpeed_Sweep
/// Run pull: dotnet test --filter Pull_ParallelTransferSpeed_Sweep
/// Run 50k pull: dotnet test --filter Pull_ParallelTransferSpeed_50k
/// </summary>
[TestClass]
[DoNotParallelize]
public class TransferSpeedTests
{
    private const long TotalBytes = 1024L * 1024 * 1024;
    private const long MinBytesPerFile = 4L * 1024 * 1024;
    private const long EightyKiB = 80L * 1024;
    private static readonly string DeviceRoot = $"{AdbExplorerConst.TEMP_PATH}/{TestNames.Pseudo("adb-explorer-speed-test")}";
    private const int WriteBufferSize = 1024 * 1024;
    private const string SyncV2Feature = "sendrecv_v2";

    /// <summary>
    /// 1 GiB total; counts kept so each file is at least 4 MiB (max 256 files).
    /// </summary>
    private static readonly int[] OneGiBFileCounts = [1, 10, 100, 256];

    /// <summary>
    /// Fixed 4 MiB files — closer to camera JPEGs / issue #331 small-file pulls.
    /// </summary>
    private static readonly int[] Fixed4MiBFileCounts = [100, 1000];

    private static readonly int[] ParallelismDegrees = [-1, 16, 8, 4, 1];

    private static readonly BenchmarkScenario Scenario50k80KiB =
        new(50_000, FixedBytesPerFile: EightyKiB, AllowBelowMinFileSize: true);

    private static readonly BenchmarkScenario[] OneGiBSweep =
        [.. OneGiBFileCounts.Select(c => new BenchmarkScenario(c, TotalBytes: TotalBytes))];

    private static readonly BenchmarkScenario[] Fixed4MiBSweep =
        [.. Fixed4MiBFileCounts.Select(c => new BenchmarkScenario(c, FixedBytesPerFile: MinBytesPerFile))];

    private static string? _deviceId;
    private static DeviceData? _deviceData;

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static void ClassInitialize(TestContext _)
    {
        // The app's exit hook would kill the adb server when the test host exits, dropping Wi-Fi transports with it
        Data.Settings = new AppSettings { KillAdbOnExit = false };

        _deviceId = ResolveSingleDeviceId();
        if (_deviceId is null)
            return;

        _deviceData = new AdbClient().GetDevices()
            .FirstOrDefault(d => d.Serial == _deviceId && d.State == DeviceState.Online);
    }

    [TestMethod]
    [Timeout(3_600_000)]
    public void Push_ParallelTransferSpeed_Sweep()
        => RunBenchmarks(
            TransferDirection.Push,
            [.. OneGiBSweep, .. Fixed4MiBSweep],
            "push: 1 GiB (≥4 MiB/file) + fixed 4 MiB × {100,1000}",
            maxDegreeOfParallelism: -1);

    [TestMethod]
    [Timeout(3_600_000)]
    public void Pull_ParallelTransferSpeed_Sweep()
        => RunBenchmarks(
            TransferDirection.Pull,
            [.. OneGiBSweep, .. Fixed4MiBSweep],
            "pull: 1 GiB (≥4 MiB/file) + fixed 4 MiB × {100,1000}",
            maxDegreeOfParallelism: -1);

    [TestMethod]
    [Timeout(3_600_000)]
    public void Pull_ParallelTransferSpeed_50k()
        => RunBenchmarks(
            TransferDirection.Pull,
            [Scenario50k80KiB],
            "pull: 50k × 80 KiB",
            maxDegreeOfParallelism: -1);

    [TestMethod]
    [Timeout(3_600_000)]
    public void Push_ParallelTransferSpeed_50k()
        => RunBenchmarks(
            TransferDirection.Push,
            [Scenario50k80KiB],
            "push: 50k × 80 KiB",
            maxDegreeOfParallelism: -1);

    [TestMethod]
    [Timeout(3_600_000)]
    public void Pull_ParallelismDegree_Sweep()
    {
        // Issue #331 shape: many ~4 MiB files; vary MaxDegreeOfParallelism.
        var scenarios = ParallelismDegrees
            .Select(dop => new BenchmarkScenario(1000, FixedBytesPerFile: MinBytesPerFile, MaxDegreeOfParallelism: dop))
            .ToArray();

        RunBenchmarks(
            TransferDirection.Pull,
            scenarios,
            "pull: 1000 × 4 MiB, MaxDegreeOfParallelism sweep",
            maxDegreeOfParallelism: null);
    }

    /// <summary>
    /// Isolates post-SyncService culprits for issue #331: progress-callback path
    /// (global mutex + O(n) aggregate like <c>FileSyncOperation</c>) vs classic
    /// <c>adb pull</c> (0.9-style, server-mediated, serial).
    /// Seeds once, then re-pulls the same remote payload under each mode.
    /// </summary>
    [TestMethod]
    [Timeout(3_600_000)]
    public void Pull_CulpritIsolation_ProgressAndAdbCli()
    {
        if (_deviceId is null || _deviceData is null)
        {
            Assert.Inconclusive("Exactly one adb device in 'device' state is required.");
            return;
        }

        const int fileCount = 1000;
        var useSyncV2 = DeviceSupportsSyncV2(_deviceData);
        var scenario = new BenchmarkScenario(fileCount, FixedBytesPerFile: MinBytesPerFile);
        var fileSizes = scenario.ResolveFileSizes();
        var totalBytes = fileSizes.Sum();

        var runId = Guid.NewGuid().ToString("N");
        var localDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", runId);
        var remoteDir = $"{DeviceRoot}/{runId}";

        Directory.CreateDirectory(localDir);

        try
        {
            Log("");
            Log("=== Culprit isolation: pull progress path + classic adb ===");
            Log($"Device: {_deviceId}");
            Log($"Sync v2: {useSyncV2}");
            Log($"Payload: {fileCount} × {MinBytesPerFile / (1024 * 1024)} MiB ({totalBytes / (1024.0 * 1024):F0} MiB)");
            Log("Seed once, then timed pull under each mode (DOP=∞ unless noted).");
            Log("");

            Log($"Creating payload under {localDir} ...");
            CreatePayload(localDir, fileCount, fileSizes);
            EnsureDeviceDir(_deviceId, remoteDir);

            var pushPairs = Enumerable.Range(0, fileCount)
                .Select(i => (
                    Local: Path.Combine(localDir, FileName(i)),
                    Remote: $"{remoteDir}/{FileName(i)}"))
                .ToList();

            Log("Seeding device (push, not timed) ...");
            var seed = TransferParallel(
                TransferDirection.Push,
                _deviceData,
                useSyncV2,
                pushPairs,
                fileCount,
                fileSizes[0],
                maxDegreeOfParallelism: -1,
                ProgressMode.None);

            Assert.AreEqual(0, seed.FilesFailed, $"Seed push failed: {string.Join("; ", seed.Errors.Take(3))}");
            CleanupLocal(localDir);

            Log("");
            Log($"{"Mode",-28}  {"Duration",10}  {"MB/s",8}  {"OK",6}  {"Fail",6}  {"Callbacks",10}");
            Log(new string('-', 78));

            var modes = new (string Label, ProgressMode Mode, bool ClassicAdb)[]
            {
                ("SyncService null progress", ProgressMode.None, false),
                ("+ mutex only", ProgressMode.MutexOnly, false),
                ("+ app-like aggregate O(n)", ProgressMode.AppLikeAggregate, false),
                ("classic adb pull (serial)", ProgressMode.None, true),
            };

            var results = new List<(string Label, ScenarioResult Result)>();

            foreach (var (label, mode, classicAdb) in modes)
            {
                var pullDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", $"{runId}-{SanitizeLabel(label)}");
                CleanupLocal(pullDir);
                Directory.CreateDirectory(pullDir);

                ScenarioResult result;
                if (classicAdb)
                {
                    Log($"Pulling via adb CLI → {pullDir} ...");
                    result = PullViaAdbCli(_deviceId, remoteDir, pullDir, fileCount, fileSizes[0], totalBytes);
                }
                else
                {
                    var pullPairs = Enumerable.Range(0, fileCount)
                        .Select(i => (
                            Local: Path.Combine(pullDir, FileName(i)),
                            Remote: $"{remoteDir}/{FileName(i)}"))
                        .ToList();

                    Log($"Pulling via SyncService ({label}) ...");
                    result = TransferParallel(
                        TransferDirection.Pull,
                        _deviceData,
                        useSyncV2,
                        pullPairs,
                        fileCount,
                        fileSizes[0],
                        maxDegreeOfParallelism: -1,
                        mode);
                }

                results.Add((label, result));
                Log($"{label,-28}  {result.Duration,10:mm\\:ss\\.ff}  {result.MegabytesPerSecond,8:F1}  {result.FilesSucceeded,6}  {result.FilesFailed,6}  {result.ProgressCallbacks,10}");

                if (result.FilesFailed > 0)
                    Log($"  Errors: {string.Join("; ", result.Errors.Take(3))}");

                CleanupLocal(pullDir);
            }

            Log("");
            Log("=== Summary ===");
            var baseline = results.First(r => r.Label.Contains("null progress")).Result;
            foreach (var (label, result) in results.Skip(1))
            {
                if (baseline.MegabytesPerSecond <= 0 || result.MegabytesPerSecond <= 0)
                    continue;

                var ratio = result.MegabytesPerSecond / baseline.MegabytesPerSecond;
                Log($"{label}: {result.MegabytesPerSecond:F1} MB/s ({ratio:P0} of baseline {baseline.MegabytesPerSecond:F1})");
            }

            Assert.IsTrue(results.Any(r => r.Result.FilesSucceeded > 0));
        }
        finally
        {
            CleanupLocal(localDir);
            CleanupDevice(_deviceId, remoteDir);
        }
    }

    /// <summary>
    /// Simulates Ctrl+A pull (one SyncService task per file, like N <c>FileSyncOperation</c>s)
    /// vs folder pull (one Parallel.ForEach over all files).
    /// </summary>
    [TestMethod]
    [Timeout(3_600_000)]
    public void Pull_CulpritIsolation_ManyOpsVsOneBatch()
    {
        if (_deviceId is null || _deviceData is null)
        {
            Assert.Inconclusive("Exactly one adb device in 'device' state is required.");
            return;
        }

        const int fileCount = 1000;
        var useSyncV2 = DeviceSupportsSyncV2(_deviceData);
        var fileSizes = Enumerable.Repeat(MinBytesPerFile, fileCount).ToArray();
        var totalBytes = fileSizes.Sum();

        var runId = Guid.NewGuid().ToString("N");
        var localDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", runId);
        var remoteDir = $"{DeviceRoot}/{runId}";

        Directory.CreateDirectory(localDir);

        try
        {
            Log("");
            Log("=== Culprit isolation: many ops (Ctrl+A) vs one batch (folder) ===");
            Log($"Device: {_deviceId}");
            Log($"Payload: {fileCount} × 4 MiB ({totalBytes / (1024.0 * 1024):F0} MiB)");
            Log("");

            CreatePayload(localDir, fileCount, fileSizes);
            EnsureDeviceDir(_deviceId, remoteDir);

            var pushPairs = Enumerable.Range(0, fileCount)
                .Select(i => (
                    Local: Path.Combine(localDir, FileName(i)),
                    Remote: $"{remoteDir}/{FileName(i)}"))
                .ToList();

            Log("Seeding device (push, not timed) ...");
            var seed = TransferParallel(
                TransferDirection.Push,
                _deviceData,
                useSyncV2,
                pushPairs,
                fileCount,
                fileSizes[0],
                maxDegreeOfParallelism: -1,
                ProgressMode.None);
            Assert.AreEqual(0, seed.FilesFailed);
            CleanupLocal(localDir);

            Log($"{"Mode",-36}  {"Duration",10}  {"MB/s",8}  {"OK",6}  {"Fail",6}");
            Log(new string('-', 72));

            // Folder-style: one Parallel.ForEach
            {
                var pullDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", $"{runId}-batch");
                CleanupLocal(pullDir);
                Directory.CreateDirectory(pullDir);
                var pullPairs = Enumerable.Range(0, fileCount)
                    .Select(i => (Path.Combine(pullDir, FileName(i)), $"{remoteDir}/{FileName(i)}"))
                    .ToList();

                Log("Pulling (one batch / folder-style) ...");
                var batch = TransferParallel(
                    TransferDirection.Pull, _deviceData, useSyncV2, pullPairs,
                    fileCount, fileSizes[0], -1, ProgressMode.None);
                Log($"{"one batch (folder pull)",-36}  {batch.Duration,10:mm\\:ss\\.ff}  {batch.MegabytesPerSecond,8:F1}  {batch.FilesSucceeded,6}  {batch.FilesFailed,6}");
                CleanupLocal(pullDir);
            }

            // Ctrl+A style: one Task per file (each like its own FileSyncOperation.Start)
            {
                var pullDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", $"{runId}-manyops");
                CleanupLocal(pullDir);
                Directory.CreateDirectory(pullDir);

                Log("Pulling (many ops / Ctrl+A-style) ...");
                var errors = new List<string>();
                var succeeded = 0;
                var failed = 0;
                long bytes = 0;
                var sw = Stopwatch.StartNew();

                var tasks = Enumerable.Range(0, fileCount).Select(i => Task.Run(() =>
                {
                    try
                    {
                        using var service = new SyncService(_deviceData);
                        var local = Path.Combine(pullDir, FileName(i));
                        var remote = $"{remoteDir}/{FileName(i)}";
                        using var stream = new FileStream(local, FileMode.Create, FileAccess.Write, FileShare.Read);
                        var canceled = false;
                        service.Pull(remote, stream, null, useSyncV2, in canceled);
                        Interlocked.Increment(ref succeeded);
                        Interlocked.Add(ref bytes, stream.Length);
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref failed);
                        lock (errors)
                        {
                            if (errors.Count < 20)
                                errors.Add(ex.Message);
                        }
                    }
                })).ToArray();

                Task.WaitAll(tasks);
                sw.Stop();

                var seconds = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
                Log($"{"many ops (Ctrl+A / N FileSyncOps)",-36}  {sw.Elapsed,10:mm\\:ss\\.ff}  {bytes / 1_000_000.0 / seconds,8:F1}  {succeeded,6}  {failed,6}");
                if (failed > 0)
                    Log($"  Errors: {string.Join("; ", errors.Take(3))}");

                CleanupLocal(pullDir);
                Assert.IsTrue(succeeded > 0);
            }
        }
        finally
        {
            CleanupLocal(localDir);
            CleanupDevice(_deviceId, remoteDir);
        }
    }

    /// <summary>
    /// Same progress-path isolation at 50k × 80 KiB — O(n) aggregate cost scales with file count.
    /// </summary>
    [TestMethod]
    [Timeout(3_600_000)]
    public void Pull_CulpritIsolation_Progress_50k()
    {
        if (_deviceId is null || _deviceData is null)
        {
            Assert.Inconclusive("Exactly one adb device in 'device' state is required.");
            return;
        }

        const int fileCount = 50_000;
        var useSyncV2 = DeviceSupportsSyncV2(_deviceData);
        var fileSizes = Scenario50k80KiB.ResolveFileSizes();
        var totalBytes = fileSizes.Sum();

        var runId = Guid.NewGuid().ToString("N");
        var localDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", runId);
        var remoteDir = $"{DeviceRoot}/{runId}";

        Directory.CreateDirectory(localDir);

        try
        {
            Log("");
            Log("=== Culprit isolation: progress path at 50k × 80 KiB ===");
            Log($"Device: {_deviceId}");
            Log($"Payload: {fileCount} × 80 KiB ({totalBytes / (1024.0 * 1024):F0} MiB)");
            Log("");

            CreatePayload(localDir, fileCount, fileSizes);
            EnsureDeviceDir(_deviceId, remoteDir);

            var pushPairs = Enumerable.Range(0, fileCount)
                .Select(i => (
                    Local: Path.Combine(localDir, FileName(i)),
                    Remote: $"{remoteDir}/{FileName(i)}"))
                .ToList();

            Log("Seeding device (push, not timed) ...");
            var seed = TransferParallel(
                TransferDirection.Push,
                _deviceData,
                useSyncV2,
                pushPairs,
                fileCount,
                fileSizes[0],
                maxDegreeOfParallelism: -1,
                ProgressMode.None);
            Assert.AreEqual(0, seed.FilesFailed, $"Seed failed: {string.Join("; ", seed.Errors.Take(3))}");
            CleanupLocal(localDir);

            Log($"{"Mode",-28}  {"Duration",10}  {"MB/s",8}  {"OK",6}  {"Fail",6}  {"Callbacks",10}");
            Log(new string('-', 78));

            ScenarioResult? baseline = null;
            foreach (var (label, mode) in new (string, ProgressMode)[]
                     {
                         ("SyncService null progress", ProgressMode.None),
                         ("+ app-like aggregate O(n)", ProgressMode.AppLikeAggregate),
                     })
            {
                var pullDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", $"{runId}-{SanitizeLabel(label)}");
                CleanupLocal(pullDir);
                Directory.CreateDirectory(pullDir);

                var pullPairs = Enumerable.Range(0, fileCount)
                    .Select(i => (
                        Local: Path.Combine(pullDir, FileName(i)),
                        Remote: $"{remoteDir}/{FileName(i)}"))
                    .ToList();

                Log($"Pulling ({label}) ...");
                var result = TransferParallel(
                    TransferDirection.Pull,
                    _deviceData,
                    useSyncV2,
                    pullPairs,
                    fileCount,
                    fileSizes[0],
                    maxDegreeOfParallelism: -1,
                    mode);

                baseline ??= result;
                var vsBase = baseline.MegabytesPerSecond > 0
                    ? $" ({result.MegabytesPerSecond / baseline.MegabytesPerSecond:P0} of baseline)"
                    : "";

                Log($"{label,-28}  {result.Duration,10:mm\\:ss\\.ff}  {result.MegabytesPerSecond,8:F1}  {result.FilesSucceeded,6}  {result.FilesFailed,6}  {result.ProgressCallbacks,10}{vsBase}");
                CleanupLocal(pullDir);

                Assert.AreEqual(0, result.FilesFailed, $"{label} had failures");
            }
        }
        finally
        {
            CleanupLocal(localDir);
            CleanupDevice(_deviceId, remoteDir);
        }
    }

    /// <summary>
    /// One phone over two transports at once (ADBX_SPEED_SERIALS="usb;wifi"):
    /// each transport's workers take files from a shared queue.
    /// </summary>
    [TestMethod]
    [Timeout(1_800_000)]
    public void DualTransport_PushPull()
    {
        var serials = (Environment.GetEnvironmentVariable("ADBX_SPEED_SERIALS") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries);

        var online = OnlineDevices(serials);
        var devices = serials.Select(s => online.FirstOrDefault(d => d.Serial == s)).ToList();
        if (devices.Count < 2 || devices.Any(d => d.Serial is null))
        {
            Assert.Inconclusive("Set ADBX_SPEED_SERIALS to two online transports, separated by ';'.");
            return;
        }

        var useSyncV2 = DeviceSupportsSyncV2(devices[0]);
        int[] workerCounts = [8, 16];

        Log("");
        Log("=== Dual transport (shared queue) ===");
        Log($"Transports: {devices.Count}, sync v2: {useSyncV2}");
        Log($"{"Dir",-5}  {"Files",6}  {"Per file",10}  {"Workers",8}  {"Duration",10}  {"MB/s",8}  {"Share per transport",-30}  {"Fail",5}");
        Log(new string('-', 96));

        foreach (var scenario in new[] { new BenchmarkScenario(100, TotalBytes: TotalBytes), new BenchmarkScenario(1000, FixedBytesPerFile: MinBytesPerFile) })
        {
            var fileSizes = scenario.ResolveFileSizes();
            var runId = Guid.NewGuid().ToString("N");
            var localDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", runId);
            var remoteDir = $"{DeviceRoot}/{runId}";

            Directory.CreateDirectory(localDir);

            try
            {
                CreatePayload(localDir, scenario.FileCount, fileSizes);
                EnsureDeviceDir(devices[0].Serial, remoteDir);

                var pairs = Enumerable.Range(0, scenario.FileCount)
                    .Select(i => (Local: Path.Combine(localDir, FileName(i)), Remote: $"{remoteDir}/{FileName(i)}"))
                    .ToList();

                foreach (var workers in workerCounts)
                {
                    var push = TransferDual(TransferDirection.Push, devices, useSyncV2, pairs, workers);
                    LogDual("push", scenario.FileCount, fileSizes[0], workers, push);
                }

                var pullDir = localDir + "-pull";
                Directory.CreateDirectory(pullDir);
                var pullPairs = pairs.Select(p => (Local: Path.Combine(pullDir, Path.GetFileName(p.Local)), p.Remote)).ToList();

                foreach (var workers in workerCounts)
                {
                    var pull = TransferDual(TransferDirection.Pull, devices, useSyncV2, pullPairs, workers);
                    LogDual("pull", scenario.FileCount, fileSizes[0], workers, pull);
                }

                CleanupLocal(pullDir);
            }
            finally
            {
                CleanupLocal(localDir);
                CleanupDevice(devices[0].Serial, remoteDir);
            }
        }
    }

    /// <summary>
    /// Per-lane model inputs for each transport in ADBX_SPEED_SERIALS: per-file latency and
    /// per-connection bandwidth (one worker), and the lane's cap (16 workers).
    /// </summary>
    [TestMethod]
    [Timeout(1_800_000)]
    public void Lane_Profile()
    {
        var serials = (Environment.GetEnvironmentVariable("ADBX_SPEED_SERIALS") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries);

        var online = OnlineDevices(serials);
        var devices = serials.Select(s => online.FirstOrDefault(d => d.Serial == s)).Where(d => d.Serial is not null).ToList();
        if (devices.Count == 0)
        {
            Assert.Inconclusive("Set ADBX_SPEED_SERIALS.");
            return;
        }

        var useSyncV2 = DeviceSupportsSyncV2(devices[0]);
        (string Label, int Files, long Size, int Workers)[] probes =
        [
            ("small x1", 300, 80 * 1024, 1),
            ("small x16", 3000, 80 * 1024, 16),
            ("large x1", 4, 64L << 20, 1),
            ("large x16", 64, 16L << 20, 16),
        ];

        Log("");
        Log($"{"Transport",-12}  {"Dir",-5}  {"Probe",-10}  {"ms/file",8}  {"MB/s",8}");

        foreach (var device in devices)
        {
            var name = device.Serial.Contains("._tcp") || device.Serial.Contains(':') ? "Wi-Fi" : "USB";
            foreach (var probe in probes)
            {
                var sizes = Enumerable.Repeat(probe.Size, probe.Files).ToArray();
                var runId = Guid.NewGuid().ToString("N");
                var localDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", runId);
                var remoteDir = $"{DeviceRoot}/{runId}";
                Directory.CreateDirectory(localDir);

                try
                {
                    CreatePayload(localDir, probe.Files, sizes);
                    EnsureDeviceDir(device.Serial, remoteDir);
                    var pairs = Enumerable.Range(0, probe.Files)
                        .Select(i => (Local: Path.Combine(localDir, FileName(i)), Remote: $"{remoteDir}/{FileName(i)}"))
                        .ToList();

                    var push = TransferDual(TransferDirection.Push, [device], useSyncV2, pairs, probe.Workers);
                    var pull = TransferDual(TransferDirection.Pull, [device], useSyncV2, pairs, probe.Workers);

                    foreach (var (dir, r) in new[] { ("push", push), ("pull", pull) })
                    {
                        var ms = r.Duration.TotalMilliseconds * probe.Workers / probe.Files;
                        Log($"{name,-12}  {dir,-5}  {probe.Label,-10}  {ms,8:F2}  {r.Bytes / 1_000_000.0 / r.Duration.TotalSeconds,8:F1}  fail {r.Failed}");
                    }
                }
                finally
                {
                    CleanupLocal(localDir);
                    CleanupDevice(device.Serial, remoteDir);
                }
            }
        }
    }

    /// <summary>
    /// The app's own lane scheduler (<see cref="SyncLanes"/>) over ADBX_SPEED_SERIALS="usb;wifi", in shared storage so MTP can reach it:
    /// adb-USB alone, adb-USB + Wi-Fi as planned without MTP, and the full plan (<see cref="LanePlanner"/>) with MTP when it's available.
    /// </summary>
    [TestMethod]
    [Timeout(900_000)]
    public void Scheduler_PlanVsUsb()
    {
        var serials = (Environment.GetEnvironmentVariable("ADBX_SPEED_SERIALS") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries);

        var online = OnlineDevices(serials);
        var devices = serials.Select(s => online.FirstOrDefault(d => d.Serial == s)).ToList();
        // Wi-Fi is optional: without it, the plan picks between adb-USB and MTP alone
        if (devices.Count == 0 || devices[0]?.Serial is null)
        {
            Assert.Inconclusive("Set ADBX_SPEED_SERIALS to the USB transport, then optionally the Wi-Fi one, separated by ';'.");
            return;
        }

        AdbService.VerifyAdbVersion(AdbExplorerConst.ADB_PROCESS);
        var usbData = devices[0]!;
        var wifiData = devices.ElementAtOrDefault(1);
        var useSyncV2 = DeviceSupportsSyncV2(usbData);
        var (txMbps, rxMbps) = ReadWifiLinkSpeeds(usbData.Serial);
        var usbVersion = Environment.GetEnvironmentVariable("ADBX_SPEED_USB") ?? "3.0";
        const int workers = 32;

        using var mtp = MtpDevice.FindPnpId(usbData.Serial) is { } pnpId ? MtpDevice.Open(pnpId) : null;
        var mtpState = mtp?.State() ?? MtpState.None;
        var root = $"/sdcard/Download/{TestNames.Pseudo("adbx-lane-test")}";

        // Half-size shapes for slow links (ADBX_SPEED_SMALL=1), so a USB 2 run fits the timeout
        var small = Environment.GetEnvironmentVariable("ADBX_SPEED_SMALL") == "1";
        (string Label, long[] Sizes)[] smallScenarios =
        [
            ("1 x 512 MiB", [512L << 20]),
            ("2 x 256 MiB", [256L << 20, 256L << 20]),
            ("10 x 50 MiB", [.. Enumerable.Repeat(50L << 20, 10)]),
            ("200 x 4 MiB", [.. Enumerable.Repeat(4L << 20, 200)]),
            ("512M + 20x4M", [512L << 20, .. Enumerable.Repeat(4L << 20, 20)]),
            ("512M + 150x4M", [512L << 20, .. Enumerable.Repeat(4L << 20, 150)]),
            ("1000 x 80 KiB", [.. Enumerable.Repeat(80L << 10, 1000)]),
        ];

        (string Label, long[] Sizes)[] scenarios = small ? smallScenarios :
        [
            ("1 x 1 GiB", [1L << 30]),
            ("2 x 512 MiB", [512L << 20, 512L << 20]),
            ("10 x 100 MiB", [.. Enumerable.Repeat(100L << 20, 10)]),
            ("500 x 4 MiB", [.. Enumerable.Repeat(4L << 20, 500)]),
            ("1 GiB + 20x4M", [1L << 30, .. Enumerable.Repeat(4L << 20, 20)]),
            ("1 GiB + 300x4M", [1L << 30, .. Enumerable.Repeat(4L << 20, 300)]),
            ("2000 x 80 KiB", [.. Enumerable.Repeat(80L << 10, 2000)]),
        ];

        // MTP hides storage while the phone is locked, so the screen stays on (over USB) for the run
        var stayOn = RunAdb(["-s", usbData.Serial, "shell", "settings", "get", "global", "stay_on_while_plugged_in"]).Stdout.Trim();
        RunAdb(["-s", usbData.Serial, "shell", "svc", "power", "stayon", "usb"]);
        RunAdb(["-s", usbData.Serial, "shell", "input", "keyevent", "KEYCODE_WAKEUP"]);

        try
        {
            RunSchedulerScenarios(usbData, wifiData, mtp, mtpState, root, scenarios, useSyncV2, txMbps, rxMbps, usbVersion, workers);
        }
        finally
        {
            RunAdb(["-s", usbData.Serial, "shell", "settings", "put", "global", "stay_on_while_plugged_in", string.IsNullOrEmpty(stayOn) ? "0" : stayOn]);
            CleanupDevice(usbData.Serial, root);
        }
    }

    private void RunSchedulerScenarios(
        DeviceData usbData,
        DeviceData? wifiData,
        MtpDevice? mtp,
        MtpState mtpState,
        string root,
        (string Label, long[] Sizes)[] scenarios,
        bool useSyncV2,
        int? txMbps,
        int? rxMbps,
        string usbVersion,
        int workers)
    {
        Log("");
        Log($"=== App scheduler (USB {usbVersion}, Wi-Fi Tx {txMbps} / Rx {rxMbps} Mbps, MTP {mtpState}, {workers} workers) ===");
        Log($"{"Scenario",-15}  {"Dir",-4}  {"Plan",-12}  {"Gain est",8}  {"USB",7}  {"USB+WiFi",8}  {"Plan",7}  {"MTP/WiFi share",15}  {"Fail",4}");
        Log(new string('-', 98));

        foreach (var (label, sizes) in scenarios)
        {
            wifiData = EnsureWifi(usbData.Serial, wifiData);

            var runId = Guid.NewGuid().ToString("N");
            var localDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", runId);
            var pullDir = localDir + "-pull";
            var remoteDir = $"{root}/{runId}";
            Directory.CreateDirectory(localDir);
            Directory.CreateDirectory(pullDir);

            try
            {
                CreatePayload(localDir, sizes.Length, sizes);
                EnsureDeviceDir(usbData.Serial, remoteDir);

                foreach (var direction in new[] { TransferDirection.Push, TransferDirection.Pull })
                {
                    var push = direction is TransferDirection.Push;
                    var usbProfile = LaneProfile.Usb(usbVersion);
                    LaneProfile? wifiProfile = null;
                    if (wifiData?.Serial is not null)
                        wifiProfile = LaneProfile.Wifi(push ? rxMbps : txMbps);
                    var withoutMtp = LanePlanner.Choose(sizes, usbProfile, wifiProfile, null, workers, push);

                    // Live, as the phone may have locked since
                    LaneProfile? mtpProfile = null;
                    if (mtp?.State() is MtpState.Ready)
                        mtpProfile = LaneProfile.Mtp(push, usbProfile);

                    var plan = LanePlanner.Choose(sizes, usbProfile, wifiProfile, mtpProfile, workers, push);

                    var items = Enumerable.Range(0, sizes.Length).Select(i =>
                    {
                        var local = Path.Combine(push ? localDir : pullDir, FileName(i));

                        return (Item: new SyncFile(local, false, sizes[i], null, null), Remote: $"{remoteDir}/{FileName(i)}");
                    }).ToList();

                    SchedulerRun RunWith(bool wifi, int mtpFiles)
                    {
                        List<SyncLane> lanes = wifi
                            ? [new(usbData, false, usbProfile, "USB"), new(wifiData!, true, wifiProfile!, "Wi-Fi")]
                            : [new(usbData, true, usbProfile, "USB")];

                        return RunScheduler(direction, lanes, items, useSyncV2, workers, mtpFiles, mtp);
                    }

                    // Push runs also seed the device for the pulls
                    var alone = RunWith(false, 0);
                    var adbPlan = withoutMtp.UseWifi ? RunWith(true, 0) : alone;
                    var full = plan == withoutMtp ? adbPlan : RunWith(plan.UseWifi, plan.MtpFiles);

                    List<string> used = ["USB"];
                    if (plan.MtpFiles > 0)
                        used.Insert(0, $"MTP{plan.MtpFiles}");

                    if (plan.UseWifi)
                        used.Add("WiFi");

                    var lanesUsed = string.Join("+", used);
                    var share = full.Bytes > 0 ? $"{full.MtpBytes * 100.0 / full.Bytes:F0}% / {full.WifiBytes * 100.0 / full.Bytes:F0}%" : "";
                    Log($"{label,-15}  {direction.ToString().ToLowerInvariant(),-4}  {lanesUsed,-12}  {plan.Gain,8:P0}  {alone.MBps,7:F1}  {adbPlan.MBps,8:F1}  {full.MBps,7:F1}  {share,15}  {alone.Failed + adbPlan.Failed + full.Failed,4}");

                    foreach (var error in alone.Errors.Concat(adbPlan.Errors).Concat(full.Errors).Distinct().Take(3))
                        Log($"  {error}");
                }
            }
            finally
            {
                CleanupLocal(localDir);
                CleanupLocal(pullDir);
                CleanupDevice(usbData.Serial, remoteDir);
            }
        }
    }

    /// <summary>The Wi-Fi transport, brought back as the app does (by the IP and port read over USB) if it dropped; null if it can't be.</summary>
    private DeviceData? EnsureWifi(string usbSerial, DeviceData? wifi)
    {
        if (wifi is null)
            return null;

        if (new AdbClient().GetDevices().Any(d => d.Serial == wifi.Serial && d.State == DeviceState.Online))
            return wifi;

        if (AdbService.GetWirelessDebuggingAddress(usbSerial) is var (ip, port))
        {
            try
            {
                AdbService.ConnectNetworkDevice($"{ip}:{port}", default);
            }
            catch (Exception)
            {
                // Reported below
            }

            var back = new AdbClient().GetDevices().FirstOrDefault(d => d.Serial == $"{ip}:{port}" && d.State == DeviceState.Online);
            if (back?.Serial is not null)
            {
                Log("  (Wi-Fi had dropped; reconnected by IP and port)");
                return back;
            }
        }

        Log("  (Wi-Fi dropped and couldn't be brought back; continuing without it)");
        return null;
    }

    /// <summary>
    /// Why pushes into shared storage slowed down with Wi-Fi added: the same files pushed with different lanes and worker counts,
    /// into shared storage (FUSE on Android 11+) and into /data/local/tmp. ADBX_SPEED_SERIALS="usb;wifi".
    /// </summary>
    [TestMethod]
    [Timeout(900_000)]
    public void Push_SharedStorage_Concurrency()
    {
        var serials = (Environment.GetEnvironmentVariable("ADBX_SPEED_SERIALS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        var online = OnlineDevices(serials);
        var devices = serials.Select(s => online.FirstOrDefault(d => d.Serial == s)).ToList();
        if (devices.Count != 2 || devices.Any(d => d?.Serial is null))
        {
            Assert.Inconclusive("Set ADBX_SPEED_SERIALS to the USB and Wi-Fi transports.");
            return;
        }

        var (usbData, wifiData) = (devices[0]!, devices[1]!);
        var useSyncV2 = DeviceSupportsSyncV2(usbData);
        var usbVersion = Environment.GetEnvironmentVariable("ADBX_SPEED_USB") ?? "2.0";
        var (_, rxMbps) = ReadWifiLinkSpeeds(usbData.Serial);
        var usbProfile = LaneProfile.Usb(usbVersion);
        var wifiProfile = LaneProfile.Wifi(rxMbps);
        var count = int.TryParse(Environment.GetEnvironmentVariable("ADBX_SPEED_FILES"), out var n) ? n : 200;
        var sizes = Enumerable.Repeat(4L << 20, count).ToArray();

        (string Lanes, int Workers)[] variants = [("USB", 32), ("USB", 8), ("WiFi", 32), ("WiFi", 8), ("USB+WiFi", 32), ("USB+WiFi", 8), ("USB+WiFi", 4)];
        string[] roots = [$"/sdcard/Download/{TestNames.Pseudo("adbx-conc-test")}", $"{DeviceRoot}-conc"];

        var localDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(localDir);
        CreatePayload(localDir, count, sizes);

        Log("");
        Log($"=== Push concurrency: {count} x 4 MiB, USB {usbVersion}, Wi-Fi Rx {rxMbps} Mbps ===");
        Log($"{"Target",-8}  {"Lanes",-9}  {"Workers",7}  {"MB/s",7}  {"Wi-Fi share",11}  {"Fail",4}");

        try
        {
            foreach (var root in roots)
            {
                var target = root.StartsWith("/sdcard") ? "shared" : "tmp";
                foreach (var (lanesName, workers) in variants)
                {
                    var remoteDir = $"{root}/{Guid.NewGuid():N}";
                    EnsureDeviceDir(usbData.Serial, remoteDir);

                    var items = Enumerable.Range(0, count)
                        .Select(i => (Item: new SyncFile(Path.Combine(localDir, FileName(i)), false, sizes[i], null, null), Remote: $"{remoteDir}/{FileName(i)}"))
                        .ToList();

                    List<SyncLane> lanes = lanesName switch
                    {
                        "USB" => [new(usbData, true, usbProfile, "USB")],
                        "WiFi" => [new(wifiData, true, wifiProfile, "Wi-Fi")],
                        _ => [new(usbData, false, usbProfile, "USB"), new(wifiData, true, wifiProfile, "Wi-Fi")],
                    };

                    var run = RunScheduler(TransferDirection.Push, lanes, items, useSyncV2, workers);
                    var share = run.Bytes > 0 ? run.WifiBytes * 100.0 / run.Bytes : 0;
                    Log($"{target,-8}  {lanesName,-9}  {workers,7}  {run.MBps,7:F1}  {share,10:F0}%  {run.Failed,4}");

                    CleanupDevice(usbData.Serial, remoteDir);
                }

                CleanupDevice(usbData.Serial, root);
            }
        }
        finally
        {
            CleanupLocal(localDir);
        }
    }

    private sealed record SchedulerRun(double MBps, long Bytes, long WifiBytes, long MtpBytes, int Failed, List<string> Errors);

    private static SchedulerRun RunScheduler(
        TransferDirection direction,
        List<SyncLane> lanes,
        List<(SyncFile Item, string Remote)> items,
        bool useSyncV2,
        int workers,
        int mtpFiles = 0,
        MtpDevice? mtp = null)
    {
        var remotes = items.ToDictionary(i => i.Item, i => i.Remote);
        var queue = new SyncLaneQueue(items.Select(i => i.Item));
        var fileMode = UnixFileStatus.AllPermissions | UnixFileStatus.Regular;
        var errors = new ConcurrentBag<string>();
        var failed = 0;
        long bytes = 0;
        long wifiBytes = 0;
        long mtpBytes = 0;

        // As the app's MTP turn: one file at a time on the USB lane's link, false hands it back to adb
        MtpTurn? turn = null;
        if (mtpFiles > 0 && mtp is not null)
        {
            var usbLane = lanes[0];
            turn = new(mtpFiles, usbLane, item =>
            {
                var claimed = item.Size ?? 0;
                long reported = 0;

                void Progress(long now)
                {
                    usbLane.Done(now - reported);
                    reported = now;
                }

                try
                {
                    var canceled = false;
                    if (direction is TransferDirection.Push)
                    {
                        using var stream = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                        mtp.Push(stream, remotes[item], claimed, Progress, in canceled);
                    }
                    else
                    {
                        using var stream = new FileStream(item.FullPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                        mtp.Pull(remotes[item], stream, Progress, in canceled);
                    }

                    usbLane.Claim(reported - claimed);
                    Interlocked.Add(ref bytes, claimed);
                    Interlocked.Add(ref mtpBytes, claimed);

                    return true;
                }
                catch (Exception ex)
                {
                    usbLane.Done(-reported);
                    if (errors.Count < 5)
                        errors.Add($"MTP (back to adb): {ex.Message}");

                    return false;
                }
            });
        }

        var sw = Stopwatch.StartNew();

        SyncLanes.Run(lanes, queue, workers, () => false, (item, lane, _) =>
        {
            var claimed = item.Size ?? 0;
            long reported = 0;

            void Progress(SyncProgressChangedEventArgs e)
            {
                var now = (long)e.ReceivedBytesSize;
                lane.Done(now - reported);
                reported = now;
            }

            try
            {
                using var service = new SyncService(lane.DeviceData);
                var canceled = false;

                if (direction is TransferDirection.Push)
                {
                    using var stream = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    service.Push(stream, remotes[item], fileMode, DateTime.Now, Progress, useSyncV2, in canceled);
                }
                else
                {
                    using var stream = new FileStream(item.FullPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                    service.Pull(remotes[item], stream, Progress, useSyncV2, in canceled);
                }

                Interlocked.Add(ref bytes, claimed);
                if (lane.Name == "Wi-Fi")
                    Interlocked.Add(ref wifiBytes, claimed);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failed);
                if (errors.Count < 5)
                    errors.Add($"{lane.Name ?? "USB"}: {ex.Message}");
            }
            finally
            {
                // Settles the claim, as the app does
                lane.Done(claimed - reported);
            }
        }, turn).GetAwaiter().GetResult();

        sw.Stop();

        return new(bytes / 1_000_000.0 / Math.Max(sw.Elapsed.TotalSeconds, 0.001), bytes, wifiBytes, mtpBytes, failed, [.. errors]);
    }

    private static (int? Tx, int? Rx) ReadWifiLinkSpeeds(string serial)
    {
        var output = RunAdb(["-s", serial, "shell", "cmd", "wifi", "status"]).Stdout;
        int? tx = null, rx = null;

        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(output, @"(Tx |Rx )?Link speed: (\d+)Mbps"))
        {
            var value = int.Parse(m.Groups[2].Value);
            if (m.Groups[1].Value.StartsWith("Tx"))
                tx = value;
            else if (m.Groups[1].Value.StartsWith("Rx"))
                rx = value;
            else
                tx = rx ??= value;
        }

        return (tx, rx);
    }

    private void LogDual(string dir, int files, long perFile, int workers, DualResult r)
    {
        var shares = string.Join(" / ", r.BytesPerTransport.Select(b => $"{b * 100.0 / Math.Max(1, r.Bytes):F0}%"));
        Log($"{dir,-5}  {files,6}  {perFile,10}  {workers,8}  {r.Duration,10:mm\\:ss\\.ff}  {r.Bytes / 1_000_000.0 / Math.Max(r.Duration.TotalSeconds, 0.001),8:F1}  {shares,-30}  {r.Failed,5}");
        if (r.Errors.Count > 0)
            Log($"  Errors: {string.Join("; ", r.Errors.Take(3))}");
    }

    private static DualResult TransferDual(
        TransferDirection direction,
        List<DeviceData> devices,
        bool useSyncV2,
        List<(string Local, string Remote)> files,
        int workersPerTransport)
    {
        var queue = new ConcurrentQueue<(string Local, string Remote)>(files);
        var perTransport = new long[devices.Count];
        var errors = new ConcurrentBag<string>();
        var failed = 0;
        var fileMode = UnixFileStatus.AllPermissions | UnixFileStatus.Regular;
        var sw = Stopwatch.StartNew();

        var tasks = devices.SelectMany((device, t) => Enumerable.Range(0, workersPerTransport).Select(_ => Task.Factory.StartNew(() =>
        {
            while (queue.TryDequeue(out var file))
            {
                try
                {
                    using var service = new SyncService(device);
                    var canceled = false;
                    if (direction is TransferDirection.Push)
                    {
                        using var stream = new FileStream(file.Local, FileMode.Open, FileAccess.Read, FileShare.Read);
                        service.Push(stream, file.Remote, fileMode, DateTime.Now, null, useSyncV2, in canceled);
                        Interlocked.Add(ref perTransport[t], stream.Length);
                    }
                    else
                    {
                        using var stream = new FileStream(file.Local, FileMode.Create, FileAccess.Write, FileShare.Read);
                        service.Pull(file.Remote, stream, null, useSyncV2, in canceled);
                        Interlocked.Add(ref perTransport[t], stream.Length);
                    }
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref failed);
                    if (errors.Count < 20)
                        errors.Add($"{Path.GetFileName(file.Local)}: {ex.Message}");
                }
            }
        }, TaskCreationOptions.LongRunning))).ToArray();

        Task.WaitAll(tasks);
        sw.Stop();

        return new DualResult(sw.Elapsed, perTransport.Sum(), perTransport, failed, [.. errors]);
    }

    private sealed record DualResult(TimeSpan Duration, long Bytes, long[] BytesPerTransport, int Failed, List<string> Errors);

    private void RunBenchmarks(
        TransferDirection direction,
        BenchmarkScenario[] scenarios,
        string suiteLabel,
        int? maxDegreeOfParallelism)
    {
        if (_deviceId is null || _deviceData is null)
        {
            Assert.Inconclusive("Exactly one adb device in 'device' state is required.");
            return;
        }

        var useSyncV2 = DeviceSupportsSyncV2(_deviceData);

        Log("");
        Log($"=== ADB Explorer parallel {direction.ToString().ToLowerInvariant()} speed test ===");
        Log($"Suite: {suiteLabel}");
        Log($"Device: {_deviceId}");
        Log($"Sync v2: {useSyncV2}");
        Log($"Min file size: {MinBytesPerFile / (1024 * 1024)} MiB");
        Log("");
        Log($"{"Files",8}  {"Per file",10}  {"Total",10}  {"DOP",5}  {"Duration",10}  {"MB/s",8}  {"OK",6}  {"Fail",6}");
        Log(new string('-', 80));

        var results = new List<ScenarioResult>();

        foreach (var scenario in scenarios)
        {
            var dop = scenario.MaxDegreeOfParallelism ?? maxDegreeOfParallelism ?? -1;
            var result = RunScenario(_deviceId, _deviceData, scenario, direction, useSyncV2, dop, Log);
            results.Add(result);

            Log($"{result.FileCount,8}  {result.BytesPerFile,10}  {result.BytesTransferred,10}  {FormatDop(result.MaxDegreeOfParallelism),5}  {result.Duration,10:mm\\:ss\\.ff}  {result.MegabytesPerSecond,8:F1}  {result.FilesSucceeded,6}  {result.FilesFailed,6}");

            if (result.FilesFailed > 0)
                Log($"  Errors: {string.Join("; ", result.Errors.Take(3))}");
        }

        Log("");
        Log("=== Summary ===");
        var best = results.Where(r => r.FilesFailed == 0).MaxBy(r => r.MegabytesPerSecond);
        if (best is not null)
            Log($"Peak throughput: {best.MegabytesPerSecond:F1} MB/s at {best.FileCount} files (DOP={FormatDop(best.MaxDegreeOfParallelism)})");

        var firstChoke = FindFirstChokePoint(results);
        if (firstChoke is not null)
            Log($"First choke signal: {firstChoke.FileCount} files / DOP={FormatDop(firstChoke.MaxDegreeOfParallelism)} (throughput drop or failures vs prior scenario)");
        else
            Log("No clear choke point detected in this sweep.");

        Assert.IsTrue(results.Any(r => r.FilesSucceeded > 0), "No files transferred successfully.");
    }

    private static ScenarioResult RunScenario(
        string deviceId,
        DeviceData deviceData,
        BenchmarkScenario scenario,
        TransferDirection direction,
        bool useSyncV2,
        int maxDegreeOfParallelism,
        Action<string> log)
    {
        var fileCount = scenario.FileCount;
        var runId = Guid.NewGuid().ToString("N");
        var localDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", runId);
        var pullDir = Path.Combine(Path.GetTempPath(), "AdbExplorerSpeedTest", $"{runId}-pull");
        var remoteDir = $"{DeviceRoot}/{runId}";
        var fileSizes = scenario.ResolveFileSizes();
        var totalBytes = fileSizes.Sum();

        Directory.CreateDirectory(localDir);

        try
        {
            log($"Creating {fileCount} payload files ({totalBytes / (1024.0 * 1024):F0} MiB total) under {localDir} ...");
            var createSw = Stopwatch.StartNew();
            CreatePayload(localDir, fileCount, fileSizes);
            createSw.Stop();
            log($"  Payload ready in {createSw.Elapsed:mm\\:ss\\.ff}");

            EnsureDeviceDir(deviceId, remoteDir);

            var pushPairs = Enumerable.Range(0, fileCount)
                .Select(i => (
                    Local: Path.Combine(localDir, FileName(i)),
                    Remote: $"{remoteDir}/{FileName(i)}"))
                .ToList();

            if (direction is TransferDirection.Push)
            {
                log($"Pushing {fileCount} files to {remoteDir} (DOP={FormatDop(maxDegreeOfParallelism)}) ...");
                return TransferParallel(
                    TransferDirection.Push,
                    deviceData,
                    useSyncV2,
                    pushPairs,
                    fileCount,
                    fileSizes[0],
                    maxDegreeOfParallelism);
            }

            // Seed device for pull (not counted in pull throughput).
            log($"Seeding device (push {fileCount} files, not timed) ...");
            var seed = TransferParallel(
                TransferDirection.Push,
                deviceData,
                useSyncV2,
                pushPairs,
                fileCount,
                fileSizes[0],
                maxDegreeOfParallelism: -1,
                ProgressMode.None);

            if (seed.FilesFailed > 0)
            {
                log($"  Seed push had {seed.FilesFailed} failures — aborting pull scenario.");
                return new ScenarioResult(
                    fileCount,
                    fileSizes[0],
                    TimeSpan.Zero,
                    0,
                    0,
                    fileCount,
                    0,
                    maxDegreeOfParallelism,
                    seed.Errors);
            }

            CleanupLocal(localDir);
            Directory.CreateDirectory(pullDir);

            var pullPairs = Enumerable.Range(0, fileCount)
                .Select(i => (
                    Local: Path.Combine(pullDir, FileName(i)),
                    Remote: $"{remoteDir}/{FileName(i)}"))
                .ToList();

            log($"Pulling {fileCount} files to {pullDir} (DOP={FormatDop(maxDegreeOfParallelism)}) ...");
            return TransferParallel(
                TransferDirection.Pull,
                deviceData,
                useSyncV2,
                pullPairs,
                fileCount,
                fileSizes[0],
                maxDegreeOfParallelism,
                ProgressMode.None);
        }
        finally
        {
            CleanupLocal(localDir);
            CleanupLocal(pullDir);
            CleanupDevice(deviceId, remoteDir);
        }
    }

    private static ScenarioResult TransferParallel(
        TransferDirection direction,
        DeviceData deviceData,
        bool useSyncV2,
        List<(string Local, string Remote)> files,
        int fileCount,
        long nominalBytesPerFile,
        int maxDegreeOfParallelism,
        ProgressMode progressMode = ProgressMode.None)
    {
        var fileMode = UnixFileStatus.AllPermissions | UnixFileStatus.Regular;
        var errors = new List<string>();
        var succeeded = 0;
        var failed = 0;
        long bytesTransferred = 0;
        long progressCallbacks = 0;

        // Mirrors FileSyncOperation progress bookkeeping.
        var lastReportedBytes = new ConcurrentDictionary<string, long>();
        var lastRawReceivedBytes = new ConcurrentDictionary<string, ulong>();
        var receivedBytesCarry = new ConcurrentDictionary<string, long>();
        var perFileBytes = new long[fileCount];
        var perFileSize = Enumerable.Repeat(nominalBytesPerFile, fileCount).ToArray();
        var progressList = new List<object>(progressMode is ProgressMode.AppLikeAggregate ? 1024 : 0);
        using var mutex = new Mutex();

        long totalBytes = nominalBytesPerFile * fileCount;

        var pathIndex = files
            .Select((f, i) => (f.Remote, i))
            .ToDictionary(x => x.Remote, x => x.i, StringComparer.Ordinal);

        var sw = Stopwatch.StartNew();

        Parallel.ForEach(
            files,
            new ParallelOptions { MaxDegreeOfParallelism = maxDegreeOfParallelism },
            file =>
            {
                try
                {
                    using var service = new SyncService(deviceData);
                    var canceled = false;
                    var index = pathIndex[file.Remote];

                    void Callback(SyncProgressChangedEventArgs e)
                    {
                        Interlocked.Increment(ref progressCallbacks);
                        if (progressMode is ProgressMode.None)
                            return;

                        var currentBytes = CorrectReceivedBytes(
                            file.Remote,
                            e.ReceivedBytesSize,
                            lastRawReceivedBytes,
                            receivedBytesCarry);

                        if (progressMode is ProgressMode.MutexOnly)
                        {
                            mutex.WaitOne();
                            lastReportedBytes[file.Remote] = currentBytes;
                            mutex.ReleaseMutex();
                            return;
                        }

                        // AppLikeAggregate — same shape as FileSyncOperation.AddUpdates
                        // + ProgressUpdates_CollectionChanged (global mutex, then O(n) sums).
                        mutex.WaitOne();
                        try
                        {
                            lastReportedBytes[file.Remote] = currentBytes;
                            perFileBytes[index] = currentBytes;

                            double? filePct = perFileSize[index] > 0
                                ? Math.Min(100, currentBytes * 100.0 / perFileSize[index])
                                : 100.0;

                            progressList.Add((file.Remote, filePct, currentBytes));

                            // CollectionChanged work: Files.Sum / ActiveFiles / Average
                            long sum = 0;
                            var active = 0;
                            double pctSum = 0;
                            for (var i = 0; i < fileCount; i++)
                            {
                                var b = perFileBytes[i];
                                sum += b;
                                if (perFileSize[i] <= 0)
                                    continue;

                                var pct = b * 100.0 / perFileSize[i];
                                if (pct is > 0 and < 100)
                                {
                                    active++;
                                    pctSum += pct;
                                }
                            }

                            _ = totalBytes > 0 ? sum * 100.0 / totalBytes : 0;
                            _ = active > 0 ? pctSum / active : 0;
                            _ = progressList.Count;
                        }
                        finally
                        {
                            mutex.ReleaseMutex();
                        }
                    }

                    Action<SyncProgressChangedEventArgs>? callback =
                        progressMode is ProgressMode.None ? null : Callback;

                    if (direction is TransferDirection.Push)
                    {
                        using var stream = new FileStream(file.Local, FileMode.Open, FileAccess.Read, FileShare.Read);
                        service.Push(stream, file.Remote, fileMode, DateTime.Now, callback, useSyncV2, in canceled);
                        Interlocked.Add(ref bytesTransferred, stream.Length);
                    }
                    else
                    {
                        using var stream = new FileStream(file.Local, FileMode.Create, FileAccess.Write, FileShare.Read);
                        service.Pull(file.Remote, stream, callback, useSyncV2, in canceled);
                        Interlocked.Add(ref bytesTransferred, stream.Length);
                    }

                    Interlocked.Increment(ref succeeded);
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref failed);
                    lock (errors)
                    {
                        if (errors.Count < 20)
                            errors.Add($"{Path.GetFileName(file.Local)}: {ex.Message}");
                    }
                }
            });

        sw.Stop();

        var seconds = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        var mbPerSec = bytesTransferred / 1_000_000.0 / seconds;

        return new ScenarioResult(
            fileCount,
            nominalBytesPerFile,
            sw.Elapsed,
            mbPerSec,
            succeeded,
            failed,
            bytesTransferred,
            maxDegreeOfParallelism,
            errors,
            progressCallbacks);
    }

    private static ScenarioResult PullViaAdbCli(
        string deviceId,
        string remoteDir,
        string localDir,
        int fileCount,
        long bytesPerFile,
        long expectedTotalBytes)
    {
        var sw = Stopwatch.StartNew();
        var result = RunAdb(["-s", deviceId, "pull", remoteDir, localDir]);
        sw.Stop();

        var errors = new List<string>();
        if (result.ExitCode != 0)
            errors.Add(result.Stderr.Trim());

        // adb pull nests under localDir/<remote-basename>/
        var pulledRoot = Directory.Exists(Path.Combine(localDir, Path.GetFileName(remoteDir)))
            ? Path.Combine(localDir, Path.GetFileName(remoteDir))
            : localDir;

        var pulled = Directory.Exists(pulledRoot)
            ? Directory.GetFiles(pulledRoot, "bench_*.bin", SearchOption.AllDirectories)
            : [];

        long bytes = 0;
        foreach (var f in pulled)
            bytes += new FileInfo(f).Length;

        var seconds = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        var ok = pulled.Length;
        var fail = result.ExitCode == 0 ? Math.Max(0, fileCount - ok) : fileCount;

        return new ScenarioResult(
            fileCount,
            bytesPerFile,
            sw.Elapsed,
            bytes / 1_000_000.0 / seconds,
            ok,
            fail,
            bytes > 0 ? bytes : expectedTotalBytes,
            MaxDegreeOfParallelism: 1,
            errors,
            ProgressCallbacks: 0);
    }

    private static long CorrectReceivedBytes(
        string path,
        ulong rawReceived,
        ConcurrentDictionary<string, ulong> lastRawReceivedBytes,
        ConcurrentDictionary<string, long> receivedBytesCarry)
    {
        var lastRaw = lastRawReceivedBytes.GetOrAdd(path, 0);
        var carry = receivedBytesCarry.GetOrAdd(path, 0L);

        if (rawReceived < lastRaw)
            receivedBytesCarry[path] = carry += 1L << 32;

        lastRawReceivedBytes[path] = rawReceived;
        return carry + (long)rawReceived;
    }

    private static string SanitizeLabel(string label)
        => string.Concat(label.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_')).ToLowerInvariant();

    private static void CreatePayload(string localDir, int fileCount, long[] fileSizes)
    {
        var buffer = new byte[WriteBufferSize];
        Random.Shared.NextBytes(buffer);

        for (var i = 0; i < fileCount; i++)
        {
            var path = Path.Combine(localDir, FileName(i));
            var remaining = fileSizes[i];

            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.SequentialScan);

            while (remaining > 0)
            {
                var chunk = (int)Math.Min(buffer.Length, remaining);
                stream.Write(buffer, 0, chunk);
                remaining -= chunk;
            }

            if (i % Math.Max(1, fileCount / 10) == 0 || i == fileCount - 1)
                Console.WriteLine($"  Created {i + 1}/{fileCount} files");
        }
    }

    private static long[] DistributeBytes(long totalBytes, int fileCount)
    {
        var baseSize = totalBytes / fileCount;
        if (baseSize < MinBytesPerFile)
        {
            throw new InvalidOperationException(
                $"Per-file size {baseSize} for {fileCount} files totaling {totalBytes} is below min {MinBytesPerFile}.");
        }

        var remainder = totalBytes - baseSize * fileCount;
        var sizes = new long[fileCount];

        for (var i = 0; i < fileCount; i++)
            sizes[i] = baseSize + (i < remainder ? 1 : 0);

        return sizes;
    }

    // Pseudo-accented names, with an emoji, to cover non-ASCII names end to end
    private static string FileName(int index) => TestNames.Pseudo($"bench_{index:D5}.bin");

    private static string FormatDop(int dop) => dop < 0 ? "∞" : dop.ToString();

    private readonly record struct BenchmarkScenario(
        int FileCount,
        long? TotalBytes = null,
        long? FixedBytesPerFile = null,
        int? MaxDegreeOfParallelism = null,
        bool AllowBelowMinFileSize = false)
    {
        public long[] ResolveFileSizes()
        {
            if (FixedBytesPerFile is > 0)
            {
                if (!AllowBelowMinFileSize && FixedBytesPerFile.Value < MinBytesPerFile)
                {
                    throw new InvalidOperationException(
                        $"FixedBytesPerFile {FixedBytesPerFile} is below min {MinBytesPerFile}.");
                }

                return Enumerable.Repeat(FixedBytesPerFile.Value, FileCount).ToArray();
            }

            if (TotalBytes is > 0)
                return DistributeBytes(TotalBytes.Value, FileCount);

            throw new InvalidOperationException("Scenario must specify TotalBytes or FixedBytesPerFile.");
        }
    }

    private static void EnsureDeviceDir(string deviceId, string remoteDir)
    {
        var result = RunAdb(["-s", deviceId, "shell", "mkdir", "-p", ShellQuote(remoteDir)]);

        if (result.ExitCode != 0)
            throw new InvalidOperationException($"mkdir {remoteDir} failed: {result.Stderr.Trim()}");
    }

    private static void CleanupLocal(string localDir)
    {
        try
        {
            if (Directory.Exists(localDir))
                Directory.Delete(localDir, recursive: true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Local cleanup failed for {localDir}: {ex.Message}");
        }
    }

    private static void CleanupDevice(string deviceId, string remoteDir)
    {
        RunAdb(["-s", deviceId, "shell", "rm", "-rf", ShellQuote(remoteDir)]);
    }

    private static bool DeviceSupportsSyncV2(DeviceData deviceData)
    {
        try
        {
            var features = new AdbClient().GetFeatureSet(deviceData);
            return features.Any(f => f.Contains(SyncV2Feature, StringComparison.Ordinal));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>The adb server's online devices, or none when ADBX_SPEED_SERIALS names none, so CI without adb skips.</summary>
    private static List<DeviceData> OnlineDevices(string[] serials)
        => serials.Length == 0 ? [] : [.. new AdbClient().GetDevices().Where(d => d.State == DeviceState.Online)];

    private static string? ResolveSingleDeviceId()
    {
        ProcessResult result;
        try
        {
            result = RunAdb(["devices"]);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No adb on PATH
            return null;
        }

        if (result.ExitCode != 0)
            return null;

        var ids = result.Stdout
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.EndsWith("\tdevice", StringComparison.Ordinal))
            .Select(l => l.Split('\t')[0])
            .ToList();

        // ADBX_SPEED_SERIAL picks one transport when a phone is on USB and Wi-Fi at once
        var wanted = Environment.GetEnvironmentVariable("ADBX_SPEED_SERIAL");
        if (!string.IsNullOrEmpty(wanted))
            return ids.Contains(wanted) ? wanted : null;

        return ids.Count == 1 ? ids[0] : null;
    }

    private static string ShellQuote(string str)
        => "\"" + str.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static ProcessResult RunAdb(string[] args)
    {
        var arguments = string.Join(' ', args.Where(a => !string.IsNullOrEmpty(a)));
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "adb",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
            },
        };

        process.Start();
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        return new(process.ExitCode, stdout, stderr, arguments);
    }

    private static ScenarioResult? FindFirstChokePoint(IReadOnlyList<ScenarioResult> results)
    {
        ScenarioResult? previous = null;

        foreach (var current in results)
        {
            if (previous is null)
            {
                previous = current;
                continue;
            }

            if (current.FilesFailed > 0)
                return current;

            if (previous.MegabytesPerSecond > 0
                && current.MegabytesPerSecond < previous.MegabytesPerSecond * 0.7)
                return current;

            previous = current;
        }

        return null;
    }

    private void Log(string line)
    {
        Console.WriteLine(line);
        TestContext.WriteLine(line);
    }

    private enum TransferDirection
    {
        Push,
        Pull,
    }

    private enum ProgressMode
    {
        None,
        MutexOnly,
        /// <summary>Global mutex + O(n) aggregate per callback, matching FileSyncOperation.</summary>
        AppLikeAggregate,
    }

    private sealed record ScenarioResult(
        int FileCount,
        long BytesPerFile,
        TimeSpan Duration,
        double MegabytesPerSecond,
        int FilesSucceeded,
        int FilesFailed,
        long BytesTransferred,
        int MaxDegreeOfParallelism,
        List<string> Errors,
        long ProgressCallbacks = 0);

    private readonly record struct ProcessResult(int ExitCode, string Stdout, string Stderr, string Arguments);
}

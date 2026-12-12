using AdvancedSharpAdbClient.Models;

namespace ADB_Explorer.Services;

/// <summary>
/// How long a transport takes to sync files: a file costs <see cref="FileLatency"/> plus its size over one
/// connection's <see cref="ConnectionRate"/>, and the lane as a whole tops out at <see cref="Bandwidth"/> and <see cref="FileRate"/>.
/// </summary>
/// <remarks>Rates are bytes and files per second, measured on a USB 3.0 / 1200 Mbps Wi-Fi phone.</remarks>
internal sealed record LaneProfile(double Bandwidth, double ConnectionRate, double FileLatency, double FileRate)
{
    /// <summary>A single file on its own connection, which is how the last files of a batch go.</summary>
    public double ConnectionSeconds(long size) => FileLatency + size / ConnectionRate;

    /// <summary>
    /// The slowest of: the lane's bandwidth, its file rate, its <paramref name="workers"/> connections
    /// sharing the files, and the largest file alone on one connection.
    /// </summary>
    public double Seconds(int files, long bytes, long largest, int workers)
    {
        if (files == 0)
            return 0;

        var connections = (files * FileLatency + bytes / ConnectionRate) / Math.Min(workers, files);

        return Math.Max(Math.Max(bytes / Bandwidth, files / FileRate), Math.Max(connections, ConnectionSeconds(largest)));
    }

    public static LaneProfile Usb(string? version) => version switch
    {
        "1.1" => new(1e6, 1e6, 0.007, 200),
        "3.0" => new(340e6, 200e6, 0.007, 1400),
        "3.1" => new(500e6, 300e6, 0.007, 1400),
        _ => new(40e6, 38e6, 0.007, 1000),
    };

    /// <summary>adb sync gets about 60% of the link rate, a single connection about a third of that.</summary>
    public static LaneProfile Wifi(int? linkMbps)
    {
        var bandwidth = (linkMbps ?? 150) * 1e6 / 8 * 0.6;

        return new(bandwidth, bandwidth * 0.36, 0.038, 300);
    }

    /// <summary>
    /// MTP runs one file at a time: fast on a large file, slow per file - more so when pushing.
    /// It shares the USB link with adb, so it's no faster than <paramref name="usb"/>'s link (on USB 2 it gains nothing).
    /// </summary>
    public static LaneProfile Mtp(bool push, LaneProfile usb)
    {
        var (rate, latency) = push ? (350e6, 0.07) : (275e6, 0.02);
        rate = Math.Min(rate, usb.Bandwidth);

        return new(rate, rate, latency, 1 / latency);
    }
}

/// <param name="MtpFiles">How many of the largest files go over MTP, before adb-USB takes the rest.</param>
/// <param name="Gain">The estimated speedup over adb-USB alone.</param>
internal readonly record struct LanePlan(int MtpFiles, bool UseWifi, double Gain);

/// <summary>
/// Which lanes beat adb-USB alone. MTP shares the USB link with adb, so they take turns: MTP first, on the largest files,
/// then adb-USB on the rest. Wi-Fi runs beside both.
/// </summary>
internal static class LanePlanner
{
    /// <summary>Lanes on different links share the device's storage and CPU, so together each runs about 10% slower.</summary>
    public const double Contention = 0.9;

    /// <summary>The smallest estimated gain worth another lane.</summary>
    public const double MinGain = 0.05;

    /// <summary>MTP can fail on some phones (and waiting for that costs time), so it needs a clearer win.</summary>
    public const double MtpMinGain = 0.15;

    /// <summary>MTP only wins on a few large files; past that, adb's parallel connections match its speed.</summary>
    private const int MaxMtpFiles = 8;

    /// <summary>
    /// What a phone writes into shared storage (FUSE) at most, from all lanes together: USB 3 alone reaches it, and a second lane
    /// then only adds contention (pushes up to 40% slower measured); USB 2 leaves plenty for Wi-Fi.
    /// </summary>
    public const double SharedStorageWriteCap = 300e6;

    /// <summary>
    /// Files a phone creates in shared storage per second, from all lanes together, until <see cref="SharedStorageRates"/> learns
    /// the phone's own (MediaProvider indexes each one; 170 and 66 measured on two phones). One lane already reaches it with
    /// small files, so more lanes only add contention.
    /// </summary>
    public const double SharedStorageFileCap = 170;

    /// <param name="pushToSharedStorage">Writes go into shared storage, where Wi-Fi gets only the room <paramref name="usb"/> leaves under <see cref="SharedStorageWriteCap"/>.</param>
    /// <param name="sharedStorageFileRate">The phone's file rate in shared storage, if known; <see cref="SharedStorageFileCap"/> otherwise.</param>
    public static LanePlan Choose(
        IReadOnlyList<long> sizes,
        LaneProfile usb,
        LaneProfile? wifi,
        LaneProfile? mtp,
        int workers,
        bool pushToSharedStorage = false,
        double? sharedStorageFileRate = null)
    {
        double fileFloor = 0;
        if (pushToSharedStorage)
        {
            var fileCap = sharedStorageFileRate ?? SharedStorageFileCap;
            usb = usb with { FileRate = Math.Min(usb.FileRate, fileCap) };
            fileFloor = sizes.Count / fileCap;

            var room = SharedStorageWriteCap - usb.Bandwidth;
            if (wifi is not null)
                wifi = room > 0 ? wifi with { Bandwidth = Math.Min(wifi.Bandwidth, room), ConnectionRate = Math.Min(wifi.ConnectionRate, room) } : null;
        }

        var sorted = sizes.Order().ToArray();
        var count = sorted.Length;
        if (count == 0)
            return new(0, false, 0);

        var total = sorted.Sum();
        var alone = usb.Seconds(count, total, sorted[^1], workers);

        // MTP takes the m largest, one after another; adb-USB the rest once it's done
        var mtpFiles = 0;
        double mtpSeconds = 0;
        var usbSeconds = alone;

        if (mtp is not null)
        {
            double sum = 0;
            long bytes = 0;
            for (var m = 1; m <= Math.Min(MaxMtpFiles, count); m++)
            {
                var size = sorted[count - m];
                sum += mtp.ConnectionSeconds(size);
                bytes += size;

                var rest = count - m;
                var restLargest = rest > 0 ? sorted[rest - 1] : 0;
                var seconds = sum + usb.Seconds(rest, total - bytes, restLargest, workers);

                if (seconds * (1 + MtpMinGain) <= usbSeconds)
                    (mtpFiles, mtpSeconds, usbSeconds) = (m, sum, seconds);
            }
        }

        // Wi-Fi splits what's left for adb with USB, which starts after MTP's files
        var useWifi = false;
        var finish = usbSeconds;
        if (wifi is not null && count - mtpFiles > 0)
        {
            // Shared storage creates files no faster for having more lanes
            var both = Math.Max(fileFloor, SplitWithWifi(sorted.AsSpan(0, count - mtpFiles), usb, wifi, workers, mtpSeconds, usbSeconds));
            if (both * (1 + MinGain) <= usbSeconds)
                (useWifi, finish) = (true, both);
        }

        return new(mtpFiles, useWifi, alone / finish - 1);
    }

    /// <summary>
    /// The best finish with Wi-Fi taking a run of the largest files, short of those one Wi-Fi connection can't finish
    /// before USB alone would. USB starts <paramref name="usbHeadStart"/> later (MTP's turn on the link).
    /// </summary>
    private static double SplitWithWifi(ReadOnlySpan<long> sorted, LaneProfile usb, LaneProfile wifi, int workers, double usbHeadStart, double usbOnly)
    {
        var count = sorted.Length;
        long total = 0;
        foreach (var size in sorted)
            total += size;

        var eligible = 0;
        while (eligible < count && wifi.ConnectionSeconds(sorted[eligible]) < usbOnly)
            eligible++;

        var prefix = new long[eligible + 1];
        for (var i = 0; i < eligible; i++)
            prefix[i + 1] = prefix[i] + sorted[i];

        var best = double.MaxValue;
        for (var taken = 1; taken <= eligible; taken++)
        {
            var start = eligible - taken;
            var wifiBytes = prefix[eligible] - prefix[start];

            long usbLargest = 0;
            if (eligible < count)
                usbLargest = sorted[^1];
            else if (start > 0)
                usbLargest = sorted[start - 1];

            var usbSeconds = usbHeadStart + usb.Seconds(count - taken, total - wifiBytes, usbLargest, workers);
            var both = Math.Max(usbSeconds, wifi.Seconds(taken, wifiBytes, sorted[eligible - 1], workers)) / Contention;

            best = Math.Min(best, both);
        }

        return best;
    }
}

/// <summary>A transport files are synced over, which end of the <see cref="SyncLaneQueue"/> it drains, and how fast.</summary>
internal sealed class SyncLane(DeviceData deviceData, bool takesLargest, LaneProfile profile, string? name = null)
{
    private static readonly Dictionary<string, SyncLane> SharedLanes = [];

    public DeviceData DeviceData { get; } = deviceData;

    public bool TakesLargest { get; } = takesLargest;

    public LaneProfile Profile { get; } = profile;

    /// <summary>Only set when files are split across lanes; shown in the command log.</summary>
    public string? Name { get; } = name;

    /// <summary>Consecutive files that failed here but then synced over the other lane.</summary>
    public int Strikes;

    public bool IsRetired => Volatile.Read(ref Strikes) >= 3;

    private readonly Stopwatch _busy = new();
    private string? _sharedKey;
    private int _users;
    private long _claimedBytes;
    private long _doneBytes;

    /// <summary>
    /// Operations running at once on the same transport and direction (e.g. one per selected file) share its lane,
    /// so each one balances against what the others have in flight too. Only a new lane reads its profile.
    /// </summary>
    public static SyncLane Acquire(DeviceData deviceData, SyncDirection direction, bool takesLargest, string name, Func<LaneProfile> profile)
    {
        var key = $"{deviceData.Serial}|{direction}|{name}";

        lock (SharedLanes)
        {
            if (!SharedLanes.TryGetValue(key, out var lane))
                SharedLanes[key] = lane = new(deviceData, takesLargest, profile(), name) { _sharedKey = key };

            lane._users++;

            return lane;
        }
    }

    public void Release()
    {
        if (_sharedKey is null)
            return;

        lock (SharedLanes)
        {
            if (--_users == 0)
                SharedLanes.Remove(_sharedKey);
        }
    }

    public void Claim(long bytes)
    {
        Interlocked.Add(ref _claimedBytes, bytes);
        UpdateBusy();
    }

    public void Done(long bytes)
    {
        Interlocked.Add(ref _doneBytes, bytes);
        UpdateBusy();
    }

    /// <summary>Never negative, though a file of unknown size reports bytes before its claim is settled.</summary>
    public long InFlightBytes => Math.Max(0, Interlocked.Read(ref _claimedBytes) - Interlocked.Read(ref _doneBytes));

    // Times only while files are in flight, so a lane left idle doesn't look slower.
    private void UpdateBusy()
    {
        // Most progress calls don't change the state, so they skip the lock
        if (_busy.IsRunning == InFlightBytes > 0)
            return;

        lock (_busy)
        {
            if (InFlightBytes > 0)
                _busy.Start();
            else
                _busy.Stop();
        }
    }

    /// <summary>
    /// Bytes per second: the profile's bandwidth until the lane has been busy a couple of seconds,
    /// then what it has measured so far, updated as it goes.
    /// </summary>
    public double Rate()
    {
        var done = Interlocked.Read(ref _doneBytes);
        double busy;
        lock (_busy)
            busy = _busy.Elapsed.TotalSeconds;

        if (busy < 2 || done == 0)
            return Profile.Bandwidth;

        return done / busy;
    }

    /// <summary>
    /// The lanes <see cref="LanePlanner"/> estimates beat adb-USB alone, USB first. With Wi-Fi too, USB takes the small files
    /// (lower latency per file) and Wi-Fi the large ones, at the same time. Without USB, everything goes over the preferred transport.
    /// </summary>
    /// <param name="devicePath">The device end of the transfer, to tell whether it's in shared storage.</param>
    /// <param name="mtp">Reads the MTP connection when MTP may take a turn on the USB link - checked live, as phones hide it when locked.</param>
    /// <param name="mtpPlan">How many of the largest files go over MTP first, and its connection.</param>
    public static List<SyncLane> ForDevice(
        LogicalDeviceViewModel device,
        SyncDirection direction,
        IReadOnlyList<long> sizes,
        string devicePath,
        int maxThreads,
        Func<IMtpTransport?>? mtp,
        out (int Count, IMtpTransport Transport)? mtpPlan)
    {
        mtpPlan = null;
        var online = device.Connections.Where(c => c.Status is DeviceStatus.Ok).ToList();
        var usb = online.FirstOrDefault(c => c.Type is DeviceType.Local);
        var wifi = online.Where(c => c.IsWifi).MinBy(c => c.Rank);
        var usbProfile = LaneProfile.Usb(device.UsbVersion);

        // A single-threaded op (e.g. thumbnails) stays sequential. Largest first, so no worker is left with a big file at the end.
        if (usb is null || maxThreads < 2)
            return [new(device.DeviceData, true, usbProfile)];

        LaneProfile? wifiProfile = null;
        if (wifi is not null)
            wifiProfile = CurrentWifiProfile(device, direction);

        var onSharedStorage = SharedStorage.RelativePath(devicePath.TrimEnd('/') + '/') is not null;

        IMtpTransport? transport = null;
        if (mtp is not null && onSharedStorage)
            transport = mtp();

        LaneProfile? mtpProfile = null;
        if (transport is not null)
            mtpProfile = LaneProfile.Mtp(direction is SyncDirection.Push, usbProfile);

        var push = direction is SyncDirection.Push;
        var plan = LanePlanner.Choose(sizes, usbProfile, wifiProfile, mtpProfile, maxThreads, push && onSharedStorage, SharedStorageRates.Get(device));

        if (plan.MtpFiles > 0)
            mtpPlan = (plan.MtpFiles, transport!);

        if (!plan.UseWifi)
            return [new(usb.DeviceData, true, usbProfile, plan.MtpFiles > 0 ? "USB" : null)];

        return
        [
            Acquire(usb.DeviceData, direction, false, "USB", () => usbProfile),
            Acquire(wifi!.DeviceData, direction, true, "Wi-Fi", () => wifiProfile!),
        ];
    }

    /// <summary>Re-reads the Wi-Fi rates first, as they shift with the signal.</summary>
    private static LaneProfile CurrentWifiProfile(LogicalDeviceViewModel device, SyncDirection direction)
    {
        device.RefreshWifiSpeeds();

        // A push is bound by the rate the device receives at, a pull by the rate it sends at
        var wifiMbps = direction is SyncDirection.Push ? device.WifiRxMbps : device.WifiTxMbps;

        return LaneProfile.Wifi(wifiMbps);
    }

    /// <summary>When a file of <paramref name="size"/> taken now would finish: behind what's in flight, and no sooner than one connection syncs it.</summary>
    public double Finish(long size) => Math.Max((InFlightBytes + size) / Rate(), Profile.ConnectionSeconds(size));
}

public enum TakeResult { Taken, Wait, Empty }

/// <summary>
/// Files by size. With two lanes, one takes the smallest and the other the largest it can finish in time,
/// meeting wherever their speeds balance.
/// </summary>
internal sealed class SyncLaneQueue
{
    private readonly SyncFile[] _files;
    private readonly bool[] _taken;
    // Shared by all queues, since ops sharing lanes must each see the others' claims before deciding.
    private static readonly Lock ClaimLock = new();
    private int _first;
    private int _last;
    private int _ceiling;
    private int _left;
    private long _remainingBytes;

    public SyncLaneQueue(IEnumerable<SyncFile> files)
    {
        _files = [.. files.OrderBy(f => f.Size ?? 0)];
        _taken = new bool[_files.Length];
        _last = _ceiling = _files.Length - 1;
        _left = _files.Length;
        _remainingBytes = _files.Sum(f => f.Size ?? 0);
    }

    private long SizeAt(int index) => _files[index].Size ?? 0;

    /// <summary>The <paramref name="count"/> largest files, kept out of the queue for <paramref name="holder"/> (MTP's turn on the USB link).</summary>
    public List<SyncFile> Reserve(int count, SyncLane holder)
    {
        lock (ClaimLock)
        {
            List<SyncFile> reserved = [];
            for (var i = _files.Length - 1; i >= 0 && reserved.Count < count; i--)
            {
                if (_taken[i])
                    continue;

                _taken[i] = true;
                _left--;
                _remainingBytes -= SizeAt(i);
                holder.Claim(SizeAt(i));
                reserved.Add(_files[i]);
            }

            return reserved;
        }
    }

    /// <summary>A reserved file back in the queue, e.g. when MTP became unavailable before it got to it.</summary>
    public void Release(SyncFile file, SyncLane holder)
    {
        lock (ClaimLock)
        {
            var index = Array.IndexOf(_files, file);
            if (index < 0 || !_taken[index])
                return;

            _taken[index] = false;
            _left++;
            _remainingBytes += SizeAt(index);
            holder.Claim(-SizeAt(index));

            _first = Math.Min(_first, index);
            _last = Math.Max(_last, index);
            _ceiling = Math.Max(_ceiling, index);
        }
    }

    /// <summary>While <paramref name="other"/> works too, a lane waits instead of claiming a file it shouldn't take yet.</summary>
    public TakeResult TryTake(SyncLane lane, SyncLane? other, out SyncFile? file)
    {
        lock (ClaimLock)
        {
            file = null;
            if (_left == 0)
                return TakeResult.Empty;

            while (_taken[_first])
                _first++;

            while (_taken[_last])
                _last--;

            // A file the large end's lane won't take is this lane's anyway, so it starts now rather than alone at the end
            var tooBigForOther = !lane.TakesLargest && other is { TakesLargest: true } && IsTooBigFor(other, lane, SizeAt(_last));

            int index;
            if (tooBigForOther)
                index = _last;
            else if (!lane.TakesLargest)
                index = _first;
            else if (other is null)
                index = _last;
            else if (NextLargest(lane, other) is { } next)
                index = next;
            else
                return TakeResult.Empty;

            var size = SizeAt(index);
            if (other is not null && !tooBigForOther && !ShouldTake(lane, other, size))
                return TakeResult.Wait;

            _taken[index] = true;
            _left--;
            _remainingBytes -= size;
            lane.Claim(size);
            file = _files[index];

            return TakeResult.Taken;
        }
    }

    /// <summary>
    /// The largest file left that one connection of <paramref name="lane"/> finishes before an even split would end,
    /// or before <paramref name="other"/> would. Larger ones stay for the other lane, so a slow connection isn't the last one running.
    /// </summary>
    private int? NextLargest(SyncLane lane, SyncLane other)
    {
        _ceiling = Math.Min(_ceiling, _last);
        var even = EvenFinish(lane, other);

        while (_ceiling >= _first)
        {
            var size = SizeAt(_ceiling);
            if (!_taken[_ceiling] && lane.Profile.ConnectionSeconds(size) <= Math.Max(even, other.Finish(size)))
                return _ceiling;

            _ceiling--;
        }

        return null;
    }

    /// <summary>Whether one connection of <paramref name="large"/> is too slow for a file, as <see cref="NextLargest"/> judges it.</summary>
    private bool IsTooBigFor(SyncLane large, SyncLane other, long size)
        => large.Profile.ConnectionSeconds(size) > Math.Max(EvenFinish(large, other), other.Finish(size));

    private double EvenFinish(SyncLane lane, SyncLane other)
        => (lane.InFlightBytes + other.InFlightBytes + _remainingBytes) / (lane.Rate() + other.Rate());

    /// <summary>
    /// Take it if this lane still finishes by when an even split of all the work would end, or sooner than
    /// <paramref name="other"/> could finish it even if it took it next. With both lanes idle, the small end always takes.
    /// </summary>
    private bool ShouldTake(SyncLane lane, SyncLane other, long size)
    {
        if (!lane.TakesLargest && lane.InFlightBytes == 0 && other.InFlightBytes == 0)
            return true;

        var finish = lane.Finish(size);

        return finish <= EvenFinish(lane, other) || finish <= other.Finish(size);
    }
}

internal static class SyncLanes
{
    private static readonly TimeSpan LaneRetryDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Drains <paramref name="queue"/> over <paramref name="lanes"/>, <paramref name="workers"/> at once on each,
    /// <paramref name="transfer"/> syncing a file over a lane (with the other one to fall back on).
    /// </summary>
    public static async Task Run(
        List<SyncLane> lanes,
        SyncLaneQueue queue,
        int workers,
        Func<bool> isCanceled,
        Action<SyncFile, SyncLane, SyncLane?> transfer,
        MtpTurn? mtp = null)
    {
        // A retired lane leaves its share to the other, unless none is left to take it.
        bool IsDraining(SyncLane lane) => !lane.IsRetired || lanes.All(l => l.IsRetired);

        SyncLane? OtherLane(SyncLane lane) => lanes.FirstOrDefault(l => l != lane && !l.IsRetired);

        // Workers on each lane, whether some left on a wait, and every worker started, to wait for
        var active = new int[lanes.Count];
        var shrunk = new int[lanes.Count];
        var started = new ConcurrentQueue<Task>();

        // Starts the workers the lane is short of; a slot is reserved before its worker starts, so racing callers don't overshoot
        void Fill(int index)
        {
            for (var i = 0; i < workers; i++)
            {
                if (Interlocked.Increment(ref active[index]) > workers)
                {
                    Interlocked.Decrement(ref active[index]);
                    return;
                }

                // Each worker blocks on its own connection, so a thread each rather than waiting on the pool to grow
                started.Enqueue(Task.Factory.StartNew(() => DrainLane(index), TaskCreationOptions.LongRunning));
            }
        }

        void DrainLane(int index)
        {
            var lane = lanes[index];
            var left = false;

            try
            {
                while (!isCanceled() && IsDraining(lane))
                {
                    var take = queue.TryTake(lane, OtherLane(lane), out var item);
                    if (take is TakeResult.Empty)
                        return;

                    // Not this lane's turn yet - the rates and in-flight bytes it was judged by keep changing.
                    // The lane's last worker stays to poll; the rest leave rather than sit idle.
                    if (take is TakeResult.Wait)
                    {
                        if (Interlocked.Decrement(ref active[index]) > 0)
                        {
                            Volatile.Write(ref shrunk[index], 1);
                            left = true;
                            return;
                        }

                        Interlocked.Increment(ref active[index]);
                        Thread.Sleep(LaneRetryDelay);
                        continue;
                    }

                    // Workers that left on a wait come back once the lane takes files again
                    if (Interlocked.Exchange(ref shrunk[index], 0) == 1)
                        Fill(index);

                    transfer(item!, lane, OtherLane(lane));
                }
            }
            finally
            {
                if (!left)
                    Interlocked.Decrement(ref active[index]);
            }
        }

        // MTP's files are set aside before any lane starts, so Wi-Fi doesn't take them
        List<SyncFile> reserved = mtp is null ? [] : queue.Reserve(mtp.Count, mtp.UsbLane);
        var usbIndex = reserved.Count > 0 ? lanes.IndexOf(mtp!.UsbLane) : -1;

        for (var i = 0; i < lanes.Count; i++)
        {
            if (i != usbIndex)
                Fill(i);
        }

        // MTP takes its turn on the USB link, then adb-USB does the rest; a file MTP can't sync goes back to the queue with those after it
        if (usbIndex >= 0)
        {
            started.Enqueue(Task.Factory.StartNew(() =>
            {
                try
                {
                    for (var i = 0; i < reserved.Count && !isCanceled(); i++)
                    {
                        if (mtp!.Transfer(reserved[i]))
                            continue;

                        foreach (var file in reserved.Skip(i))
                            queue.Release(file, mtp.UsbLane);

                        break;
                    }
                }
                finally
                {
                    Fill(usbIndex);
                }
            }, TaskCreationOptions.LongRunning));
        }

        while (started.TryDequeue(out var task))
            await task;
    }
}

/// <summary>MTP's turn on the USB link: the <paramref name="Count"/> largest files, one at a time, before <paramref name="UsbLane"/>'s adb workers start.</summary>
/// <param name="Transfer">Syncs a file over MTP; false when MTP can't (e.g. the phone locked), so it and the rest go back to adb.</param>
internal sealed record MtpTurn(int Count, SyncLane UsbLane, Func<SyncFile, bool> Transfer);

/// <summary>A phone's MTP connection as a transfer lane, by device path; the Windows app has one (Windows Portable Devices).</summary>
public interface IMtpTransport
{
    void Push(Stream source, string devicePath, long size, Action<long> progress, in bool canceled);

    void Pull(string devicePath, Stream target, Action<long> progress, in bool canceled);
}

/// <summary>The device's shared storage (internal storage as MTP shows it).</summary>
public static class SharedStorage
{
    private static readonly string[] Roots = ["/sdcard/", "/storage/emulated/0/", "/storage/self/primary/", "/mnt/sdcard/"];

    // App folders: not indexed by MediaProvider (no per-file cost, see LanePlanner.SharedStorageFileCap), and hidden from MTP since Android 11
    private static readonly string[] AppFolders = ["Android/data", "Android/obb"];

    /// <summary>The path under shared storage, or <see langword="null"/> when it's elsewhere (app folders under Android/ included).</summary>
    public static string? RelativePath(string devicePath)
    {
        foreach (var root in Roots)
        {
            if (!devicePath.StartsWith(root, StringComparison.Ordinal))
                continue;

            var relative = devicePath[root.Length..].Trim('/');

            return AppFolders.Any(f => IsUnder(relative, f)) ? null : relative;
        }

        return null;
    }

    // Shared storage is case-insensitive
    private static bool IsUnder(string relative, string folder)
        => relative.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            && (relative.Length == folder.Length || relative[folder.Length] == '/');
}

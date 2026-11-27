using AdvancedSharpAdbClient.Models;

namespace ADB_Explorer.Services;

/// <summary>A transport files are synced over, which end of the <see cref="SyncLaneQueue"/> it drains, and how fast.</summary>
public sealed class SyncLane(DeviceData deviceData, bool takesLargest, string? name = null, double nominalRate = 0)
{
    private static readonly Dictionary<string, SyncLane> SharedLanes = [];

    public DeviceData DeviceData { get; } = deviceData;

    public bool TakesLargest { get; } = takesLargest;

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
    /// so each one balances against what the others have in flight too. Only a new lane reads its nominal rate.
    /// </summary>
    public static SyncLane Acquire(DeviceData deviceData, SyncDirection direction, bool takesLargest, string name, Func<double> nominalRate)
    {
        var key = $"{deviceData.Serial}|{direction}|{name}";

        lock (SharedLanes)
        {
            if (!SharedLanes.TryGetValue(key, out var lane))
                SharedLanes[key] = lane = new(deviceData, takesLargest, name, nominalRate()) { _sharedKey = key };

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
    /// Bytes per second: the link's nominal rate (by USB version / Wi-Fi link speed) until the lane
    /// has been busy a couple of seconds, then what it has measured so far, updated as it goes.
    /// </summary>
    public double Rate()
    {
        var done = Interlocked.Read(ref _doneBytes);
        double busy;
        lock (_busy)
            busy = _busy.Elapsed.TotalSeconds;

        if (busy < 2 || done == 0)
            return nominalRate;

        return done / busy;
    }

    /// <summary>
    /// On a device connected over both USB and Wi-Fi, USB takes the small files (lower latency per file)
    /// and Wi-Fi the large ones, at the same time. Otherwise everything goes over the preferred transport.
    /// </summary>
    public static List<SyncLane> ForDevice(LogicalDeviceViewModel device, SyncDirection direction, int maxThreads)
    {
        var online = device.Connections.Where(c => c.Status is DeviceStatus.Ok).ToList();
        var usb = online.FirstOrDefault(c => c.Type is DeviceType.Local);
        var wifi = online.Where(c => c.IsWifi).MinBy(c => c.Rank);

        // A single-threaded op (e.g. thumbnails) stays sequential. Largest first, so no worker is left with a big file at the end.
        if (usb is null || wifi is null || maxThreads < 2)
            return [new(device.DeviceData, true)];

        return
        [
            Acquire(usb.DeviceData, direction, false, "USB", () => NominalUsbRate(device.UsbVersion)),
            Acquire(wifi.DeviceData, direction, true, "Wi-Fi", () => CurrentWifiRate(device, direction)),
        ];
    }

    /// <summary>Re-reads the Wi-Fi rates first, as they shift with the signal.</summary>
    private static double CurrentWifiRate(LogicalDeviceViewModel device, SyncDirection direction)
    {
        device.RefreshWifiSpeeds();

        // A push is bound by the rate the device receives at, a pull by the rate it sends at
        var wifiMbps = direction is SyncDirection.Push ? device.WifiRxMbps : device.WifiTxMbps;

        return NominalWifiRate(wifiMbps);
    }

    /// <summary>Typical sync throughput in bytes per second, until a lane measures its own.</summary>
    private static double NominalUsbRate(string? version) => version switch
    {
        "1.1" => 1 * 1_048_576.0,
        "3.0" => 300 * 1_048_576.0,
        "3.1" => 600 * 1_048_576.0,
        _ => 40 * 1_048_576.0,
    };

    /// <summary>adb sync gets roughly 60% of the Wi-Fi link rate.</summary>
    private static double NominalWifiRate(int? linkMbps) => (linkMbps ?? 150) * 1_000_000.0 / 8 * 0.6;
}

/// <summary>Files by size. With two lanes, one takes the smallest and the other the largest, meeting wherever their speeds balance.</summary>
public sealed class SyncLaneQueue
{
    public enum TakeResult { Taken, Wait, Empty }

    private readonly SyncFile[] _files;
    // Shared by all queues, since ops sharing lanes must each see the others' claims before deciding.
    private static readonly Lock ClaimLock = new();
    private int _first;
    private int _last;
    private long _remainingBytes;

    public SyncLaneQueue(IEnumerable<SyncFile> files)
    {
        _files = [.. files.OrderBy(f => f.Size ?? 0)];
        _last = _files.Length - 1;
        _remainingBytes = _files.Sum(f => f.Size ?? 0);
    }

    /// <summary>While <paramref name="other"/> works too, a lane waits instead of claiming a file it shouldn't take yet.</summary>
    public TakeResult TryTake(SyncLane lane, SyncLane? other, out SyncFile? file)
    {
        lock (ClaimLock)
        {
            file = null;
            if (_first > _last)
                return TakeResult.Empty;

            var candidate = lane.TakesLargest ? _files[_last] : _files[_first];
            var size = candidate.Size ?? 0;

            if (other is not null && !ShouldTake(lane, other, size))
                return TakeResult.Wait;

            if (lane.TakesLargest)
                _last--;
            else
                _first++;

            _remainingBytes -= size;
            lane.Claim(size);
            file = candidate;

            return TakeResult.Taken;
        }
    }

    /// <summary>
    /// Take it if this lane still finishes by when an even split of all the work would end, or sooner than
    /// <paramref name="other"/> could finish it even if it took it next. Once both lanes are idle, one always qualifies.
    /// </summary>
    private bool ShouldTake(SyncLane lane, SyncLane other, long size)
    {
        var rate = lane.Rate();
        var otherRate = other.Rate();
        var finish = (lane.InFlightBytes + size) / rate;
        var evenFinish = (lane.InFlightBytes + other.InFlightBytes + _remainingBytes) / (rate + otherRate);

        return finish <= evenFinish || finish <= (other.InFlightBytes + size) / otherRate;
    }
}

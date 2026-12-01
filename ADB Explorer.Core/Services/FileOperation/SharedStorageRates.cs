namespace ADB_Explorer.Services;

/// <summary>
/// Each phone's file rate in shared storage, learned from pushes there: MediaProvider indexes every new file, which caps
/// how many a phone creates per second however they're written (66 to 170 measured, and it shifts with the phone's load).
/// </summary>
public static class SharedStorageRates
{
    /// <summary>Fewer files than this say too little about the rate.</summary>
    public const int MinFiles = 50;

    /// <summary>The cap held from 8 connections up on a test phone; fewer may not reach it.</summary>
    public const int MinWorkers = 8;

    /// <summary>Larger files make a push bound by bytes, not files.</summary>
    public const long MaxAverageSize = 1 << 20;

    /// <summary>The weight of the newest measure, as the rate shifts between runs.</summary>
    private const double NewWeight = 0.5;

    private static readonly Lock RatesLock = new();

    /// <summary>The phone's learned rate, or <see langword="null"/> before its first push.</summary>
    public static double? Get(LogicalDeviceViewModel device)
    {
        if (CoreData.Settings?.SharedStorageFileRates is not { } rates)
            return null;

        lock (RatesLock)
            return rates.TryGetValue(device.SavedLocationsKey, out var rate) ? rate : null;
    }

    /// <summary>
    /// Learns from a finished push into shared storage, when it was bound by the file rate: enough small files, with the lanes'
    /// bandwidth and connections to spare. Otherwise the files per second say more about the link than about the phone.
    /// </summary>
    internal static void Learn(LogicalDeviceViewModel device, IReadOnlyCollection<SyncLane> lanes, int workers, int files, long bytes, TimeSpan duration)
    {
        if (Measure(lanes, workers, files, bytes, duration) is { } filesPerSecond)
            Store(device.SavedLocationsKey, filesPerSecond);
    }

    /// <summary>The push's files per second, or <see langword="null"/> when something other than the phone's file rate held it back.</summary>
    internal static double? Measure(IReadOnlyCollection<SyncLane> lanes, int workers, int files, long bytes, TimeSpan duration)
    {
        // A few connections are held back by their per-file latency, which varies by host (7 ms on Windows, 50 ms on Linux measured)
        if (workers < MinWorkers || files < MinFiles || bytes / files > MaxAverageSize || duration.TotalSeconds <= 0)
            return null;

        var filesPerSecond = files / duration.TotalSeconds;
        var bandwidth = lanes.Sum(l => l.Profile.Bandwidth);

        return bytes / duration.TotalSeconds > bandwidth / 2 ? null : filesPerSecond;
    }

    internal static void Store(string key, double filesPerSecond)
    {
        if (CoreData.Settings is not { SharedStorageFileRates: not null } settings)
            return;

        lock (RatesLock)
        {
            // A new dictionary each time: the settings may be serializing the current one on another thread
            var rates = settings.SharedStorageFileRates;
            var rate = filesPerSecond;
            if (rates.TryGetValue(key, out var old))
                rate = old + (filesPerSecond - old) * NewWeight;

            settings.SharedStorageFileRates = new(rates) { [key] = rate };
        }
    }
}

namespace ADB_Explorer.Services;

/// <summary>
/// The thumbnail cache both apps share: the device's media database and <c>.thumbnails</c> folders,
/// a CSV per device, pulled thumbnail files and custom thumbnails. Decoding the images is left to the app.
/// </summary>
public static partial class ThumbnailStore
{
    private const string DCIM_THUMBNAILS = "/sdcard/DCIM/.thumbnails";
    private const string PICTURES_THUMBNAILS = "/sdcard/Pictures/.thumbnails";
    private const string MOVIES_THUMBNAILS = "/sdcard/Movies/.thumbnails";

    private static readonly (string ThumbDir, string[] MediaPrefixes)[] ImageThumbnailSources =
    [
        (DCIM_THUMBNAILS, ["/sdcard/DCIM", "/storage/emulated/0/DCIM"]),
        (PICTURES_THUMBNAILS, ["/sdcard/Pictures", "/storage/emulated/0/Pictures"]),
    ];

    public const int ContentIconPixelSize = 32;

    public static ThumbnailPlatform Platform { get; set; } = new();

    public static int GetPixelSize(ThumbnailSize size) =>
        size is ThumbnailSize.Content ? ContentIconPixelSize : (int)size;

    public static bool IsIconLayout(ThumbnailSize size) =>
        size is ThumbnailSize.Medium or ThumbnailSize.Large or ThumbnailSize.ExtraLarge;

    /// <summary>
    /// Raised when a thumbnail acquisition step starts or completes.
    /// The bool parameter is <see langword="true"/> when the step starts and <see langword="false"/> when it ends.
    /// </summary>
    public static event Action<ThumbnailStep, bool>? ThumbnailProgressChanged;

    /// <summary>Raised during the Pulling step to report per-file progress: (completedFiles, totalFiles).</summary>
    public static event Action<int, int>? ThumbnailPullingProgressUpdated;

    /// <summary>Raised with (device serial number, file path) when a file's entry or thumbnail changed.</summary>
    public static event Action<string, string>? ThumbnailUpdated;

    /// <summary>
    /// Raised with the device serial number once its media DB entries are merged into a cache read from the CSV.
    /// Lookups made before that missed them, so views should ask again.
    /// </summary>
    public static event Action<string>? DeviceCacheMerged;

    /// <summary>Raised (on any thread) when a custom thumbnail pull of this file ended without an image.</summary>
    public static event Action<FileClassBase>? CustomThumbnailFailed;

    private static readonly Mutex _mutex = new(false);
    private static readonly Mutex _listMutex = new(false);

    private static readonly List<DeviceThumbnailInfo> _deviceInfoCache = [];

    private record struct DeviceThumbnailInfo
    {
        public DeviceThumbnailInfo(string serialNumber, string physicalId)
        {
            DeviceId = serialNumber;
            PhysicalId = physicalId;
        }

        /// <summary>Physical Device ID used for ADB commands.</summary>
        public string PhysicalId { get; }

        /// <summary>Device serial number used for on-disk storage and device comparison.</summary>
        public string DeviceId { get; init; }
        public string DevicePicturesThumbnailDir { get; set; } = "";
        public string[] DeviceImageThumbnailDirs { get; set; } = [];
        public string? DeviceMoviesThumbnailDir { get; set; }
        public string LocalThumbnailDir { get; set; } = "";
        public bool IsProbed { get; set; }
        public bool HasThumbnailSupport { get; set; }

        /// <summary>
        /// Key: Original file path on the device, Value: Thumbnail info (including thumbnail ID which corresponds to the local thumbnail file name).
        /// Null until loaded from the CSV or the device - an empty default would skip that load.
        /// </summary>
        /// <summary>Concurrent: pulls and lookups on several threads change and read it at once.</summary>
        public ConcurrentDictionary<string, ThumbnailInfo>? ThumbnailPathCache { get; set; }
    }

    private static LogicalDeviceViewModel? FindDevice(string serialNumber) =>
        CoreData.Devices?.LogicalDeviceViewModels.FirstOrDefault(d => d.SerialNumber == serialNumber);

    private static DeviceThumbnailInfo? GetDeviceThumbsInfo(string serialNumber)
    {
        _listMutex.WaitOne();
        try
        {
            var cached = _deviceInfoCache.FirstOrDefault(d => d.DeviceId == serialNumber);
            if (!string.IsNullOrEmpty(cached.DeviceId) && cached.IsProbed)
                return cached;

            if (FindDevice(serialNumber) is not { } device)
                return null;

            var info = new DeviceThumbnailInfo(serialNumber, device.ID);

            var existing = new HashSet<string>(
                AdbService.PathsExist(info.PhysicalId, DCIM_THUMBNAILS, PICTURES_THUMBNAILS, MOVIES_THUMBNAILS),
                StringComparer.Ordinal);

            var imageDirs = ImageThumbnailSources
                .Where(s => existing.Contains(s.ThumbDir))
                .Select(s => s.ThumbDir)
                .ToArray();

            var hasMovies = CoreData.Settings.MovieThumbsEnabled && existing.Contains(MOVIES_THUMBNAILS);
            info.DeviceImageThumbnailDirs = imageDirs;
            info.DevicePicturesThumbnailDir = imageDirs.Length > 0 ? imageDirs[0] : "";
            if (hasMovies)
                info.DeviceMoviesThumbnailDir = MOVIES_THUMBNAILS;

            info.IsProbed = true;
            info.HasThumbnailSupport = imageDirs.Length > 0 || hasMovies;
            _deviceInfoCache.Add(info);

            return info;
        }
        finally
        {
            _listMutex.ReleaseMutex();
        }
    }

    private const int MaxTileLoads = 4;

    private static readonly TaskScheduler TileLoads
        = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, MaxTileLoads).ConcurrentScheduler;

    /// <summary>
    /// Runs a tile's thumbnail load, a few at a time. All tiles in view wait for the device's first probe, and
    /// each blocking a pool thread left none for the rest of the app, such as opening another folder.
    /// </summary>
    public static Task RunTileLoad(Action load, CancellationToken token)
        => Task.Factory.StartNew(load, token, TaskCreationOptions.DenyChildAttach, TileLoads);

    /// <summary>Hides the progress of any thumbnail loading.</summary>
    public static void StopLoading()
    {
        foreach (ThumbnailStep step in Enum.GetValues<ThumbnailStep>())
            ThumbnailProgressChanged?.Invoke(step, false);
    }

    public static bool ForceLoad(LogicalDeviceViewModel device)
    {
        if (!_mutex.WaitOne(0))
            return false;

        if (GetDeviceThumbsInfo(device.SerialNumber) is not DeviceThumbnailInfo deviceInfo)
        {
            _mutex.ReleaseMutex();
            return false;
        }

        UpdateDeviceCache(deviceInfo);
        deviceInfo = GetCachedDeviceInfo(device.SerialNumber);

        bool success;
        if (deviceInfo.HasThumbnailSupport)
            success = GetLocalThumbPath(device) is not null;
        else
            success = CoreData.Settings.MaxCustomThumbWeight > 0 || deviceInfo.ThumbnailPathCache?.Count > 0;

        _mutex.ReleaseMutex();

        return success;
    }

    private static DeviceThumbnailInfo GetCachedDeviceInfo(string serialNumber)
    {
        _listMutex.WaitOne();
        try
        {
            return _deviceInfoCache.FirstOrDefault(d => d.DeviceId == serialNumber);
        }
        finally
        {
            _listMutex.ReleaseMutex();
        }
    }

    public static bool IsInitialized(string serialNumber)
    {
        _listMutex.WaitOne();
        try
        {
            return _deviceInfoCache.FirstOrDefault(d => d.DeviceId == serialNumber) is DeviceThumbnailInfo info
                && info.IsProbed;
        }
        finally
        {
            _listMutex.ReleaseMutex();
        }
    }

    /// <summary>
    /// The cache entry of <paramref name="file"/> (by its media DB path, else as listed), with its local image
    /// when it's there; a missing or stale image is pulled again and the entry comes back without one.
    /// </summary>
    /// <param name="loadCache">False on the UI thread: a cache that isn't loaded yet gives no entry, instead of waiting for the device.</param>
    public static ThumbnailLookup? Find(LogicalDeviceViewModel device, FileClassBase file, bool loadCache = true)
    {
        var found = Find(device, file.ParsedFullPath, loadCache);
        if (found?.LocalFile is not null || file.FullPath == file.ParsedFullPath)
            return found;

        return Find(device, file.FullPath, loadCache) ?? found;
    }

    /// <inheritdoc cref="Find(LogicalDeviceViewModel, FileClassBase, bool)"/>
    public static ThumbnailLookup? Find(LogicalDeviceViewModel device, string filePath, bool loadCache = true)
    {
        if (GetDeviceThumbsInfo(device.SerialNumber) is not DeviceThumbnailInfo deviceInfo)
            return null;

        if (deviceInfo.ThumbnailPathCache is null && !loadCache)
            return null;

        UpdateDeviceCache(deviceInfo);
        deviceInfo = GetCachedDeviceInfo(device.SerialNumber);
        if (string.IsNullOrEmpty(deviceInfo.DeviceId) || deviceInfo.ThumbnailPathCache is null)
            return null;

        if (!deviceInfo.ThumbnailPathCache.TryGetValue(filePath, out var info))
            return null;

        if (info.IsInfoOnly)
            return new(info, null);

        var localThumbnailDir = GetLocalThumbDirectory(deviceInfo, info);
        if (string.IsNullOrEmpty(info.LocalFolder) && string.IsNullOrEmpty(localThumbnailDir))
            localThumbnailDir = GetLocalThumbPath(device);

        if (string.IsNullOrEmpty(localThumbnailDir))
            return null;

        var fullPath = Path.Combine(localThumbnailDir, info.Id);
        if (NeedsThumbnailRefresh(info, fullPath))
        {
            if (info.LocalFolder != CUSTOM_PHOTOS_SUBFOLDER && deviceInfo.HasThumbnailSupport)
                TryPullStaleThumbnail(device, deviceInfo, info, filePath);

            return new(info, null);
        }

        return new(info, fullPath);
    }

    /// <summary>
    /// Stores the size of a decoded thumbnail whose entry had none, and returns the entry as it is now.
    /// </summary>
    public static ThumbnailInfo ReportResolution(LogicalDeviceViewModel device, string filePath, ThumbnailInfo info, MediaResolution resolution)
    {
        if (info.Resolution.HasValue)
            return info;

        UpdateThumbnailInfo(device.SerialNumber, info.Id, resolution);

        var deviceInfo = GetCachedDeviceInfo(device.SerialNumber);
        if (deviceInfo.ThumbnailPathCache?.TryGetValue(filePath, out var refreshed) is true)
            return refreshed;

        return info with { Resolution = resolution };
    }

    /// <summary>Loads <c>thumbnailInfo.csv</c> into memory without querying the device media DB (safe on the UI thread).</summary>
    public static void EnsureCsvCacheLoaded(LogicalDeviceViewModel device)
    {
        if (GetDeviceThumbsInfo(device.SerialNumber) is null)
            return;

        var deviceInfo = GetCachedDeviceInfo(device.SerialNumber);
        if (deviceInfo.ThumbnailPathCache is not null)
            return;

        var cache = GetThumbsCacheFromCsv(deviceInfo);
        if (cache.Count == 0)
            return;

        deviceInfo.ThumbnailPathCache = cache;
        if (deviceInfo.HasThumbnailSupport)
        {
            deviceInfo = SetDeviceLocalDir(deviceInfo);
            Task.Run(() => MergeDeviceWithLocalCache(deviceInfo));
        }

        UpdateCache(deviceInfo);
    }

    /// <summary>Makes sure the device's thumbnail data is loaded, forcing a load when nothing read it yet.</summary>
    public static void EnsureThumbnailsReady(LogicalDeviceViewModel device)
    {
        var info = GetCachedDeviceInfo(device.SerialNumber);
        if (!string.IsNullOrEmpty(info.DeviceId) && info.ThumbnailPathCache is not null)
            return;

        ForceLoad(device);
    }

    /// <summary>
    /// Adds the data of pushed files to their cache entries (the pushed file's data wins), or keeps it in entries
    /// of its own until the device's media database or a custom thumbnail gives them a thumbnail.
    /// </summary>
    public static void RecordMediaInfo(string serialNumber, List<(string Path, ThumbnailInfo Info)> pushed)
    {
        if (GetDeviceThumbsInfo(serialNumber) is not DeviceThumbnailInfo deviceInfo)
            return;

        UpdateDeviceCache(deviceInfo);

        deviceInfo = GetCachedDeviceInfo(serialNumber);
        if (string.IsNullOrEmpty(deviceInfo.DeviceId))
            return;

        lock (GetDeviceCsvLock(deviceInfo.DeviceId))
        {
            deviceInfo = GetCachedDeviceInfo(serialNumber);
            if (deviceInfo.ThumbnailPathCache is null)
                return;

            foreach (var (path, info) in pushed)
            {
                if (deviceInfo.ThumbnailPathCache.TryGetValue(path, out var existing) && !existing.IsInfoOnly)
                    deviceInfo.ThumbnailPathCache[path] = existing.WithMediaInfo(info);
                else
                    deviceInfo.ThumbnailPathCache[path] = info;
            }

            UpdateCache(deviceInfo);
            QueueCsvWrite(deviceInfo.DeviceId);
        }

        foreach (var (path, _) in pushed)
            ThumbnailUpdated?.Invoke(serialNumber, path);
    }
}

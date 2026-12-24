namespace ADB_Explorer.Services;

public static partial class ThumbnailStore
{
    private const string CSV_CACHE_FILE = "thumbnailInfo.csv";

    static readonly Encoding CsvEncoding = new UTF8Encoding(true);

    private static readonly ConcurrentDictionary<string, Lock> DeviceCsvLocks = new(StringComparer.Ordinal);

    // Rows of a fresh device ask together: one loads the index and starts the pull while the rest wait for it
    private static readonly ConcurrentDictionary<string, Lock> DeviceLoadLocks = new(StringComparer.Ordinal);

    // Every lookup of a missing thumbnail asks for it again; only the first pull runs
    private static readonly ConcurrentDictionary<string, byte> PendingStalePulls = new(StringComparer.Ordinal);

    [GeneratedRegex(@"Row: \d+ _id=(?<ID>\d+), _data=(?<Path>.+), resolution=(?:(?:(?<ResX>\d+).(?<ResY>\d+))|NULL), f_number=(?:(?<fNum>[\d.]+)|NULL), iso=(?:(?<ISO>\d+)|NULL), exposure_time=(?:(?<Exposure>[\d.E-]+)|NULL)", RegexOptions.Multiline)]
    private static partial Regex RE_IMAGE_METADATA();

    [GeneratedRegex(@"Row: \d+ _id=(?<ID>\d+), _data=(?<Path>.+), resolution=(?:(?:(?<ResX>\d+).(?<ResY>\d+))|NULL), duration=(?:(?<Dur>\d+)|NULL), bitrate=(?:(?<Bitrate>\d+)|NULL)", RegexOptions.Multiline)]
    private static partial Regex RE_VIDEO_METADATA();

    public static void SaveAllThumbsToCsv()
    {
        DeviceThumbnailInfo[] snapshot;
        _listMutex.WaitOne();
        try
        {
            snapshot = [.. _deviceInfoCache];
        }
        finally
        {
            _listMutex.ReleaseMutex();
        }

        foreach (var item in snapshot)
        {
            DeviceThumbsToCsv(item);
        }
    }

    private static Lock GetDeviceCsvLock(string deviceId) => DeviceCsvLocks.GetOrAdd(deviceId, static _ => new Lock());

    private static Lock GetDeviceLoadLock(string deviceId) => DeviceLoadLocks.GetOrAdd(deviceId, static _ => new Lock());

    private static void DeviceThumbsToCsv(DeviceThumbnailInfo? deviceInfo)
    {
        if (deviceInfo is not DeviceThumbnailInfo info || info.ThumbnailPathCache is null || info.ThumbnailPathCache.Count == 0)
            return;

        lock (GetDeviceCsvLock(info.DeviceId))
            WriteThumbsCacheToCsvFile(info.DeviceId, info.ThumbnailPathCache);
    }

    private static readonly TimeSpan CsvWriteDelay = TimeSpan.FromSeconds(2);

    private static readonly ConcurrentDictionary<string, byte> PendingCsvWrites = new(StringComparer.Ordinal);

    /// <summary>
    /// Saves a device's index soon, once for all the changes until then. Scrolling a photo folder changes it many
    /// times a second, and saving thousands of entries each time kept the garbage collector pausing the app.
    /// </summary>
    private static void QueueCsvWrite(string deviceId)
    {
        if (!PendingCsvWrites.TryAdd(deviceId, 0))
            return;

        Task.Delay(CsvWriteDelay).ContinueWith(_ =>
        {
            PendingCsvWrites.TryRemove(deviceId, out byte _);
            DeviceThumbsToCsv(GetCachedDeviceInfo(deviceId));
        }, TaskScheduler.Default);
    }

    private static void WriteThumbsCacheToCsvFile(string deviceId, ConcurrentDictionary<string, ThumbnailInfo> thumbnailPathCache)
    {
        if (thumbnailPathCache.Count == 0)
            return;

        var deviceDir = Path.Combine(Platform.AppDataPath, deviceId);
        if (!Directory.Exists(deviceDir))
            Directory.CreateDirectory(deviceDir);

        WriteThumbsCsv(Path.Combine(deviceDir, CSV_CACHE_FILE), thumbnailPathCache);
    }

    internal static void WriteThumbsCsv(string savePath, IEnumerable<KeyValuePair<string, ThumbnailInfo>> thumbnailPathCache)
    {
        // Written line by line: this runs often while thumbnails arrive, and the whole file as one string
        // put a large object heap string (and its builder's buffers) in memory each time
        using var writer = new StreamWriter(savePath, false, CsvEncoding);
        var first = true;
        foreach (var (key, info) in thumbnailPathCache)
        {
            if (!first)
                writer.Write(Environment.NewLine);

            first = false;
            writer.Write(key);
            writer.Write('|');
            writer.Write(info.ToCsv());
        }
    }

    private static ConcurrentDictionary<string, ThumbnailInfo> ReadThumbsCacheFromCsvFile(string deviceId)
    {
        return ReadThumbsCsv(Path.Combine(Platform.AppDataPath, deviceId, CSV_CACHE_FILE));
    }

    internal static ConcurrentDictionary<string, ThumbnailInfo> ReadThumbsCsv(string csvPath)
    {
        var cache = new ConcurrentDictionary<string, ThumbnailInfo>();
        if (!File.Exists(csvPath))
            return cache;

        string[] lines;
        try
        {
            lines = File.ReadAllLines(csvPath, CsvEncoding);
        }
        catch
        {
            return cache;
        }

        foreach (var line in lines)
        {
            var parts = line.Split('|', 2);
            if (parts.Length != 2)
                continue;

            var path = parts[0];
            var infoCsv = parts[1];
            if (ThumbnailInfo.FromCsv(infoCsv) is ThumbnailInfo info)
                cache.TryAdd(path, info);
        }

        return cache;
    }

    private const string MEDIA_SYNC_FILE = "mediaSync.txt";

    /// <summary>Device time read right before a media DB query - saved as the sync time once the thumbnails it found are pulled.</summary>
    private static readonly ConcurrentDictionary<string, long> PendingMediaSync = new(StringComparer.Ordinal);

    /// <summary>The device Unix time up to which the device's media DB entries and thumbnail files are all in the local cache.</summary>
    private static long? ReadMediaSyncTime(string deviceId)
    {
        try
        {
            var path = Path.Combine(Platform.AppDataPath, deviceId, MEDIA_SYNC_FILE);
            return File.Exists(path) && long.TryParse(File.ReadAllText(path).Trim(), out var time) ? time : null;
        }
        catch
        {
            return null;
        }
    }

    private static void CommitMediaSync(string deviceId)
    {
        if (!PendingMediaSync.TryRemove(deviceId, out var time))
            return;

        try
        {
            var deviceDir = Path.Combine(Platform.AppDataPath, deviceId);
            Directory.CreateDirectory(deviceDir);
            File.WriteAllText(Path.Combine(deviceDir, MEDIA_SYNC_FILE), time.ToString());
        }
        catch
        { }
    }

    private static void ClearMediaSync(string deviceId)
    {
        PendingMediaSync.TryRemove(deviceId, out _);

        try
        {
            File.Delete(Path.Combine(Platform.AppDataPath, deviceId, MEDIA_SYNC_FILE));
        }
        catch
        { }
    }

    private static void UpdateDeviceCache(DeviceThumbnailInfo deviceInfo)
    {
        if (deviceInfo.ThumbnailPathCache is not null)
            return;

        lock (GetDeviceLoadLock(deviceInfo.DeviceId))
        {
            // Another row may have loaded it while this one waited
            if (GetCachedDeviceInfo(deviceInfo.DeviceId) is { ThumbnailPathCache: not null })
                return;

            LoadDeviceCache(deviceInfo);
        }
    }

    private static void LoadDeviceCache(DeviceThumbnailInfo deviceInfo)
    {
        var cache = GetThumbsCacheFromCsv(deviceInfo);

        if (cache.Count == 0)
        {
            // Nothing cached locally, so nothing from an earlier sync can be skipped
            ClearMediaSync(deviceInfo.DeviceId);

            var fromDevice = deviceInfo.HasThumbnailSupport
                ? GetThumbsCacheFromDevice(deviceInfo, null)
                : [];

            // An almost empty dictionary when the device has no media, to avoid repeated ADB calls
            deviceInfo.ThumbnailPathCache = fromDevice.Count > 0 || !deviceInfo.HasThumbnailSupport
                ? fromDevice
                : new([new KeyValuePair<string, ThumbnailInfo>("", new())]);

            if (deviceInfo.HasThumbnailSupport)
                DeviceThumbsToCsv(deviceInfo);
        }
        else
        {
            deviceInfo.ThumbnailPathCache = cache;
            if (deviceInfo.HasThumbnailSupport)
            {
                deviceInfo = SetDeviceLocalDir(deviceInfo);
                Task.Run(() => MergeDeviceWithLocalCache(deviceInfo));
            }
        }

        UpdateCache(deviceInfo);
    }

    private static void MergeDeviceWithLocalCache(DeviceThumbnailInfo deviceInfo)
    {
        if (!deviceInfo.HasThumbnailSupport || deviceInfo.ThumbnailPathCache is not { } cache)
            return;

        // Only what changed since the last sync - the rest is already in the cache read from the CSV
        var since = ReadMediaSyncTime(deviceInfo.DeviceId);
        var deviceCache = GetThumbsCacheFromDevice(deviceInfo, since);

        foreach (var kvp in deviceCache)
        {
            // The device's thumbnail replaces an entry with only the data read when the file was pushed, keeping that data
            if (cache.TryGetValue(kvp.Key, out var pushed) && pushed.IsInfoOnly)
                cache[kvp.Key] = kvp.Value.WithMediaInfo(pushed);
            else
                cache.TryAdd(kvp.Key, kvp.Value);
        }

        UpdateCache(deviceInfo);
        DeviceCacheMerged?.Invoke(deviceInfo.DeviceId);
        PullThumbnails(deviceInfo, since);
    }

    private static void UpdateCache(DeviceThumbnailInfo deviceInfo)
    {
        _listMutex.WaitOne();

        _deviceInfoCache.RemoveAll(d => d.DeviceId == deviceInfo.DeviceId);
        _deviceInfoCache.Add(deviceInfo);

        _listMutex.ReleaseMutex();
    }

    private static ConcurrentDictionary<string, ThumbnailInfo> GetThumbsCacheFromCsv(DeviceThumbnailInfo deviceInfo)
    {
        lock (GetDeviceCsvLock(deviceInfo.DeviceId))
            return ReadThumbsCacheFromCsvFile(deviceInfo.DeviceId);
    }

    /// <param name="since">Reads only media added or modified after this device Unix time, or all of it when <see langword="null"/>.</param>
    private static ConcurrentDictionary<string, ThumbnailInfo> GetThumbsCacheFromDevice(DeviceThumbnailInfo deviceInfo, long? since)
    {
        ThumbnailProgressChanged?.Invoke(ThumbnailStep.ReadingDatabase, true);

        // Read before the query, so media added while it runs is caught by the next one
        if (AdbService.GetDeviceUnixTime(deviceInfo.PhysicalId) is long now)
        {
            PendingMediaSync[deviceInfo.DeviceId] = now;

            // The device clock went back - the sync time can't be trusted
            if (since > now)
                since = null;
        }

        // Not DeviceCts: every navigation cancels it, which would cut off the video query and cache an empty result
        var ct = CancellationToken.None;
        var picsResponse = GetThumbsFromDevice(deviceInfo, MediaType.images, since, ct);
        var thumbnailMap = ParseThumbnailMap(picsResponse, MediaType.images);

        string moviesResponse = CoreData.Settings.MovieThumbsEnabled
            ? GetThumbsFromDevice(deviceInfo, MediaType.video, since, ct)
            : "";

        var moviesThumbnailMap = ParseThumbnailMap(moviesResponse, MediaType.video);

        ThumbnailProgressChanged?.Invoke(ThumbnailStep.ReadingDatabase, false);

        return new([.. thumbnailMap, .. moviesThumbnailMap]);
    }

    private static void UpdateThumbnailInfo(string serialNumber, string id, MediaResolution? resolution = null, long? fileSize = null)
    {
        var deviceInfo = GetCachedDeviceInfo(serialNumber);
        if (string.IsNullOrEmpty(deviceInfo.DeviceId) || deviceInfo.ThumbnailPathCache is null)
            return;

        List<string> updatedKeys = [];
        foreach (var (key, value) in deviceInfo.ThumbnailPathCache)
        {
            if (value.Id != id)
                continue;

            if (fileSize is null)
            {
                var localPath = GetLocalThumbFilePath(deviceInfo, value);
                if (localPath is not null && File.Exists(localPath))
                    fileSize = new FileInfo(localPath).Length;
            }

            deviceInfo.ThumbnailPathCache[key] = value with
            {
                LastUpdate = DateTime.Now,
                Resolution = resolution ?? value.Resolution,
                FileSize = fileSize ?? value.FileSize,
            };
            updatedKeys.Add(key);
        }

        if (updatedKeys.Count == 0)
            return;

        UpdateCache(deviceInfo);

        QueueCsvWrite(deviceInfo.DeviceId);

        foreach (var key in updatedKeys)
            ThumbnailUpdated?.Invoke(serialNumber, key);
    }

    private static string? GetLocalThumbDirectory(DeviceThumbnailInfo deviceInfo, ThumbnailInfo info)
        => string.IsNullOrEmpty(info.LocalFolder)
            ? deviceInfo.LocalThumbnailDir
            : Path.Combine(Platform.AppDataPath, deviceInfo.DeviceId, info.LocalFolder);

    private static string? GetLocalThumbFilePath(DeviceThumbnailInfo deviceInfo, ThumbnailInfo info)
    {
        var dir = GetLocalThumbDirectory(deviceInfo, info);
        return dir is null ? null : Path.Combine(dir, info.Id);
    }

    private static string? GetDeviceThumbDirectory(DeviceThumbnailInfo deviceInfo, ThumbnailInfo info, string originalFilePath)
    {
        if (info.Type is MediaType.video)
            return deviceInfo.DeviceMoviesThumbnailDir;

        foreach (var (thumbDir, prefixes) in ImageThumbnailSources)
        {
            if (deviceInfo.DeviceImageThumbnailDirs is null || !deviceInfo.DeviceImageThumbnailDirs.Contains(thumbDir))
                continue;

            foreach (var prefix in prefixes)
            {
                if (originalFilePath.StartsWith(prefix, StringComparison.Ordinal))
                    return thumbDir;
            }
        }

        return string.IsNullOrEmpty(deviceInfo.DevicePicturesThumbnailDir)
            ? null
            : deviceInfo.DevicePicturesThumbnailDir;
    }

    private static bool NeedsThumbnailRefresh(ThumbnailInfo info, string localPath)
    {
        if (!File.Exists(localPath))
            return true;

        var localSize = new FileInfo(localPath).Length;
        if (info.FileSize is long expected && expected > 0)
            return localSize < expected;

        return localSize == 0;
    }

    private static void TryPullStaleThumbnail(LogicalDeviceViewModel device, DeviceThumbnailInfo deviceInfo, ThumbnailInfo info, string originalFilePath)
    {
        var androidDir = GetDeviceThumbDirectory(deviceInfo, info, originalFilePath);
        var localDir = GetLocalThumbDirectory(deviceInfo, info);
        if (string.IsNullOrEmpty(androidDir) || string.IsNullOrEmpty(localDir))
            return;

        Directory.CreateDirectory(localDir);

        var androidPath = PathHelper.ConcatPaths(androidDir, info.Id);
        var localPath = Path.Combine(localDir, info.Id);
        var id = info.Id;

        if (!PendingStalePulls.TryAdd(localPath, 0))
            return;

        Platform.PullFile(device, androidPath, localPath, completed =>
        {
            PendingStalePulls.TryRemove(localPath, out _);

            if (!completed)
                return;

            // Still empty on the device: dropped, so the photo pulled in its place isn't overwritten next time
            if (File.Exists(localPath) && new FileInfo(localPath).Length == 0)
            {
                File.Delete(localPath);
                return;
            }

            long? size = File.Exists(localPath) ? new FileInfo(localPath).Length : null;
            UpdateThumbnailInfo(device.SerialNumber, id, fileSize: size);
        });
    }

    private static MediaResolution? ReadImageResolution(string filePath)
    {
        try
        {
            return Platform.ReadImageSize(filePath);
        }
        catch
        {
            return null;
        }
    }

    private static string? GetLocalThumbPath(LogicalDeviceViewModel device)
    {
        if (GetDeviceThumbsInfo(device.SerialNumber) is not DeviceThumbnailInfo deviceInfo)
            return null;

        if (!deviceInfo.HasThumbnailSupport)
            return null;

        if (!string.IsNullOrEmpty(deviceInfo.LocalThumbnailDir))
            return deviceInfo.LocalThumbnailDir;

        lock (GetDeviceLoadLock(deviceInfo.DeviceId))
        {
            // Only the first row starts the pull
            var current = GetCachedDeviceInfo(deviceInfo.DeviceId);
            if (!string.IsNullOrEmpty(current.LocalThumbnailDir))
                return current.LocalThumbnailDir;

            deviceInfo = SetDeviceLocalDir(current);

            UpdateCache(deviceInfo);
            PullThumbnails(deviceInfo);

            return deviceInfo.LocalThumbnailDir;
        }
    }

    private static DeviceThumbnailInfo SetDeviceLocalDir(DeviceThumbnailInfo deviceInfo)
    {
        var deviceDir = Path.Combine(Platform.AppDataPath, deviceInfo.DeviceId);
        deviceInfo.LocalThumbnailDir = Path.Combine(deviceDir, Path.GetFileName(deviceInfo.DevicePicturesThumbnailDir));

        return deviceInfo;
    }

    /// <param name="modifiedAfter">The last sync time: thumbnails older than it are already pulled, so only newer ones are listed.</param>
    private static void PullThumbnails(DeviceThumbnailInfo deviceInfo, long? modifiedAfter = null)
    {
        if (!deviceInfo.HasThumbnailSupport)
            return;

        if (FindDevice(deviceInfo.DeviceId) is not { } device)
            return;

        ThumbnailProgressChanged?.Invoke(ThumbnailStep.CheckingUpdates, true);

        List<string> filesToReplace = [];

        if (Directory.Exists(deviceInfo.LocalThumbnailDir) && deviceInfo.ThumbnailPathCache is { Count: > 1 } cache)
        {
            var parent = PathHelper.GetParentPath(deviceInfo.LocalThumbnailDir);
            filesToReplace = [.. cache.Where(kvp => kvp.Value.LastUpdate != DateTime.MinValue && kvp.Value.IsOverdue).Select(thumb => Path.Combine(parent, thumb.Value.Id))];
        }
        else
        {
            Directory.CreateDirectory(deviceInfo.LocalThumbnailDir);

            // Nothing pulled yet, whatever the sync time says
            modifiedAfter = null;
        }

        // Overdue thumbnails are older than the sync time, so only a full listing finds them
        if (filesToReplace.Count > 0)
            modifiedAfter = null;

        List<string> folders;
        if (deviceInfo.DeviceImageThumbnailDirs.Length > 0)
            folders = [.. deviceInfo.DeviceImageThumbnailDirs];
        else
            folders = [deviceInfo.DevicePicturesThumbnailDir];

        if (deviceInfo.DeviceMoviesThumbnailDir is not null)
            folders.Add(deviceInfo.DeviceMoviesThumbnailDir);

        folders.RemoveAll(string.IsNullOrEmpty);

        var deviceDir = PathHelper.GetParentPath(deviceInfo.LocalThumbnailDir);

        Task.Run(() =>
        {
            var token = CoreData.GetDeviceToken();
            if (token.IsCancellationRequested)
            {
                ThumbnailProgressChanged?.Invoke(ThumbnailStep.CheckingUpdates, false);
                return;
            }

            int completedFiles = 0;
            int totalFiles = 0;

            void started(int total)
            {
                Volatile.Write(ref totalFiles, total);
                ThumbnailProgressChanged?.Invoke(ThumbnailStep.Pulling, true);
                ThumbnailProgressChanged?.Invoke(ThumbnailStep.CheckingUpdates, false);
                ThumbnailPullingProgressUpdated?.Invoke(0, total);
            }

            void fileDone(string androidPath)
            {
                UpdateThumbnailInfo(deviceInfo.DeviceId, PathHelper.GetFullName(androidPath));
                ThumbnailPullingProgressUpdated?.Invoke(Interlocked.Increment(ref completedFiles), Volatile.Read(ref totalFiles));
            }

            // Called however the pulls end, so one failure doesn't leave the progress showing
            void finished(bool allCompleted)
            {
                ThumbnailProgressChanged?.Invoke(ThumbnailStep.Pulling, false);

                // A failed pull would be skipped by the next listing, which starts at the sync time
                if (allCompleted)
                    CommitMediaSync(deviceInfo.DeviceId);
            }

            var count = Platform.PullFolders(device, deviceDir, filesToReplace, modifiedAfter, folders, started, fileDone, finished);

            ThumbnailProgressChanged?.Invoke(ThumbnailStep.CheckingUpdates, false);

            // A navigation cut the listing short - it may have missed thumbnails, so the sync time stays
            if (count < 0 || token.IsCancellationRequested)
                return;

            if (count == 0)
            {
                CommitMediaSync(deviceInfo.DeviceId);
                return;
            }

            DeviceThumbsToCsv(GetDeviceThumbsInfo(deviceInfo.DeviceId));
        });
    }

    internal static IEnumerable<KeyValuePair<string, ThumbnailInfo>> ParseThumbnailMap(string stdout, MediaType type)
    {
        Regex re = type switch
        {
            MediaType.images => RE_IMAGE_METADATA(),
            MediaType.video => RE_VIDEO_METADATA(),
            _ => throw new NotSupportedException($"Unsupported media type: {type}"),
        };

        foreach (Match match in re.Matches(stdout))
        {
            if (!match.Success)
                continue;

            var path = match.Groups["Path"].Value.TrimEnd();
            var resX = match.Groups["ResX"];
            var resY = match.Groups["ResY"];
            
            MediaResolution? resolution = null;
            if (resX.Success && resY.Success)
            {
                resolution = new(double.Parse(resX.Value), double.Parse(resY.Value));
            }

            var dur = match.Groups["Dur"]?.Value;
            TimeSpan? duration = string.IsNullOrEmpty(dur)
                ? null
                : TimeSpan.FromMilliseconds(int.Parse(dur));
            
            var fNum = double.TryParse(match.Groups["fNum"]?.Value, out double f) ? f : (double?)null;
            var iso = int.TryParse(match.Groups["ISO"]?.Value, out int i) ? i : (int?)null;
            var exposure = double.TryParse(match.Groups["Exposure"]?.Value, out double e) ? e : (double?)null;
            var bitrate = int.TryParse(match.Groups["Bitrate"]?.Value, out int b) ? b : (int?)null;

            yield return new(path, new($"{match.Groups["ID"].Value}.jpg", type, resolution, duration, DateTime.MinValue, ".thumbnails", fNum, iso, exposure, bitrate));
        }
    }

    private static string GetThumbsFromDevice(DeviceThumbnailInfo info, MediaType media, long? since, CancellationToken cancellationToken)
    {
        string[] args =
        [
            "query",
            "--uri", $"content://media/external/{media}/media",
            "--projection", $"_id:_data:resolution:{(media is MediaType.images ? "f_number:iso:exposure_time" : "duration:bitrate")}",
        ];

        // date_added too: a file pushed with its original date has an old date_modified
        if (since is long time)
            args = [.. args, "--where", $"'date_added>{time} OR date_modified>{time}'"];

        AdbService.ExecuteDeviceAdbShellCommand(info.PhysicalId, "content", out string stdout, out _, cancellationToken, args);

        return stdout;
    }
}

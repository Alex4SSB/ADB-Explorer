namespace ADB_Explorer.Services;

public static partial class ThumbnailStore
{
    private const string CUSTOM_PHOTOS_SUBFOLDER = "CustomThumbs";

    /// <summary>
    /// Registers an image as the custom thumbnail of a just-created file, without pulling it from the device
    /// (the file was just pushed from this same image). <paramref name="writeImage"/> saves the image to the
    /// path it's given and returns its pixel size.
    /// </summary>
    public static void SeedCustomThumbnail(LogicalDeviceViewModel device, FileClassBase file, Func<string, MediaResolution> writeImage)
    {
        if (CoreData.Settings.ThumbsMode is AppSettingsBase.ThumbnailMode.Off || CoreData.Settings.MaxCustomThumbWeight <= 0)
            return;

        var deviceInfo = GetCachedDeviceInfo(device.SerialNumber);
        if (string.IsNullOrEmpty(deviceInfo.DeviceId) || deviceInfo.ThumbnailPathCache is null)
            return;

        var targetDir = Path.Combine(Platform.AppDataPath, deviceInfo.DeviceId, CUSTOM_PHOTOS_SUBFOLDER);
        Directory.CreateDirectory(targetDir);

        string thumbId;
        lock (GetDeviceCsvLock(deviceInfo.DeviceId))
        {
            deviceInfo = GetCachedDeviceInfo(device.SerialNumber);
            if (deviceInfo.ThumbnailPathCache is null)
                return;

            thumbId = NewCustomThumbId(file, useOriginalExtension: true);
            RegisterCustomThumbCacheEntry(deviceInfo.ThumbnailPathCache, file, thumbId);
            UpdateCache(deviceInfo);
            WriteThumbsCacheToCsvFile(deviceInfo.DeviceId, deviceInfo.ThumbnailPathCache);
        }

        var localFile = Path.Combine(targetDir, thumbId);
        var resolution = writeImage(localFile);
        var fileSize = new FileInfo(localFile).Length;

        MarkCustomThumbnailReady(device.SerialNumber, file, thumbId, resolution, fileSize);
    }

    /// <summary>Blocks a concurrent <see cref="TryPullCustomThumbnail"/> from racing an in-flight push.</summary>
    public static bool TryReserveCustomThumbnailSeed(string serialNumber, FileClassBase file)
    {
        var pullKey = $"{serialNumber}|{file.ParsedFullPath}";

        lock (PendingCustomPullsLock)
            return PendingCustomPulls.Add(pullKey);
    }

    public static void ReleaseCustomThumbnailSeed(string serialNumber, FileClassBase file)
    {
        var pullKey = $"{serialNumber}|{file.ParsedFullPath}";

        lock (PendingCustomPullsLock)
            PendingCustomPulls.Remove(pullKey);
    }

    /// <summary>
    /// Android creates thumbnail files empty and fills them later (seen on an API 36 emulator);
    /// an empty copy is no thumbnail, so the photo itself is pulled instead.
    /// </summary>
    internal static bool HasLocalImage(string localFile)
        => File.Exists(localFile) && new FileInfo(localFile).Length > 0;

    public static bool IsCustomThumbnailCandidate(FileClassBase file) =>
        CoreData.Settings.ThumbsMode is not AppSettingsBase.ThumbnailMode.Off
        && file.Type is AbstractFile.FileType.File
        && CoreData.Settings.MaxCustomThumbWeight > 0
        && file.Size is long size
        && size <= (long)CoreData.Settings.MaxCustomThumbWeight * 1024
        && (AdbExplorerConst.COMMON_PHOTO_EXT.Contains(file.Extension, StringComparer.InvariantCultureIgnoreCase)
            || Platform.CanDecodeImage(file.Extension));

    private static readonly HashSet<string> PendingCustomPulls = [];

    private static readonly Lock PendingCustomPullsLock = new();

    private static readonly Lock CustomPullScheduleLock = new();

    private static readonly Queue<(string PullKey, Action StartPull)> CustomPullQueue = new();

    private static int _customPullsInFlight;

    /// <summary>
    /// Called when a thumbnail was requested but not found locally. Handles two cases:
    /// <list type="bullet">
    /// <item>A custom thumbnail whose local file is gone — pulls the photo again under its ID.</item>
    /// <item>No local image yet (not cached, or the device's thumbnail is missing or empty) — pulls the photo into <see cref="CUSTOM_PHOTOS_SUBFOLDER"/> with a timestamp-based name.</item>
    /// </list>
    /// Fires <see cref="ThumbnailUpdated"/> upon completion so the caller can reload.
    /// </summary>
    public static void TryPullCustomThumbnail(LogicalDeviceViewModel device, FileClassBase file)
    {
        if (!IsCustomThumbnailCandidate(file))
            return;

        if (GetDeviceThumbsInfo(device.SerialNumber) is not DeviceThumbnailInfo deviceInfo)
            return;

        UpdateDeviceCache(deviceInfo);

        deviceInfo = GetCachedDeviceInfo(device.SerialNumber);
        if (string.IsNullOrEmpty(deviceInfo.DeviceId) || deviceInfo.ThumbnailPathCache is null)
            return;

        var filePath = file.ParsedFullPath;
        var pullKey = $"{device.SerialNumber}|{filePath}";

        lock (PendingCustomPullsLock)
        {
            if (!PendingCustomPulls.Add(pullKey))
                return;
        }

        // Archive members: extract on device → sync-pull into CustomThumbs (no shell-stdout transfer).
        if (ArchivePath.TryParse(file.FullPath, out var archivePath, out var internalPath, device.ID)
            && !string.IsNullOrEmpty(internalPath))
        {
            QueueArchiveMemberThumbnailPull(pullKey, device, file, archivePath, internalPath, deviceInfo);
            return;
        }

        // An entry with only the file's data has no thumbnail to pull under its ID
        if ((deviceInfo.ThumbnailPathCache.TryGetValue(filePath, out var cachedInfo)
            || (file.FullPath != filePath && deviceInfo.ThumbnailPathCache.TryGetValue(file.FullPath, out cachedInfo)))
            && !cachedInfo.IsInfoOnly)
        {
            var localDir = string.IsNullOrEmpty(cachedInfo.LocalFolder)
                ? GetLocalThumbPath(device)
                : Path.Combine(Platform.AppDataPath, deviceInfo.DeviceId, cachedInfo.LocalFolder);

            if (localDir is null)
            {
                CancelCustomPull(pullKey);
                return;
            }

            var localFile = Path.Combine(localDir, cachedInfo.Id);
            if (HasLocalImage(localFile))
            {
                CancelCustomPull(pullKey);
                var resolution = cachedInfo.Resolution ?? ReadImageResolution(localFile);
                long? fileSize = new FileInfo(localFile).Length;
                MarkCustomThumbnailReady(device.SerialNumber, file, cachedInfo.Id, resolution, fileSize);
                return;
            }

            // A device thumbnail missing or empty: the photo goes to its own custom file below, as the
            // thumbnail sync writes the device's (maybe still empty) copy under the DB ID
            if (cachedInfo.LocalFolder == CUSTOM_PHOTOS_SUBFOLDER)
            {
                QueueSyncPullToLocal(pullKey, file, localFile, device, cachedInfo.Id, cachedInfo.Resolution);
                return;
            }
        }

        deviceInfo = GetCachedDeviceInfo(device.SerialNumber);
        if (string.IsNullOrEmpty(deviceInfo.DeviceId))
        {
            CancelCustomPull(pullKey);
            return;
        }

        string newId;
        var targetDir = Path.Combine(Platform.AppDataPath, deviceInfo.DeviceId, CUSTOM_PHOTOS_SUBFOLDER);
        lock (GetDeviceCsvLock(deviceInfo.DeviceId))
        {
            deviceInfo = GetCachedDeviceInfo(device.SerialNumber);
            if (deviceInfo.ThumbnailPathCache is null)
            {
                CancelCustomPull(pullKey);
                return;
            }

            if (deviceInfo.ThumbnailPathCache.TryGetValue(filePath, out var raced) && !raced.IsInfoOnly
                && GetLocalThumbFilePath(deviceInfo, raced) is { } racedFile && HasLocalImage(racedFile))
            {
                CancelCustomPull(pullKey);
                return;
            }

            Directory.CreateDirectory(targetDir);
            newId = NewCustomThumbId(file, useOriginalExtension: true);

            RegisterCustomThumbCacheEntry(deviceInfo.ThumbnailPathCache, file, newId);
            UpdateCache(deviceInfo);
            WriteThumbsCacheToCsvFile(deviceInfo.DeviceId, deviceInfo.ThumbnailPathCache);
        }

        QueueSyncPullToLocal(pullKey, file, Path.Combine(targetDir, newId), device, newId, knownResolution: null);
    }

    /// <summary>
    /// Extract archive member to device temp, sync-pull into <see cref="CUSTOM_PHOTOS_SUBFOLDER"/>, register cache, notify.
    /// </summary>
    private static void QueueArchiveMemberThumbnailPull(
        string pullKey,
        LogicalDeviceViewModel device,
        FileClassBase file,
        string archivePath,
        string internalPath,
        DeviceThumbnailInfo deviceInfo)
    {
        string thumbId;
        var targetDir = Path.Combine(Platform.AppDataPath, deviceInfo.DeviceId, CUSTOM_PHOTOS_SUBFOLDER);

        lock (GetDeviceCsvLock(deviceInfo.DeviceId))
        {
            deviceInfo = GetCachedDeviceInfo(device.SerialNumber);
            if (deviceInfo.ThumbnailPathCache is null)
            {
                CancelCustomPull(pullKey);
                return;
            }

            if ((deviceInfo.ThumbnailPathCache.TryGetValue(file.FullPath, out var existing)
                || deviceInfo.ThumbnailPathCache.TryGetValue(file.ParsedFullPath, out existing))
                && !existing.IsInfoOnly)
            {
                thumbId = existing.Id;
                var existingLocal = Path.Combine(targetDir, thumbId);
                if (HasLocalImage(existingLocal))
                {
                    CancelCustomPull(pullKey);
                    MarkCustomThumbnailReady(
                        device.SerialNumber,
                        file,
                        thumbId,
                        existing.Resolution ?? ReadImageResolution(existingLocal),
                        new FileInfo(existingLocal).Length);

                    return;
                }
            }
            else
            {
                thumbId = NewCustomThumbId(file, useOriginalExtension: true);
                RegisterCustomThumbCacheEntry(deviceInfo.ThumbnailPathCache, file, thumbId);
                UpdateCache(deviceInfo);
                WriteThumbsCacheToCsvFile(deviceInfo.DeviceId, deviceInfo.ThumbnailPathCache);
            }
        }

        var localFile = Path.Combine(targetDir, thumbId);
        QueueCustomPull(pullKey, () =>
        {
            var succeeded = false;
            try
            {
                Directory.CreateDirectory(targetDir);

                if (!Platform.PullArchiveMember(device, archivePath, internalPath, localFile)
                    || !File.Exists(localFile) || new FileInfo(localFile).Length == 0)
                    return;

                MarkCustomThumbnailReady(
                    device.SerialNumber,
                    file,
                    thumbId,
                    ReadImageResolution(localFile),
                    new FileInfo(localFile).Length);

                succeeded = true;
            }
            catch (Exception e)
            {
#if !DEPLOY
                DebugLog.PrintLine($"Archive custom thumbnail pull failed: {e.Message}");
#endif
                try { if (File.Exists(localFile)) File.Delete(localFile); } catch { /* ignore */ }
            }
            finally
            {
                CompleteCustomPull(pullKey);
                if (!succeeded)
                    CustomThumbnailFailed?.Invoke(file);
            }
        });
    }

    private static string NewCustomThumbId(FileClassBase file, bool useOriginalExtension)
    {
        var noExt = file.NoExtName;
        var prefix = noExt[^Math.Min(5, noExt.Length)..];
        var ext = useOriginalExtension && !string.IsNullOrEmpty(file.Extension)
            ? file.Extension
            : ".jpg";

        return $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{prefix}{ext}";
    }

    private static void RegisterCustomThumbCacheEntry(Dictionary<string, ThumbnailInfo> cache, FileClassBase file, string thumbId)
    {
        var entry = new ThumbnailInfo(thumbId, MediaType.images, null, null, DateTime.MinValue, CUSTOM_PHOTOS_SUBFOLDER);

        // Keeps the data read when the file was pushed
        if (cache.TryGetValue(file.FullPath, out var existing) && existing.IsInfoOnly)
            entry = entry.WithMediaInfo(existing);

        cache[file.FullPath] = entry;
        if (!string.Equals(file.ParsedFullPath, file.FullPath, StringComparison.Ordinal))
            cache[file.ParsedFullPath] = entry;
    }

    /// <summary>
    /// Writes resolution/size into the cache for both FullPath and ParsedFullPath, then fires <see cref="ThumbnailUpdated"/>.
    /// </summary>
    private static void MarkCustomThumbnailReady(
        string serialNumber,
        FileClassBase file,
        string thumbId,
        MediaResolution? resolution,
        long? fileSize)
    {
        var deviceInfo = GetCachedDeviceInfo(serialNumber);
        if (string.IsNullOrEmpty(deviceInfo.DeviceId) || deviceInfo.ThumbnailPathCache is null)
            return;

        // Update \ Insert
        void upsert(string key)
        {
            if (string.IsNullOrEmpty(key))
                return;

            if (deviceInfo.ThumbnailPathCache.TryGetValue(key, out var existing) && existing.Id == thumbId)
            {
                deviceInfo.ThumbnailPathCache[key] = existing with
                {
                    LastUpdate = DateTime.Now,
                    Resolution = resolution ?? existing.Resolution,
                    FileSize = fileSize ?? existing.FileSize,
                };
            }
            else
            {
                deviceInfo.ThumbnailPathCache[key] = new ThumbnailInfo(
                    thumbId,
                    MediaType.images,
                    resolution,
                    null,
                    DateTime.Now,
                    CUSTOM_PHOTOS_SUBFOLDER,
                    FileSize: fileSize);
            }
        }

        upsert(file.FullPath);
        if (!string.Equals(file.ParsedFullPath, file.FullPath, StringComparison.Ordinal))
            upsert(file.ParsedFullPath);

        UpdateCache(deviceInfo);
        lock (GetDeviceCsvLock(deviceInfo.DeviceId))
            WriteThumbsCacheToCsvFile(deviceInfo.DeviceId, deviceInfo.ThumbnailPathCache);

        ThumbnailUpdated?.Invoke(serialNumber, file.FullPath);
        if (!string.Equals(file.ParsedFullPath, file.FullPath, StringComparison.Ordinal))
            ThumbnailUpdated?.Invoke(serialNumber, file.ParsedFullPath);
    }

    private static void QueueSyncPullToLocal(
        string pullKey,
        FileClassBase file,
        string localFile,
        LogicalDeviceViewModel device,
        string thumbId,
        MediaResolution? knownResolution)
    {
        var androidPath = file.FullPath;

        QueueCustomPull(pullKey, () =>
        {
            Platform.PullFile(device, androidPath, localFile, completed =>
            {
                if (completed)
                {
                    var resolution = knownResolution ?? ReadImageResolution(localFile);
                    long? pulledSize = File.Exists(localFile) ? new FileInfo(localFile).Length : null;
                    MarkCustomThumbnailReady(device.SerialNumber, file, thumbId, resolution, pulledSize);
                    CompleteCustomPull(pullKey);
                }
                else
                {
                    CompleteCustomPull(pullKey);
                    CustomThumbnailFailed?.Invoke(file);
                }
            });
        });
    }

    private static void QueueCustomPull(string pullKey, Action startPull)
    {
        lock (CustomPullScheduleLock)
        {
            CustomPullQueue.Enqueue((pullKey, startPull));
            TryStartNextCustomPull();
        }
    }

    private static void TryStartNextCustomPull()
    {
        var max = CoreData.Settings.ThumbAndIconConcurrency;
        while (_customPullsInFlight < max && CustomPullQueue.Count > 0)
        {
            var (pullKey, startPull) = CustomPullQueue.Dequeue();
            if (!IsPendingCustomPull(pullKey))
                continue;

            _customPullsInFlight++;
            _ = Task.Run(() => RunCustomPull(pullKey, startPull));
        }
    }

    private static void RunCustomPull(string pullKey, Action startPull)
    {
        try
        {
            if (!IsPendingCustomPull(pullKey))
            {
                CustomPullCompleted();
                return;
            }

            if (!IsPendingCustomPull(pullKey) || CoreData.GetDeviceToken().IsCancellationRequested)
            {
                CompleteCustomPull(pullKey);
                return;
            }

            startPull();
        }
        catch
        {
            CompleteCustomPull(pullKey);
        }
    }

    /// <summary>Whether a custom thumbnail pull of this device path is queued or running.</summary>
    public static bool IsPendingCustomPull(string serialNumber, string filePath) => IsPendingCustomPull($"{serialNumber}|{filePath}");

    private static bool IsPendingCustomPull(string pullKey)
    {
        lock (PendingCustomPullsLock)
            return PendingCustomPulls.Contains(pullKey);
    }

    private static void CustomPullCompleted()
    {
        lock (CustomPullScheduleLock)
        {
            if (_customPullsInFlight > 0)
                _customPullsInFlight--;
            TryStartNextCustomPull();
        }
    }

    private static void CancelCustomPull(string pullKey)
    {
        lock (PendingCustomPullsLock)
            PendingCustomPulls.Remove(pullKey);
    }

    private static void CompleteCustomPull(string pullKey)
    {
        CancelCustomPull(pullKey);
        CustomPullCompleted();
    }
}

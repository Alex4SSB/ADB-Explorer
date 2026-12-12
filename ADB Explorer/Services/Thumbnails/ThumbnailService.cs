namespace ADB_Explorer.Services;

/// <summary>
/// The Windows app's side of thumbnails: decoding the cached images of the shared <see cref="ThumbnailStore"/>,
/// the details pane's loads, and images that come with pushed files.
/// </summary>
public static partial class ThumbnailService
{
    static ThumbnailService()
    {
        ThumbnailStore.CustomThumbnailFailed += file =>
        {
            if (file is FileClass fileClass)
                NotifyPaneThumbnailUnavailable(fileClass);
        };
    }

    public const int ContentIconPixelSize = ThumbnailStore.ContentIconPixelSize;

    public static int GetPixelSize(ThumbnailSize size) => ThumbnailStore.GetPixelSize(size);

    public static bool IsIconLayout(ThumbnailSize size) => ThumbnailStore.IsIconLayout(size);

    /// <inheritdoc cref="ThumbnailStore.ThumbnailProgressChanged"/>
    public static event Action<ThumbnailStep, bool>? ThumbnailProgressChanged
    {
        add => ThumbnailStore.ThumbnailProgressChanged += value;
        remove => ThumbnailStore.ThumbnailProgressChanged -= value;
    }

    /// <inheritdoc cref="ThumbnailStore.ThumbnailPullingProgressUpdated"/>
    public static event Action<int, int>? ThumbnailPullingProgressUpdated
    {
        add => ThumbnailStore.ThumbnailPullingProgressUpdated += value;
        remove => ThumbnailStore.ThumbnailPullingProgressUpdated -= value;
    }

    /// <inheritdoc cref="ThumbnailStore.ThumbnailUpdated"/>
    public static event Action<string, string>? ThumbnailUpdated
    {
        add => ThumbnailStore.ThumbnailUpdated += value;
        remove => ThumbnailStore.ThumbnailUpdated -= value;
    }

    /// <inheritdoc cref="ThumbnailStore.DeviceCacheMerged"/>
    public static event Action<string>? DeviceCacheMerged
    {
        add => ThumbnailStore.DeviceCacheMerged += value;
        remove => ThumbnailStore.DeviceCacheMerged -= value;
    }

    public record struct Thumbnail(BitmapSource? Image, ThumbnailInfo Info);

    public static void StopLoading() => ThumbnailStore.StopLoading();

    public static bool ForceLoad(LogicalDeviceViewModel device) => ThumbnailStore.ForceLoad(device);

    public static bool IsInitialized(string serialNumber) => ThumbnailStore.IsInitialized(serialNumber);

    public static void SaveAllThumbsToCsv() => ThumbnailStore.SaveAllThumbsToCsv();

    public static bool IsCustomThumbnailCandidate(FileClass file) => ThumbnailStore.IsCustomThumbnailCandidate(file);

    public static void TryPullCustomThumbnail(LogicalDeviceViewModel device, FileClass file) => ThumbnailStore.TryPullCustomThumbnail(device, file);

    public static bool TryReserveCustomThumbnailSeed(string serialNumber, FileClass file) => ThumbnailStore.TryReserveCustomThumbnailSeed(serialNumber, file);

    public static void ReleaseCustomThumbnailSeed(string serialNumber, FileClass file) => ThumbnailStore.ReleaseCustomThumbnailSeed(serialNumber, file);

    private static bool IsPendingCustomPull(string serialNumber, string filePath) => ThumbnailStore.IsPendingCustomPull(serialNumber, filePath);

    /// <param name="loadCache">False on the UI thread, which must not wait for the device's media database.</param>
    public static Thumbnail? LoadThumbnail(LogicalDeviceViewModel device, FileClass file, ThumbnailSize size, bool scaleWithDpi = true, bool loadCache = true)
    {
        var thumbnail = LoadThumbnail(device, file.ParsedFullPath, size, scaleWithDpi, loadCache);
        if (thumbnail?.Image is not null || file.FullPath == file.ParsedFullPath)
            return thumbnail;

        return LoadThumbnail(device, file.FullPath, size, scaleWithDpi, loadCache) ?? thumbnail;
    }

    public static Thumbnail? LoadThumbnail(LogicalDeviceViewModel device, string filePath, ThumbnailSize size, bool scaleWithDpi = true, bool loadCache = true)
    {
        if (ThumbnailStore.Find(device, filePath, loadCache) is not { } found)
            return null;

        if (found.LocalFile is not { } fullPath)
            return new(null, found.Info);

        try
        {
            var pixelSize = GetPixelSize(size);
            int decodePixelWidth;
            if (Data.RuntimeSettings.MainWindowScalingFactor > 0)
                decodePixelWidth = (int)Math.Ceiling(pixelSize / Data.RuntimeSettings.MainWindowScalingFactor);
            else
                decodePixelWidth = pixelSize * 2;

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bitmapImage = new BitmapImage();
            bitmapImage.BeginInit();
            bitmapImage.StreamSource = stream;
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.DecodePixelWidth = scaleWithDpi ? decodePixelWidth : pixelSize;
            bitmapImage.EndInit();
            bitmapImage.Freeze();

            var info = found.Info;
            if (!info.Resolution.HasValue)
                info = ThumbnailStore.ReportResolution(device, filePath, info, new(bitmapImage.PixelWidth, bitmapImage.PixelHeight));

            return new(bitmapImage, info);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Downscales <paramref name="source"/> so neither dimension exceeds <paramref name="maxDimension"/>,
    /// preserving aspect ratio. Returns the (frozen) source unchanged if it already fits.
    /// </summary>
    public static BitmapSource CreateScaledPreview(BitmapSource source, int maxDimension)
    {
        var largestSide = Math.Max(source.PixelWidth, source.PixelHeight);
        if (largestSide <= maxDimension)
        {
            if (source.CanFreeze && !source.IsFrozen)
                source.Freeze();

            return source;
        }

        var scale = (double)maxDimension / largestSide;
        var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        scaled.Freeze();

        return scaled;
    }

    /// <summary>
    /// Registers <paramref name="image"/> as the custom thumbnail for a just-created file, without
    /// pulling it from the device (the file was just pushed from this same image).
    /// </summary>
    public static void SeedCustomThumbnail(LogicalDeviceViewModel device, FileClass file, BitmapSource image)
    {
        ThumbnailStore.SeedCustomThumbnail(device, file, localFile =>
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));

            using (var fs = new FileStream(localFile, FileMode.Create, FileAccess.Write, FileShare.Read))
                encoder.Save(fs);

            return new(image.PixelWidth, image.PixelHeight);
        });
    }

    // Images that came with files pushed from these Windows paths (the new Outlook's thumbnails), seeded once they're on the device
    private static readonly ConcurrentDictionary<string, BitmapSource> PushThumbnails = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Uses <paramref name="image"/> as the thumbnail of the file pushed from <paramref name="windowsPath"/>, once it's pushed.</summary>
    public static void RegisterPushThumbnail(string windowsPath, BitmapSource image) => PushThumbnails[windowsPath] = image;

    public static BitmapSource? TakePushThumbnail(string windowsPath) => PushThumbnails.TryRemove(windowsPath, out var image) ? image : null;

    /// <summary>Seeds the thumbnail registered for <paramref name="source"/> as that of <paramref name="target"/>, just pushed from it.</summary>
    public static void SeedPushThumbnail(LogicalDeviceViewModel device, SyncFile source, SyncFile target)
    {
        if (source.IsDirectory || TakePushThumbnail(source.FullPath) is not { } thumbnail)
            return;

        try
        {
            var image = ChoosePushThumbnail(source.FullPath, thumbnail, (long)Data.Settings.MaxCustomThumbWeight * 1024);
            SeedCustomThumbnail(device, new FileClass(target), image);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        { }
    }

    /// <summary>
    /// The photo at <paramref name="windowsPath"/> itself when it weighs no more than a custom thumbnail may
    /// (as it would be pulled for one), otherwise <paramref name="thumbnail"/>.
    /// </summary>
    internal static BitmapSource ChoosePushThumbnail(string windowsPath, BitmapSource thumbnail, long maxBytes)
    {
        try
        {
            if (new FileInfo(windowsPath).Length > maxBytes)
                return thumbnail;

            var photo = new BitmapImage();
            photo.BeginInit();
            photo.CacheOption = BitmapCacheOption.OnLoad;
            photo.UriSource = new Uri(windowsPath);
            photo.EndInit();
            photo.Freeze();

            return photo;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return thumbnail;
        }
    }

    /// <summary>Drops the thumbnails of files under <paramref name="folder"/> that weren't pushed, as it's being removed.</summary>
    public static void ForgetPushThumbnails(string folder)
    {
        foreach (var path in PushThumbnails.Keys.Where(path => path.StartsWith(folder.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase)))
            PushThumbnails.TryRemove(path, out _);
    }
}

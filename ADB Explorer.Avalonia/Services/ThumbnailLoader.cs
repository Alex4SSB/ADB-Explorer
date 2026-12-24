using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// Loads a row's thumbnail from the shared <see cref="ThumbnailStore"/>, as the Windows app's FileIconViewModel does:
/// the device's own thumbnail, else a custom one pulled from the photo, and again when the store reports it changed.
/// Only realized rows ask, and the store limits custom pulls to <c>ThumbAndIconConcurrency</c>.
/// </summary>
public static class ThumbnailLoader
{
    /// <summary>Decoded at twice the shown size, so it stays sharp on scaled screens.</summary>
    private const int Supersample = 2;

    public static bool IsEnabled => CoreData.Settings.ThumbsMode is not AppSettingsBase.ThumbnailMode.Off;

    /// <summary>Loads the device's thumbnails ahead of the views when the mode asks for it now, as the Windows app does.</summary>
    public static void Preload(LogicalDeviceViewModel device, AppSettingsBase.ThumbnailMode when)
    {
        if (CoreData.Settings.ThumbsMode != when || ThumbnailStore.IsInitialized(device.SerialNumber))
            return;

        Task.Run(() => ThumbnailStore.ForceLoad(device));
    }

    public static void Request(FileItem item, ThumbnailSize size)
    {
        var slot = item.Thumb;
        // An app's icon comes from its APK (PackageIconView), not from device thumbnails
        if (!IsEnabled || item.Package is not null || item.File is not { Type: AbstractFile.FileType.File } file || item.IsTemp)
            return;

        if (slot.Image is not null && slot.LoadedSize >= size)
        {
            ImageBudget.Thumbnails.Touch(slot);
            return;
        }

        if (slot.LoadingSize >= size)
            return;

        Cancel(slot);
        slot.LoadingSize = size;

        if (CoreData.GetActiveDevice() is not { } device)
            return;

        var useCustomThumbs = CoreData.Settings.MaxCustomThumbWeight > 0;
        var serialNumber = device.SerialNumber;
        var cts = new CancellationTokenSource();
        slot.Cts = cts;
        var token = cts.Token;

        slot.UpdatedHandler = (updatedDeviceId, updatedFilePath) =>
        {
            if (updatedDeviceId != serialNumber || (updatedFilePath != file.ParsedFullPath && updatedFilePath != file.FullPath))
                return;

            ThumbnailStore.RunTileLoad(() =>
            {
                if (token.IsCancellationRequested)
                    return;

                if (Load(device, file, size, out _) is not { } loaded)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!token.IsCancellationRequested)
                            slot.LoadingSize = slot.LoadedSize;
                    }, DispatcherPriority.Background);

                    return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (!token.IsCancellationRequested)
                        Apply(slot, loaded, size);
                }, DispatcherPriority.Background);
            }, token);
        };

        ThumbnailStore.ThumbnailUpdated += slot.UpdatedHandler;

        ThumbnailStore.RunTileLoad(() =>
        {
            if (token.IsCancellationRequested)
                return;

            if (!ThumbnailStore.IsInitialized(serialNumber))
                ThumbnailStore.ForceLoad(device);

            if (token.IsCancellationRequested)
                return;

            var loaded = Load(device, file, size, out var pulling);

            var requestedCustom = useCustomThumbs && ThumbnailStore.IsCustomThumbnailCandidate(file);
            if (loaded is null && requestedCustom)
            {
                ThumbnailStore.TryPullCustomThumbnail(device, file);
                loaded = Load(device, file, size, out _);
            }

            // The store pulls a missing device thumbnail in the background and reports it through the handler
            var waiting = requestedCustom || pulling;

            if (token.IsCancellationRequested)
                return;

            Dispatcher.UIThread.Post(() =>
            {
                if (token.IsCancellationRequested)
                    return;

                if (loaded is { } thumb)
                    Apply(slot, thumb, size);
                else if (!waiting)
                    Cancel(slot);
                else
                    slot.LoadingSize = slot.LoadedSize; // waits for the pull through the handler
            }, DispatcherPriority.Background);
        }, token);
    }

    /// <summary>Shows a local picture as the thumbnail of an item that isn't on the device yet.</summary>
    public static void ShowPreview(FileItem item, string path)
    {
        if (!IsEnabled || Decode(path, ThumbnailStore.GetPixelSize(ThumbnailSize.ExtraLarge) * Supersample) is not { } bitmap)
            return;

        Apply(item.Thumb, (bitmap, default), ThumbnailSize.ExtraLarge);
    }

    /// <summary>A local picture's size, from its header; zero when it isn't one.</summary>
    public static MediaResolution ResolutionOf(string path)
    {
        using var codec = SKCodec.Create(path);

        return codec is null ? default : new(codec.Info.Width, codec.Info.Height);
    }

    /// <summary>Stops a load, e.g. when its row leaves the view; the next request starts it again.</summary>
    public static void Cancel(ThumbnailSlot slot)
    {
        if (slot.UpdatedHandler is not null)
        {
            ThumbnailStore.ThumbnailUpdated -= slot.UpdatedHandler;
            slot.UpdatedHandler = null;
        }

        slot.Cts?.Cancel();
        slot.Cts?.Dispose();
        slot.Cts = null;

        slot.LoadingSize = slot.LoadedSize;
    }

    private static void Apply(ThumbnailSlot slot, (Bitmap Image, ThumbnailInfo Info) thumb, ThumbnailSize size)
    {
        Cancel(slot);

        // Set first: the view redraws when the image changes, and reads it then
        slot.IsVideo = thumb.Info.Type is MediaType.video;
        slot.Info = thumb.Info;
        slot.Image = thumb.Image;
        slot.LoadedSize = size;
        slot.LoadingSize = size;
        ImageBudget.Thumbnails.Add(slot, 4L * thumb.Image.PixelSize.Width * thumb.Image.PixelSize.Height);
    }

    /// <summary>Decodes the cached thumbnail of <paramref name="file"/>, or null when there's none yet.</summary>
    /// <param name="pulling">The entry has no local image yet, so the store started pulling it.</param>
    private static (Bitmap Image, ThumbnailInfo Info)? Load(LogicalDeviceViewModel device, FileClassBase file, ThumbnailSize size, out bool pulling)
    {
        var found = ThumbnailStore.Find(device, file);
        pulling = found is { LocalFile: null, Info.IsInfoOnly: false };

        if (found?.LocalFile is not { } path)
            return null;

        try
        {
            if (Decode(path, ThumbnailStore.GetPixelSize(size) * Supersample) is not { } bitmap)
                return null;

            var info = found.Value.Info;
            if (!info.Resolution.HasValue)
                info = ThumbnailStore.ReportResolution(device, file.ParsedFullPath, info, new(bitmap.PixelSize.Width, bitmap.PixelSize.Height));

            return (bitmap, info);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Decodes <paramref name="path"/> to at most <paramref name="width"/> pixels wide, or null when the file is
    /// still being pulled: Skia fills a truncated image with blank pixels where WPF's decoder throws.
    /// </summary>
    private static Bitmap? Decode(string path, int width)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var codec = SKCodec.Create(stream);
        if (codec is null)
            return null;

        // JPEG decodes straight to a smaller size, which is much faster than decoding in full
        var scale = Math.Min(1f, (float)width / codec.Info.Width);
        var dimensions = codec.GetScaledDimensions(scale);
        var info = new SKImageInfo(dimensions.Width, dimensions.Height, SKColorType.Bgra8888, SKAlphaType.Premul);

        using var decoded = new SKBitmap(info);
        if (codec.GetPixels(info, decoded.GetPixels()) is not SKCodecResult.Success)
            return null;

        var result = decoded;
        SKBitmap? resized = null;
        if (decoded.Width > width)
        {
            var height = Math.Max(1, (int)Math.Round((double)decoded.Height * width / decoded.Width));
            resized = decoded.Resize(info.WithSize(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
            result = resized ?? decoded;
        }

        try
        {
            return result.ToAvaloniaBitmap();
        }
        finally
        {
            resized?.Dispose();
        }
    }
}

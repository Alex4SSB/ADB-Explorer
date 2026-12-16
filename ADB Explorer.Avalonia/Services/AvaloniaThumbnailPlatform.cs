using ADB_Explorer.Services;
using SkiaSharp;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Thumbnail hooks for this app: the cache under the XDG cache folder, and Skia for image sizes.</summary>
public sealed class AvaloniaThumbnailPlatform : ThumbnailPlatform
{
    /// <summary>Thumbnails are a cache, so on Linux they go where the desktop keeps caches, not with the settings.</summary>
    public override string AppDataPath { get; } = CacheFolder();

    public override MediaResolution? ReadImageSize(string path)
    {
        using var codec = SKCodec.Create(path);
        if (codec is null)
            return null;

        return new(codec.Info.Width, codec.Info.Height);
    }

    // SKCodec's formats in SkiaSharp's Linux build beyond the common photo types; it has no HEIF or AVIF decoder
    private static readonly string[] SkiaExtraExtensions = [".ico", ".wbmp"];

    public override bool CanDecodeImage(string extension) =>
        SkiaExtraExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    private static string CacheFolder()
    {
        if (!OperatingSystem.IsLinux())
            return SettingsStore.DefaultFolder;

        var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrEmpty(cache) || !Path.IsPathRooted(cache))
            cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");

        return Path.Combine(cache, "adb-explorer");
    }
}

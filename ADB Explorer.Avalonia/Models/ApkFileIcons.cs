using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ADB_Explorer.AvaloniaUI.Models;

/// <summary>
/// As the Windows app: an APK file outside the Apps drive shows the icon of the installed app it belongs to,
/// once that app's icon is known, and the APK icon otherwise.
/// </summary>
public static class ApkFileIcons
{
    private static readonly Lazy<Bitmap> SmallApk = new(() => Load("apk_small.ico"));

    private static readonly Lazy<Bitmap> LargeApk = new(() => Load("apk_large.ico"));

    public static bool IsApk(FileItem item)
        => item.Package is null
        && item.Type is AbstractFile.FileType.File
        && AdbExplorerConst.APK_NAMES.Contains(PathHelper.GetExtension(item.Name), StringComparer.OrdinalIgnoreCase);

    public static Control For(FileItem item, double size)
    {
        if (ApkIconService.TryResolvePackage(item.FullPath) is { IconBitmap: not null } package)
            return new Controls.PackageIconView(package, size);

        // The Windows app's two APK icons: a small one drawn for list rows, a large one for bigger sizes
        var bitmap = size <= 32 ? SmallApk.Value : LargeApk.Value;
        return new Image { Source = bitmap, Width = size, Height = size, Stretch = Stretch.Uniform };
    }

    private static Bitmap Load(string name)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://adb-explorer/Assets/{name}"));
        return new Bitmap(stream);
    }
}

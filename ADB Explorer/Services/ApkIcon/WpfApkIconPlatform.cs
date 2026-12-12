using SkiaSharp;
using Wpf.Ui.Appearance;

namespace ADB_Explorer.Services;

/// <summary>The Windows app's side of <see cref="ApkIconService"/>.</summary>
public class WpfApkIconPlatform : ApkIconPlatform
{
    public WpfApkIconPlatform()
    {
        ApplicationThemeManager.Changed += (_, _) => RaiseThemeChanged();
    }

    public override string AppDataPath => Data.AppDataPath;

    public override LogicalDeviceViewModel? ActiveDevice => Data.ActiveDevice;

    public override IReadOnlyList<PackageBase>? Packages => Data.Packages;

    public override bool IsAppDrive => Data.FileActions.IsAppDrive;

    public override bool IsHighContrast => ApplicationThemeManager.GetAppTheme() == ApplicationTheme.HighContrast;

    public override bool IsDarkTheme => AdbThemeService.IsDarkChrome();

    public override SKColor? HighContrastBackground
    {
        get
        {
            if (Application.Current?.TryFindResource("ApplicationBackgroundColor") is Color window)
                return new SKColor(window.R, window.G, window.B);

            var sys = SystemColors.WindowColor;
            return new SKColor(sys.R, sys.G, sys.B);
        }
    }

    public override void Post(Action action) => App.SafeBeginInvoke(action);
}

/// <summary>Gives APK file rows the icon of the installed app they belong to.</summary>
public static class ApkFileIcons
{
    public static void BeginLoadForFile(FileClass file, ApkIconService.ApkLoadPriority priority = ApkIconService.ApkLoadPriority.Background)
    {
        if (file is null || !file.IsApk || file.ApkIcon is not null || !ApkIconService.IsEnabled)
            return;

        var icon = ApkIconService.TryResolvePackage(file.FullPath)?.IconBitmap;
        if (icon is null)
            return;

        // Icon bindings call this from a getter — apply after the current layout pass.
        App.SafeBeginInvoke(() =>
        {
            if (file.ApkIcon is null)
                file.ApplyApkIcon(icon.ToBitmapSource());
        });
    }
}

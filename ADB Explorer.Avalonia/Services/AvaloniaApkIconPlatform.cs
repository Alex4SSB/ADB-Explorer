using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Styling;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>The Avalonia app's side of <see cref="ApkIconService"/>: the focused pane's apps and the app theme.</summary>
public class AvaloniaApkIconPlatform : ApkIconPlatform
{
    private readonly Func<ExplorerPaneViewModel?> _pane;

    // Icons are composed on worker threads, and Avalonia objects only answer on the UI thread
    private volatile bool _isDark = true;

    public AvaloniaApkIconPlatform(Func<ExplorerPaneViewModel?> pane)
    {
        _pane = pane;

        if (Application.Current is not { } app)
            return;

        _isDark = app.ActualThemeVariant != ThemeVariant.Light;
        app.ActualThemeVariantChanged += (_, _) =>
        {
            _isDark = app.ActualThemeVariant != ThemeVariant.Light;
            RaiseThemeChanged();
        };
    }

    public override LogicalDeviceViewModel? ActiveDevice => _pane()?.SelectedDevice;

    public override IReadOnlyList<PackageBase>? Packages => _pane()?.KnownPackages;

    public override bool IsAppDrive => _pane()?.IsAppDrive is true;

    public override bool IsDarkTheme => _isDark;

    public override bool IsHighContrast => LinuxHighContrast.IsActive;

    public override SkiaSharp.SKColor? HighContrastBackground
        => LinuxHighContrast.WindowColor is { } window ? new SkiaSharp.SKColor(window.R, window.G, window.B, window.A) : null;
}

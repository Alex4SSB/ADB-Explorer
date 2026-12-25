using ADB_Explorer.Platform.Linux;
using Avalonia;
using Avalonia.Media;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// High contrast on Linux, as the Windows app's AdbThemeService patch: FluentAvalonia's HC theme reads the system colors,
/// which only Windows fills, so they come from GTK's HighContrast palettes, and the app's own colors follow them.
/// </summary>
public static class LinuxHighContrast
{
    private sealed record Palette(Color Window, Color WindowText, Color ButtonFace, Color ButtonText, Color GrayText,
        Color Highlight, Color HighlightText, Color Hotlight);

    // Read from GTK 3's built-in HighContrast and HighContrastInverse themes; GTK has no link color: the selection's on light, a light blue on dark
    private static readonly Palette Light = new(Color.Parse("#FFFFFF"), Color.Parse("#000000"), Color.Parse("#FDFDFC"),
        Color.Parse("#272C2E"), Color.Parse("#929495"), Color.Parse("#1B6ACB"), Color.Parse("#FFFFFF"), Color.Parse("#1B6ACB"));

    private static readonly Palette Inverse = new(Color.Parse("#2D2D2D"), Color.Parse("#FFFFFF"), Color.Parse("#303030"),
        Color.Parse("#F3F3F1"), Color.Parse("#919191"), Color.Parse("#0F3B71"), Color.Parse("#FFFFFF"), Color.Parse("#78AEED"));

    private static readonly List<object> _patchedKeys = [];

    private static volatile Palette? _current;

    /// <summary>Whether the app is in high contrast now.</summary>
    public static bool IsActive => _current is not null;

    /// <summary>Raised on the UI thread when <see cref="IsActive"/> may have changed.</summary>
    public static event Action? Changed;

    /// <summary>The high contrast window color, read from any thread; null when not in high contrast.</summary>
    public static Color? WindowColor => _current?.Window;

    public static void Apply(Application app, DesktopAppearance? appearance)
    {
        foreach (var key in _patchedKeys)
        {
            app.Resources.Remove(key);
        }

        _patchedKeys.Clear();
        _current = null;

        if (appearance is null)
        {
            Changed?.Invoke();
            return;
        }

        var palette = appearance.IsHighContrastInverse ? Inverse : Light;
        _current = palette;

        SetColor(app, "SystemColorWindowColor", palette.Window);
        SetColor(app, "SystemColorWindowTextColor", palette.WindowText);
        SetColor(app, "SystemColorButtonFaceColor", palette.ButtonFace);
        SetColor(app, "SystemColorButtonTextColor", palette.ButtonText);
        SetColor(app, "SystemColorGrayTextColor", palette.GrayText);
        SetColor(app, "SystemColorHighlightColor", palette.Highlight);
        SetColor(app, "SystemColorHighlightTextColor", palette.HighlightText);
        SetColor(app, "SystemColorHotlightColor", palette.Hotlight);

        SetBrushes(app, palette.WindowText, "AppIconAccentBrush");

        // The Yaru and app colors would otherwise fall back to their light values
        SetColor(app, "SolidBackgroundFillColorBase", palette.Window);
        SetColor(app, "ControlFillColorDefault", palette.ButtonFace);
        SetColor(app, "ControlFillColorSecondary", palette.ButtonFace);
        SetColor(app, "ControlFillColorTertiary", palette.ButtonFace);
        SetColor(app, "ControlStrokeColorDefault", palette.ButtonText);
        SetColor(app, "ControlStrokeColorSecondary", palette.ButtonText);
        SetColor(app, "CardStrokeColorDefault", palette.WindowText);

        SetBrushes(app, palette.Window, "AppWindowBackground", "AppSidebarBackground", "AppHeaderBarBackground", "AppContentBackground");
        SetBrushes(app, palette.GrayText, "AppDividerBrush", "AppSidebarSeparatorBrush", "HistoryDeviceBottomBorderBrush");
        SetBrushes(app, palette.WindowText, "AppSidebarForeground", "AppCardBorderBrush", "AppUsageFillBrush", "AppAddressBarBorderBrush", "SponsorIconBrush", "NewDeviceAltBorder", "TempDriveAltBorder", "TrashDriveAltBorder");
        SetBrushes(app, palette.Highlight, "AppRowActiveBackground", "AppSidebarActiveBackground", "AppSearchHighlightBrush",
            "AppHeaderButtonHoverBackground", "AppHeaderButtonPressedBackground", "AppFlatButtonHoverBackground", "AppFlatButtonPressedBackground",
            "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed", "MenuFlyoutSubItemBackgroundPointerOver",
            "MenuFlyoutSubItemBackgroundPressed", "MenuFlyoutSubItemBackgroundSubMenuOpened");
        SetBrushes(app, palette.HighlightText, "AppSidebarActiveForeground", "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver");
        SetBrushes(app, palette.Highlight, "AppDriveSelectedBorderBrush", "ProgressBarForeground", "AppDangerButtonBackground", "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver");

        // As the Windows app's HighContrast.xaml: status cards keep the window's background with a text-colored border
        foreach (var status in new[] { "Success", "Caution", "Critical", "Attention", "Neutral" })
        {
            app.Resources[$"SystemFillColor{status}"] = palette.Window;
            _patchedKeys.Add($"SystemFillColor{status}");
            SetBrushes(app, palette.WindowText, $"SystemFillColor{status}Brush");
        }
        // Icon view cells: a hovered one is outlined, a selected one filled, and both inverted, as the Windows app's
        SetBrushes(app, palette.Highlight, "AppIconCellSelectedBackground");
        SetBrushes(app, palette.HighlightText, "AppIconCellSelectedForeground");
        SetBrushes(app, palette.WindowText, "AppIconCellHoverBorderBrush", "AppIconCellSelectedHoverBackground");
        SetBrushes(app, palette.Window, "AppIconCellSelectedHoverForeground");
        SetBrushes(app, Colors.Transparent, "AppIconCellHoverBackground", "AppRowHoverBackground", "AppSidebarHoverBackground", "AppHeaderButtonBackground");
        Changed?.Invoke();
    }

    private static void SetColor(Application app, string key, Color color)
    {
        app.Resources[key] = color;
        _patchedKeys.Add(key);
        SetBrushes(app, color, key + "Brush");
    }

    private static void SetBrushes(Application app, Color color, params string[] keys)
    {
        foreach (var key in keys)
        {
            app.Resources[key] = new SolidColorBrush(color);
            _patchedKeys.Add(key);
        }
    }
}

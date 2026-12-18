using ADB_Explorer.Models;
using ADB_Explorer.Platform.Linux;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using FluentAvalonia.Styling;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// Applies the desktop's color scheme, accent and interface font, and the Yaru-like surfaces,
/// and follows the desktop when they change.
/// </summary>
public static class LinuxLook
{
    /// <summary>The desktop's current appearance; the header bar takes its button layout from it.</summary>
    public static DesktopAppearance Appearance { get; private set; } = DesktopAppearance.Default;

    /// <summary>Raised on the UI thread after a changed appearance was applied.</summary>
    public static event Action? Changed;

    private static Style? _fontStyle;

    private static DesktopAppearanceMonitor? _monitor;

    public static void Apply(Application app)
    {
        app.Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://adb-explorer/"))
        {
            Source = new Uri("avares://adb-explorer/Themes/YaruColors.axaml"),
        });

        if (app.Styles.OfType<FluentAvaloniaTheme>().FirstOrDefault() is { } theme)
            theme.PreferSystemTheme = false;

        Update(app, DesktopAppearance.Read());

        CoreData.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettingsBase.Theme))
                ApplyThemeVariant(app, Appearance);
        };

        _monitor = new DesktopAppearanceMonitor();
        _monitor.Changed += appearance => Dispatcher.UIThread.Post(() => Update(app, appearance));
        _monitor.Start();
    }

    public static void Stop() => _monitor?.Dispose();

    private static void Update(Application app, DesktopAppearance appearance)
    {
        var changed = appearance != Appearance;
        Appearance = appearance;

        ApplyThemeVariant(app, appearance);

        if (app.Styles.OfType<FluentAvaloniaTheme>().FirstOrDefault() is { } theme)
            theme.CustomAccentColor = app.RequestedThemeVariant == FluentAvaloniaTheme.HighContrastTheme ? null : AccentColor(appearance.Accent);

        ApplyFont(app, appearance);

        if (changed)
            Changed?.Invoke();
    }

    /// <summary>The variant, and high contrast's colors only while it's shown.</summary>
    private static void ApplyThemeVariant(Application app, DesktopAppearance appearance)
    {
        var variant = ThemeVariantFor(appearance);
        app.RequestedThemeVariant = variant;
        LinuxHighContrast.Apply(app, variant == FluentAvaloniaTheme.HighContrastTheme ? appearance : null);
    }

    /// <summary>
    /// The app's Theme setting, or the desktop's color scheme when it's left at the default;
    /// a high contrast desktop only shows when it is, as the Windows app does.
    /// </summary>
    private static ThemeVariant ThemeVariantFor(DesktopAppearance appearance)
    {
        if (CoreData.Settings.Theme is AppSettingsBase.AppTheme.WindowsDefault && appearance.IsHighContrast)
            return FluentAvaloniaTheme.HighContrastTheme;

        return CoreData.Settings.Theme switch
        {
            AppSettingsBase.AppTheme.Light => ThemeVariant.Light,
            AppSettingsBase.AppTheme.Dark => ThemeVariant.Dark,
            _ => appearance.ColorScheme switch
            {
                DesktopColorScheme.Dark => ThemeVariant.Dark,
                DesktopColorScheme.Light => ThemeVariant.Light,
                _ => ThemeVariant.Default,
            },
        };
    }

    private static Color? AccentColor(DesktopAccent? accent)
    {
        if (accent is not { } value)
            return null;

        return Color.FromRgb(Channel(value.Red), Channel(value.Green), Channel(value.Blue));
    }

    private static void ApplyFont(Application app, DesktopAppearance appearance)
    {
        if (_fontStyle is not null)
            app.Styles.Remove(_fontStyle);

        var style = new Style(x => x.OfType<Window>());

        if (appearance.FontFamily is { Length: > 0 } family)
            style.Setters.Add(new Setter(TextElement.FontFamilyProperty, new FontFamily($"{family}, Ubuntu Sans, Cantarell, sans-serif")));

        // Pango sizes are points at 96 DPI
        if (appearance.FontSizePoints is { } points)
            style.Setters.Add(new Setter(TextElement.FontSizeProperty, Math.Round(points * 96 / 72, 1)));

        _fontStyle = style.Setters.Count > 0 ? style : null;

        if (_fontStyle is not null)
            app.Styles.Add(_fontStyle);
    }

    private static byte Channel(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
}

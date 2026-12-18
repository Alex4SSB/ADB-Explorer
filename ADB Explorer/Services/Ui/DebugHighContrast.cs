using Wpf.Ui.Appearance;

namespace ADB_Explorer.Services;

/// <summary>
/// Debug builds: <c>ADBX_DEBUG_HIGH_CONTRAST</c> = aquatic, desert, dusk or nightsky makes the app start as if Windows
/// were in that contrast theme, with the colors of its .theme file, so HC can be checked without switching the PC.
/// </summary>
internal static class DebugHighContrast
{
    public sealed record Palette(
        SystemTheme Theme,
        Color Window,
        Color WindowText,
        Color ButtonFace,
        Color ButtonText,
        Color GrayText,
        Color Highlight,
        Color HighlightText,
        Color Hotlight,
        Color ActiveCaption,
        Color ActiveCaptionText,
        Color InactiveCaption,
        Color InactiveCaptionText);

    public static Palette? Current { get; } = Load();

    private static Palette? Load()
    {
#if DEBUG
        var (file, theme) = Environment.GetEnvironmentVariable("ADBX_DEBUG_HIGH_CONTRAST")?.ToLowerInvariant() switch
        {
            "aquatic" => ("hcblack", SystemTheme.HCBlack),
            "desert" => ("hcwhite", SystemTheme.HCWhite),
            "dusk" => ("hc1", SystemTheme.HC1),
            "nightsky" => ("hc2", SystemTheme.HC2),
            _ => ("", SystemTheme.Unknown),
        };

        if (theme is SystemTheme.Unknown)
            return null;

        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Resources", "Ease of Access Themes", $"{file}.theme");
        Dictionary<string, Color> colors = new(StringComparer.OrdinalIgnoreCase);

        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split('=', 2);
            if (parts.Length < 2)
                continue;

            var rgb = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (rgb.Length == 3 && rgb.All(v => byte.TryParse(v, out _)))
                colors[parts[0].Trim()] = Color.FromRgb(byte.Parse(rgb[0]), byte.Parse(rgb[1]), byte.Parse(rgb[2]));
        }

        return new(theme, colors["Window"], colors["WindowText"], colors["ButtonFace"], colors["ButtonText"], colors["GrayText"],
            colors["Hilight"], colors["HilightText"], colors["HotTrackingColor"], colors["ActiveTitle"], colors["TitleText"],
            colors["InactiveTitle"], colors["InactiveTitleText"]);
#else
        return null;
#endif
    }
}

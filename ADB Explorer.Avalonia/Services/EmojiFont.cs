using Avalonia.Media;
using SkiaSharp;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// The system's color emoji font, tried before the system's own fallback. On Linux that one can pick a
/// monochrome font which also has emoji (e.g. DejaVu Sans), so names showed outline emoji.
/// </summary>
public static class EmojiFont
{
    private static readonly string[] ColorEmojiFamilies =
    [
        "Noto Color Emoji",
        "Segoe UI Emoji",
        "Apple Color Emoji",
        "Twemoji",
        "Twitter Color Emoji",
        "JoyPixels",
        "EmojiOne Color",
    ];

    /// <returns>The first installed color emoji family, or null without one.</returns>
    public static string? Find()
    {
        var installed = SKFontManager.Default.GetFontFamilies().ToHashSet(StringComparer.OrdinalIgnoreCase);

        return ColorEmojiFamilies.FirstOrDefault(installed.Contains);
    }

    public static FontManagerOptions Options()
    {
        FontManagerOptions options = new();
        if (Find() is { } family)
            options.FontFallbacks = [new FontFallback { FontFamily = new FontFamily(family) }];

        return options;
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ADB_Explorer.Platform.Linux;

public enum DesktopColorScheme
{
    NoPreference,
    Dark,
    Light,
}

/// <summary>An accent color, with channels from 0 to 1.</summary>
public readonly record struct DesktopAccent(double Red, double Green, double Blue);

/// <summary>
/// The desktop's look as the freedesktop settings portal reports it: color scheme, accent, contrast,
/// interface font and title bar button layout. Read through <c>gdbus</c>, so no D-Bus library is needed.
/// </summary>
public sealed partial record DesktopAppearance(
    DesktopColorScheme ColorScheme,
    DesktopAccent? Accent,
    bool HighContrast,
    string? FontFamily,
    double? FontSizePoints,
    string ButtonLayout,
    string? IconTheme = null,
    string? GtkTheme = null)
{
    /// <summary>The portal's contrast (GNOME), or a HighContrast GTK theme (Cinnamon, Xfce, MATE), as Firefox checks.</summary>
    public bool IsHighContrast => HighContrast || GtkTheme?.Contains("HighContrast", StringComparison.OrdinalIgnoreCase) is true;

    /// <summary>
    /// Light text on a dark background: only an Inverse theme. GNOME draws the light HighContrast theme
    /// even with dark style on, so the color scheme doesn't say which.
    /// </summary>
    public bool IsHighContrastInverse => IsHighContrast && GtkTheme?.Contains("Inverse", StringComparison.OrdinalIgnoreCase) is true;

    /// <summary>GNOME's default: close on the right.</summary>
    public const string DefaultButtonLayout = "appmenu:close";

    public static DesktopAppearance Default { get; } = new(DesktopColorScheme.NoPreference, null, false, null, null, DefaultButtonLayout);

    private const string Portal = "org.freedesktop.portal.Desktop";

    private const string PortalPath = "/org/freedesktop/portal/desktop";

    /// <summary>Reads the current appearance; values the portal doesn't have keep their defaults.</summary>
    public static DesktopAppearance Read()
    {
        // In parallel: a stuck portal times out each call, and startup waits for these
        var all = Task.Run(() => CallPortal("ReadAll", "['org.freedesktop.appearance']"));
        var font = Task.Run(() => CallPortal("Read", "org.gnome.desktop.interface", "font-name"));
        var buttons = Task.Run(() => CallPortal("Read", "org.gnome.desktop.wm.preferences", "button-layout"));
        var icons = Task.Run(() => CallPortal("Read", "org.gnome.desktop.interface", "icon-theme"));
        var gtk = Task.Run(() => CallPortal("Read", "org.gnome.desktop.interface", "gtk-theme"));

        // Cinnamon and MATE keep their themes in their own schemas; the GNOME keys stay at GNOME's defaults there
        var schema = InterfaceSchema(Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"));
        var ownIcons = schema is null ? null : Task.Run(() => GSettings(schema, "icon-theme"));
        var ownGtk = schema is null ? null : Task.Run(() => GSettings(schema, "gtk-theme"));

        var appearance = ParseAppearance(all.Result ?? "");
        var (family, size) = ParseFont(ParseString(font.Result));
        var layout = ParseString(buttons.Result);

        return appearance with
        {
            FontFamily = family,
            FontSizePoints = size,
            ButtonLayout = layout ?? DefaultButtonLayout,
            IconTheme = ParseGSettingsString(ownIcons?.Result) ?? ParseString(icons.Result),
            GtkTheme = ParseGSettingsString(ownGtk?.Result) ?? ParseString(gtk.Result),
        };
    }

    /// <summary>The desktop's own interface schema for <c>XDG_CURRENT_DESKTOP</c>, when it isn't GNOME's.</summary>
    public static string? InterfaceSchema(string? currentDesktop)
    {
        var desktops = (currentDesktop ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries);
        if (desktops.Any(d => d.EndsWith("Cinnamon", StringComparison.OrdinalIgnoreCase)))
            return "org.cinnamon.desktop.interface";

        if (desktops.Any(d => d.Equals("MATE", StringComparison.OrdinalIgnoreCase)))
            return "org.mate.interface";

        return null;
    }

    /// <summary>Parses the reply of <c>Settings.ReadAll(['org.freedesktop.appearance'])</c>.</summary>
    public static DesktopAppearance ParseAppearance(string reply)
    {
        var scheme = DesktopColorScheme.NoPreference;
        if (SchemeRegex().Match(reply) is { Success: true } schemeMatch)
        {
            scheme = schemeMatch.Groups[1].Value switch
            {
                "1" => DesktopColorScheme.Dark,
                "2" => DesktopColorScheme.Light,
                _ => DesktopColorScheme.NoPreference,
            };
        }

        DesktopAccent? accent = null;
        if (AccentRegex().Match(reply) is { Success: true } accentMatch
            && TryChannel(accentMatch.Groups[1].Value, out var r)
            && TryChannel(accentMatch.Groups[2].Value, out var g)
            && TryChannel(accentMatch.Groups[3].Value, out var b))
        {
            accent = new(r, g, b);
        }

        var contrast = ContrastRegex().Match(reply) is { Success: true } contrastMatch && contrastMatch.Groups[1].Value == "1";

        return Default with { ColorScheme = scheme, Accent = accent, HighContrast = contrast };
    }

    /// <summary>Takes the string out of a <c>Settings.Read</c> reply such as <c>(&lt;&lt;'Ubuntu Sans 11'&gt;&gt;,)</c>.</summary>
    public static string? ParseString(string? reply)
    {
        if (reply is null || StringRegex().Match(reply) is not { Success: true } match)
            return null;

        return match.Groups[1].Value.Replace("\\'", "'");
    }

    /// <summary>Takes the string out of a <c>gsettings get</c> reply such as <c>'Mint-Y-Aqua'</c>; null when empty.</summary>
    public static string? ParseGSettingsString(string? reply)
    {
        var text = reply?.Trim();
        if (text is not { Length: > 2 } || text[0] != '\'' || text[^1] != '\'')
            return null;

        return text[1..^1].Replace("\\'", "'");
    }

    /// <summary>Splits a Pango font description like <c>Ubuntu Sans Bold 11</c> into family and size in points.</summary>
    public static (string? Family, double? Size) ParseFont(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return (null, null);

        var words = description.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        double? size = null;
        if (words.Count > 1 && double.TryParse(words[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var points))
        {
            size = points;
            words.RemoveAt(words.Count - 1);
        }

        // Style words aren't part of the family name
        while (words.Count > 1 && StyleWords.Contains(words[^1]))
        {
            words.RemoveAt(words.Count - 1);
        }

        return (string.Join(' ', words), size);
    }

    /// <summary>Which title bar buttons go on each side, in order, from a layout like <c>appmenu:minimize,maximize,close</c>.</summary>
    public static (IReadOnlyList<string> Left, IReadOnlyList<string> Right) ParseButtonLayout(string layout)
    {
        string[] known = ["minimize", "maximize", "close"];
        var sides = layout.Split(':');

        IReadOnlyList<string> Side(int index)
            => index < sides.Length
                ? sides[index].Split(',', StringSplitOptions.TrimEntries).Where(known.Contains).ToList()
                : [];

        return (Side(0), Side(1));
    }

    private static readonly HashSet<string> StyleWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Regular", "Normal", "Book", "Medium", "Bold", "Light", "Thin", "Italic", "Oblique", "Semi-Bold", "Semibold", "Condensed",
    };

    private static bool TryChannel(string text, out double value)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value is >= 0 and <= 1;

    private static string? CallPortal(string method, params string[] arguments)
        => Run("gdbus", ["call", "--session", "--dest", Portal, "--object-path", PortalPath,
            "--method", $"org.freedesktop.portal.Settings.{method}", .. arguments]);

    /// <summary>A <c>gsettings get</c> value, such as <c>'Mint-Y-Aqua'</c>.</summary>
    private static string? GSettings(string schema, string key) => Run("gsettings", ["get", schema, key]);

    private static string? Run(string program, string[] arguments)
    {
        try
        {
            ProcessStartInfo info = new(program)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            using var process = Process.Start(info);
            if (process is null)
                return null;

            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(2000) || process.ExitCode != 0)
                return null;

            return output.Result;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"'color-scheme': <uint32 (\d+)>")]
    private static partial Regex SchemeRegex();

    [GeneratedRegex(@"'contrast': <uint32 (\d+)>")]
    private static partial Regex ContrastRegex();

    [GeneratedRegex(@"'accent-color': <\(([\d.eE+-]+), ([\d.eE+-]+), ([\d.eE+-]+)\)>")]
    private static partial Regex AccentRegex();

    [GeneratedRegex(@"<<?'((?:[^'\\]|\\.)*)'>>?")]
    private static partial Regex StringRegex();
}

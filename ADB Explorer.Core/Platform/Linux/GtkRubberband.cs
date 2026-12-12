using System.Globalization;
using System.Text.RegularExpressions;

namespace ADB_Explorer.Platform.Linux;

/// <summary>A color with channels from 0 to 255 and alpha from 0 to 1.</summary>
public readonly record struct CssColor(byte Red, byte Green, byte Blue, double Alpha);

/// <summary>
/// The rubber band of a GTK 3 theme, as GTK 3 file managers (Nemo, Caja, Thunar) draw it:
/// read from the theme's <c>gtk-3.0/gtk.css</c> rules whose selector names <c>rubberband</c>.
/// </summary>
public sealed partial record GtkRubberband(CssColor? Border, CssColor? Fill, double CornerRadius)
{
    private static readonly Dictionary<string, GtkRubberband?> Cache = [];

    /// <summary>The rubber band of the GTK theme <paramref name="theme"/>; null when the theme or its rule isn't found.</summary>
    public static GtkRubberband? ForTheme(string? theme)
    {
        if (string.IsNullOrEmpty(theme))
            return null;

        lock (Cache)
        {
            if (!Cache.TryGetValue(theme, out var result))
            {
                result = ThemeCss(theme) is { } css ? Parse(css) : null;
                Cache[theme] = result;
            }

            return result;
        }
    }

    /// <summary>The GTK 3 stylesheet of <paramref name="theme"/>, from the user's or the system's themes.</summary>
    public static string? ThemeCss(string theme)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] roots = [Path.Combine(home, ".local/share/themes"), Path.Combine(home, ".themes"), "/usr/share/themes", "/usr/local/share/themes"];

        foreach (var root in roots)
        {
            var file = Path.Combine(root, theme, "gtk-3.0", "gtk.css");
            if (!File.Exists(file))
                continue;

            try
            {
                return File.ReadAllText(file);
            }
            catch (IOException)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>The theme's rubber band from its CSS; later rules override earlier ones, as in CSS.</summary>
    public static GtkRubberband? Parse(string css)
    {
        css = CommentRegex().Replace(css, "");

        Dictionary<string, string> named = [];
        foreach (Match define in DefineRegex().Matches(css))
        {
            named[define.Groups[1].Value] = define.Groups[2].Value.Trim();
        }

        CssColor? border = null;
        CssColor? fill = null;
        double radius = 0;
        var found = false;

        foreach (Match rule in RuleRegex().Matches(css))
        {
            var selectors = rule.Groups[1].Value.Split(',');
            if (!selectors.Any(IsRubberbandSelector))
                continue;

            found = true;
            foreach (var declaration in rule.Groups[2].Value.Split(';'))
            {
                if (declaration.Split(':', 2) is not [{ } rawName, { } rawValue])
                    continue;

                var name = rawName.Trim();
                var value = rawValue.Trim();
                switch (name)
                {
                    case "border":
                    case "border-color":
                        border = FindColor(value, named) ?? border;
                        break;
                    case "background-color":
                    case "background":
                        fill = FindColor(value, named) ?? fill;
                        break;
                    case "border-radius":
                        if (LengthRegex().Match(value) is { Success: true } length)
                            radius = double.Parse(length.Groups[1].Value, CultureInfo.InvariantCulture);

                        break;
                }
            }
        }

        if (!found || (border is null && fill is null))
            return null;

        return new(border, fill, radius);
    }

    /// <summary>The <c>@define-color</c> names of a stylesheet.</summary>
    public static Dictionary<string, string> Defines(string css)
    {
        Dictionary<string, string> named = [];
        foreach (Match define in DefineRegex().Matches(CommentRegex().Replace(css, "")))
        {
            named[define.Groups[1].Value] = define.Groups[2].Value.Trim();
        }

        return named;
    }

    /// <summary>A stylesheet's rules: the selectors and the declarations of each, comments left out.</summary>
    public static IEnumerable<(string[] Selectors, Dictionary<string, string> Declarations)> Rules(string css)
    {
        foreach (Match rule in RuleRegex().Matches(CommentRegex().Replace(css, "")))
        {
            Dictionary<string, string> declarations = [];
            foreach (var declaration in rule.Groups[2].Value.Split(';'))
            {
                if (declaration.Split(':', 2) is [{ } name, { } value])
                    declarations[name.Trim()] = value.Trim();
            }

            yield return ([.. rule.Groups[1].Value.Split(',').Select(s => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))], declarations);
        }
    }

    /// <summary>A selector whose last part is a rubber band, not one of its descendants.</summary>
    private static bool IsRubberbandSelector(string selector)
    {
        var last = selector.Trim().Split([' ', '>', '+', '~'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        var compound = last.Split(':')[0];

        return compound == "rubberband" || compound.Split('.').Contains("rubberband");
    }

    /// <summary>The first color in a value such as <c>1px solid #35a854</c> or <c>alpha(@theme_selected_bg_color, 0.2)</c>.</summary>
    public static CssColor? FindColor(string value, IReadOnlyDictionary<string, string> named, int depth = 0)
    {
        if (depth > 8)
            return null;

        value = value.Trim();

        if (AlphaRegex().Match(value) is { Success: true } alpha
            && FindColor(alpha.Groups[1].Value, named, depth + 1) is { } inner
            && double.TryParse(alpha.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var factor))
        {
            return inner with { Alpha = Math.Clamp(inner.Alpha * factor, 0, 1) };
        }

        if (RgbRegex().Match(value) is { Success: true } rgb)
        {
            var a = 1.0;
            if (rgb.Groups[4].Success)
                a = double.Parse(rgb.Groups[4].Value, CultureInfo.InvariantCulture);

            return new(Channel(rgb.Groups[1].Value), Channel(rgb.Groups[2].Value), Channel(rgb.Groups[3].Value), Math.Clamp(a, 0, 1));
        }

        if (HexRegex().Match(value) is { Success: true } hex)
        {
            var digits = hex.Groups[1].Value;
            if (digits.Length == 3)
                digits = string.Concat(digits.Select(c => $"{c}{c}"));

            return new(Convert.ToByte(digits[..2], 16), Convert.ToByte(digits[2..4], 16), Convert.ToByte(digits[4..6], 16), 1);
        }

        if (NamedRegex().Match(value) is { Success: true } reference && named.TryGetValue(reference.Groups[1].Value, out var definition))
            return FindColor(definition, named, depth + 1);

        if (TransparentRegex().IsMatch(value))
            return new(0, 0, 0, 0);

        return null;
    }

    private static byte Channel(string text)
        => (byte)Math.Clamp(Math.Round(double.Parse(text, CultureInfo.InvariantCulture)), 0, 255);

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CommentRegex();

    [GeneratedRegex(@"@define-color\s+([\w-]+)\s+([^;]+);")]
    private static partial Regex DefineRegex();

    [GeneratedRegex(@"([^{}@;]+)\{([^{}]*)\}")]
    private static partial Regex RuleRegex();

    [GeneratedRegex(@"([\d.]+)px")]
    private static partial Regex LengthRegex();

    [GeneratedRegex(@"^alpha\(\s*(.+)\s*,\s*([\d.]+)\s*\)$")]
    private static partial Regex AlphaRegex();

    [GeneratedRegex(@"rgba?\(\s*([\d.]+)\s*,\s*([\d.]+)\s*,\s*([\d.]+)\s*(?:,\s*([\d.]+)\s*)?\)")]
    private static partial Regex RgbRegex();

    [GeneratedRegex(@"#([0-9a-fA-F]{6}|[0-9a-fA-F]{3})\b")]
    private static partial Regex HexRegex();

    [GeneratedRegex(@"@([\w-]+)")]
    private static partial Regex NamedRegex();

    [GeneratedRegex(@"\btransparent\b")]
    private static partial Regex TransparentRegex();
}

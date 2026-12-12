using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ADB_Explorer.Platform.Linux;

/// <summary>
/// The rubber band of a libadwaita file manager (Nautilus), computed from the CSS it runs with: libadwaita's
/// <c>rubberband</c> rule and accent variables, then the app's own stylesheet, which may set the accent of its views
/// and the band's corners. Both are read from the binaries' GResources, so no value is assumed.
/// </summary>
public static partial class AdwaitaRubberband
{
    private const string AdwaitaStyles = "/org/gnome/Adwaita/styles/";

    private static readonly Dictionary<(string, bool), GtkRubberband?> Cache = [];

    /// <summary>The band of the file manager <paramref name="program"/> in the dark or light variant; null when its CSS can't be read.</summary>
    public static GtkRubberband? ForProgram(string? program, bool dark, DesktopAccent? accent)
    {
        if (string.IsNullOrEmpty(program) || !File.Exists(program))
            return null;

        lock (Cache)
        {
            if (Cache.TryGetValue((program, dark), out var cached))
                return cached;

            GtkRubberband? result = null;
            try
            {
                if (LinkedLibrary(program, "libadwaita-1.so") is { } adwaita)
                    result = ForFiles(program, adwaita, dark, accent);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or InvalidDataException)
            {
            }

            Cache[(program, dark)] = result;

            return result;
        }
    }

    /// <summary>The band of <paramref name="program"/> running with the libadwaita at <paramref name="adwaitaLibrary"/>.</summary>
    public static GtkRubberband? ForFiles(string program, string adwaitaLibrary, bool dark, DesktopAccent? accent)
    {
        var appSheets = GResourceFile.ReadAll(program, path => path.EndsWith(".css", StringComparison.Ordinal));
        var adwaitaSheets = GResourceFile.ReadAll(adwaitaLibrary, path => path.StartsWith(AdwaitaStyles, StringComparison.Ordinal) && path.EndsWith(".css", StringComparison.Ordinal));

        return Compute(SelectSheets(adwaitaSheets, dark), appSheets.Values, dark, accent);
    }

    /// <summary>
    /// The stylesheets that apply in this color scheme: not high contrast, not the other scheme's file
    /// (<c>defaults-dark.css</c>), and of a distribution's per-accent files (Ubuntu's <c>*-yaru-*.css</c>) the default.
    /// </summary>
    public static IEnumerable<string> SelectSheets(IReadOnlyDictionary<string, string> sheets, bool dark)
    {
        var other = dark ? "light" : "dark";
        var names = sheets.Keys
            .Where(path =>
            {
                var words = Path.GetFileNameWithoutExtension(path).Split('-');

                return !words.Contains("hc") && !words.Contains("contrast") && !words.Contains(other);
            })
            .ToList();

        // Accent variants: name-<scheme>-<family>-<accent>; keep each family's "default"
        names = [.. names.Where(path =>
        {
            var words = Path.GetFileNameWithoutExtension(path).Split('-');
            var family = Array.FindIndex(words, w => w is "dark" or "light");

            return family < 0 || family + 2 >= words.Length || words[^1] == "default";
        })];

        return names.OrderBy(path => path, StringComparer.Ordinal).Select(path => sheets[path]);
    }

    /// <summary>
    /// The band from libadwaita's stylesheets and the app's: libadwaita's rule and root variables (dark ones in dark mode),
    /// overridden by the variables the app sets on its file views, and the app's own rubberband corners.
    /// </summary>
    public static GtkRubberband? Compute(IEnumerable<string> adwaitaSheets, IEnumerable<string> appSheets, bool dark, DesktopAccent? accent)
    {
        var adwaita = adwaitaSheets.Select(StripComments).ToList();
        var app = appSheets.Select(StripComments).ToList();

        // The rule's declarations; the first stylesheet that has one is the theme's
        var band = adwaita.Concat(app).SelectMany(Rules).Where(r => IsPlainRubberband(r.Selector)).ToList();
        if (band.Count == 0)
            return null;

        Dictionary<string, string> declarations = [];
        foreach (var rule in band)
        {
            foreach (var (name, value) in rule.Declarations)
            {
                declarations[name] = value;
            }
        }

        Dictionary<string, string> variables = [];
        Dictionary<string, string> defines = [];
        foreach (var sheet in adwaita)
        {
            Collect(sheet, dark, variables, defines, selector => selector.Trim() == ":root");
        }

        // An app's file view accent (Nautilus grays its views) beats the theme's
        foreach (var sheet in app)
        {
            Collect(sheet, dark, variables, defines, IsFileViewSelector);
        }

        if (accent is { } a)
        {
            defines["accent_bg_color"] = FormattableString.Invariant($"rgb({a.Red * 255:0.###}, {a.Green * 255:0.###}, {a.Blue * 255:0.###})");
        }

        CssColor? border = null;
        CssColor? fill = null;
        if (declarations.TryGetValue("border", out var borderValue) || declarations.TryGetValue("border-color", out borderValue))
            border = Evaluate(borderValue, variables, defines);

        if (declarations.TryGetValue("background-color", out var fillValue) || declarations.TryGetValue("background", out fillValue))
            fill = Evaluate(fillValue, variables, defines);

        double radius = 0;
        if (declarations.TryGetValue("border-radius", out var radiusValue) && PixelsRegex().Match(radiusValue) is { Success: true } pixels)
            radius = double.Parse(pixels.Groups[1].Value, CultureInfo.InvariantCulture);

        if (border is null && fill is null)
            return null;

        return new(border, fill, radius);
    }

    /// <summary>Adds the custom properties and <c>@define-color</c>s of rules matching <paramref name="scope"/>, honoring color-scheme media.</summary>
    private static void Collect(string sheet, bool dark, Dictionary<string, string> variables, Dictionary<string, string> defines, Func<string, bool> scope)
    {
        foreach (var (text, isDark) in SchemeBlocks(sheet))
        {
            if (isDark && !dark)
                continue;

            foreach (Match define in DefineRegex().Matches(text))
            {
                defines[define.Groups[1].Value] = define.Groups[2].Value.Trim();
            }

            foreach (var rule in Rules(text).Where(r => r.Selector.Split(',').Any(scope)))
            {
                foreach (var (name, value) in rule.Declarations.Where(d => d.Name.StartsWith("--", StringComparison.Ordinal)))
                {
                    variables[name] = value;
                }
            }
        }
    }

    /// <summary>
    /// The sheet outside media blocks, then each <c>@media (prefers-color-scheme: dark)</c> block's body, in order;
    /// other media (high contrast) don't apply.
    /// </summary>
    private static IEnumerable<(string Text, bool Dark)> SchemeBlocks(string sheet)
    {
        List<(string, bool)> dark = [];
        var outside = new System.Text.StringBuilder();
        var position = 0;

        foreach (Match media in MediaRegex().Matches(sheet))
        {
            if (media.Index < position)
                continue;

            var open = media.Index + media.Length - 1;
            var close = MatchingBrace(sheet, open);
            if (close < 0)
                break;

            outside.Append(sheet, position, media.Index - position);
            if (DarkConditionRegex().IsMatch(media.Groups[1].Value))
                dark.Add((sheet[(open + 1)..close], true));

            position = close + 1;
        }

        outside.Append(sheet, position, sheet.Length - position);

        return [(outside.ToString(), false), .. dark];
    }

    private static int MatchingBrace(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
                depth++;
            else if (text[i] == '}' && --depth == 0)
                return i;
        }

        return -1;
    }

    /// <summary>The innermost rules of a sheet: selector and declarations, skipping at-rule headers.</summary>
    private static IEnumerable<(string Selector, List<(string Name, string Value)> Declarations)> Rules(string sheet)
    {
        foreach (Match rule in RuleRegex().Matches(sheet))
        {
            var selector = rule.Groups[1].Value;
            var lastBrace = Math.Max(selector.LastIndexOf('{'), selector.LastIndexOf(';'));
            if (lastBrace >= 0)
                selector = selector[(lastBrace + 1)..];

            if (selector.TrimStart().StartsWith('@'))
                continue;

            List<(string, string)> declarations = [];
            foreach (var declaration in SplitTopLevel(rule.Groups[2].Value, ';'))
            {
                if (declaration.IndexOf(':') is var colon and > 0)
                    declarations.Add((declaration[..colon].Trim(), declaration[(colon + 1)..].Trim()));
            }

            yield return (selector.Trim(), declarations);
        }
    }

    private static bool IsPlainRubberband(string selector)
        => selector.Split(',').Any(s => s.Trim() == "rubberband");

    /// <summary>Selectors of a file manager's item views (Nautilus's list and grid views).</summary>
    private static bool IsFileViewSelector(string selector)
    {
        var s = selector.Trim();

        return s.Contains("-list-view", StringComparison.Ordinal) || s.Contains("-grid-view", StringComparison.Ordinal);
    }

    /// <summary>The first color of a CSS value, with <c>var()</c>, <c>@name</c>, <c>oklab(from …)</c>, <c>color-mix()</c> and <c>alpha()</c>.</summary>
    public static CssColor? Evaluate(string value, IReadOnlyDictionary<string, string> variables, IReadOnlyDictionary<string, string> defines)
    {
        var expanded = Expand(value, variables, 0);

        return EvaluateExpanded(expanded, defines, 0);
    }

    private static string Expand(string value, IReadOnlyDictionary<string, string> variables, int depth)
    {
        if (depth > 16)
            return value;

        return VarRegex().Replace(value, m =>
        {
            if (variables.TryGetValue(m.Groups[1].Value, out var definition))
                return Expand(definition, variables, depth + 1);

            return m.Groups[2].Success ? Expand(m.Groups[2].Value, variables, depth + 1) : m.Value;
        });
    }

    private static CssColor? EvaluateExpanded(string value, IReadOnlyDictionary<string, string> defines, int depth)
    {
        if (depth > 16)
            return null;

        value = value.Trim();

        foreach (var token in SplitTopLevel(value, ' '))
        {
            if (FunctionRegex().Match(token) is { Success: true } function && token.EndsWith(')'))
            {
                var name = function.Groups[1].Value.ToLowerInvariant();
                var body = token[(function.Length)..^1];
                var color = name switch
                {
                    "oklab" => RelativeOklab(body, defines, depth),
                    "color-mix" => ColorMix(body, defines, depth),
                    "alpha" => Alpha(body, defines, depth),
                    "rgb" or "rgba" => Rgb(body),
                    _ => null,
                };

                if (color is not null)
                    return color;

                continue;
            }

            if (token.StartsWith('@') && defines.TryGetValue(token[1..], out var definition))
                return EvaluateExpanded(definition, defines, depth + 1);

            if (token.StartsWith('#') || token.Equals("transparent", StringComparison.OrdinalIgnoreCase)
                || token.Equals("white", StringComparison.OrdinalIgnoreCase) || token.Equals("black", StringComparison.OrdinalIgnoreCase))
            {
                if (Named(token) is { } named)
                    return named;
            }
        }

        return null;
    }

    private static CssColor? Named(string token)
    {
        if (token.Equals("white", StringComparison.OrdinalIgnoreCase))
            return new(255, 255, 255, 1);

        if (token.Equals("black", StringComparison.OrdinalIgnoreCase))
            return new(0, 0, 0, 1);

        return GtkRubberband.FindColor(token, new Dictionary<string, string>());
    }

    /// <summary><c>rgb(r g b / a%)</c> or <c>rgb(r, g, b, a)</c>.</summary>
    private static CssColor? Rgb(string body)
    {
        var parts = body.Replace(",", " ").Replace("/", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
            return null;

        double Channel(string text) => text.EndsWith('%') ? Number(text[..^1]) * 2.55 : Number(text);

        var alpha = 1.0;
        if (parts.Length > 3)
            alpha = parts[3].EndsWith('%') ? Number(parts[3][..^1]) / 100 : Number(parts[3]);

        return new(ToByte(Channel(parts[0])), ToByte(Channel(parts[1])), ToByte(Channel(parts[2])), Math.Clamp(alpha, 0, 1));
    }

    private static CssColor? Alpha(string body, IReadOnlyDictionary<string, string> defines, int depth)
    {
        var args = SplitTopLevel(body, ',');
        if (args.Count != 2 || EvaluateExpanded(args[0], defines, depth + 1) is not { } color)
            return null;

        return color with { Alpha = Math.Clamp(color.Alpha * Number(args[1]), 0, 1) };
    }

    /// <summary><c>color-mix(in srgb, A p%, B q%)</c>, with premultiplied alpha as CSS mixes.</summary>
    private static CssColor? ColorMix(string body, IReadOnlyDictionary<string, string> defines, int depth)
    {
        var args = SplitTopLevel(body, ',');
        if (args.Count != 3 || !args[0].Contains("srgb", StringComparison.OrdinalIgnoreCase))
            return null;

        (CssColor? Color, double? Share) Part(string text)
        {
            var tokens = SplitTopLevel(text, ' ');
            double? share = null;
            if (tokens.Count > 1 && tokens[^1].EndsWith('%'))
            {
                share = Number(tokens[^1][..^1]) / 100;
                tokens.RemoveAt(tokens.Count - 1);
            }

            return (EvaluateExpanded(string.Join(' ', tokens), defines, depth + 1), share);
        }

        var (first, firstShare) = Part(args[1]);
        var (second, secondShare) = Part(args[2]);
        if (first is not { } a || second is not { } b)
            return null;

        var p = firstShare ?? (1 - (secondShare ?? 0.5));
        var q = secondShare ?? (1 - p);
        var alpha = a.Alpha * p + b.Alpha * q;
        if (alpha <= 0)
            return new(0, 0, 0, 0);

        byte Mix(byte x, byte y) => ToByte((x * a.Alpha * p + y * b.Alpha * q) / alpha);

        return new(Mix(a.Red, b.Red), Mix(a.Green, b.Green), Mix(a.Blue, b.Blue), Math.Clamp(alpha, 0, 1));
    }

    /// <summary><c>oklab(from C l a b)</c>, each channel a number, the origin's channel, or <c>min</c>/<c>max</c> of those.</summary>
    private static CssColor? RelativeOklab(string body, IReadOnlyDictionary<string, string> defines, int depth)
    {
        var tokens = SplitTopLevel(body.Replace(",", ", "), ' ');
        if (tokens.Count < 5 || !tokens[0].Equals("from", StringComparison.OrdinalIgnoreCase))
            return null;

        if (EvaluateExpanded(tokens[1], defines, depth + 1) is not { } origin)
            return null;

        var (l, a, b) = ToOklab(origin);
        Dictionary<string, double> channels = new() { ["l"] = l, ["a"] = a, ["b"] = b, ["alpha"] = origin.Alpha };

        var rest = string.Join(' ', tokens.Skip(2));
        var parts = SplitTopLevel(rest, ' ');
        if (parts.Count < 3)
            return null;

        var newL = Channel(parts[0], channels);
        var newA = Channel(parts[1], channels);
        var newB = Channel(parts[2], channels);
        if (newL is null || newA is null || newB is null)
            return null;

        return FromOklab(newL.Value, newA.Value, newB.Value, origin.Alpha);
    }

    private static double? Channel(string text, IReadOnlyDictionary<string, double> channels)
    {
        text = text.Trim();
        if (channels.TryGetValue(text.ToLowerInvariant(), out var channel))
            return channel;

        if (MinMaxRegex().Match(text) is { Success: true } minMax)
        {
            var values = SplitTopLevel(minMax.Groups[2].Value, ',').Select(v => Channel(v, channels)).ToList();
            if (values.Count == 0 || values.Any(v => v is null))
                return null;

            return minMax.Groups[1].Value.Equals("min", StringComparison.OrdinalIgnoreCase) ? values.Min() : values.Max();
        }

        if (text.EndsWith('%'))
            return Number(text[..^1]) / 100;

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    public static (double L, double A, double B) ToOklab(CssColor color)
    {
        static double Linear(byte c)
        {
            var v = c / 255.0;

            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        var r = Linear(color.Red);
        var g = Linear(color.Green);
        var b = Linear(color.Blue);

        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);

        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    public static CssColor FromOklab(double lightness, double a, double b, double alpha)
    {
        var l = Math.Pow(lightness + 0.3963377774 * a + 0.2158037573 * b, 3);
        var m = Math.Pow(lightness - 0.1055613458 * a - 0.0638541728 * b, 3);
        var s = Math.Pow(lightness - 0.0894841775 * a - 1.2914855480 * b, 3);

        static byte Gamma(double v)
        {
            v = Math.Clamp(v, 0, 1);
            var encoded = v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;

            return ToByte(encoded * 255);
        }

        return new(
            Gamma(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s),
            Gamma(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s),
            Gamma(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s),
            alpha);
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);

    private static double Number(string text) => double.Parse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>Splits at <paramref name="separator"/> outside parentheses, dropping empty parts.</summary>
    private static List<string> SplitTopLevel(string text, char separator)
    {
        List<string> parts = [];
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '(')
                depth++;
            else if (c == ')')
                depth--;
            else if (depth == 0 && (c == separator || (separator == ' ' && char.IsWhiteSpace(c))))
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }

        parts.Add(text[start..]);

        return [.. parts.Select(p => p.Trim()).Where(p => p.Length > 0)];
    }

    private static string StripComments(string css) => CommentRegex().Replace(css, "");

    /// <summary>The file a program loads for <paramref name="library"/>, as <c>ldd</c> resolves it.</summary>
    private static string? LinkedLibrary(string program, string library)
    {
        try
        {
            ProcessStartInfo info = new("ldd") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            info.ArgumentList.Add(program);

            using var process = Process.Start(info);
            if (process is null)
                return null;

            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(3000))
                return null;

            return output.Result.Split('\n')
                .Where(line => line.TrimStart().StartsWith(library, StringComparison.Ordinal))
                .Select(line => LddPathRegex().Match(line))
                .Where(m => m.Success)
                .Select(m => m.Groups[1].Value)
                .FirstOrDefault();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CommentRegex();

    [GeneratedRegex(@"@define-color\s+([\w-]+)\s+([^;]+);")]
    private static partial Regex DefineRegex();

    [GeneratedRegex(@"@media([^{;]*)\{")]
    private static partial Regex MediaRegex();

    [GeneratedRegex(@"^\s*\(\s*prefers-color-scheme\s*:\s*dark\s*\)\s*$")]
    private static partial Regex DarkConditionRegex();

    [GeneratedRegex(@"([^{}]+)\{([^{}]*)\}")]
    private static partial Regex RuleRegex();

    [GeneratedRegex(@"var\(\s*(--[\w-]+)\s*(?:,\s*([^()]*(?:\([^()]*\)[^()]*)*))?\)")]
    private static partial Regex VarRegex();

    [GeneratedRegex(@"^([\w-]+)\(")]
    private static partial Regex FunctionRegex();

    [GeneratedRegex(@"^(min|max)\((.*)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex MinMaxRegex();

    [GeneratedRegex(@"([\d.]+)px")]
    private static partial Regex PixelsRegex();

    [GeneratedRegex(@"=>\s*(/\S+)")]
    private static partial Regex LddPathRegex();
}

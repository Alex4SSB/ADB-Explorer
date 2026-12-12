using System.Xml.Linq;

namespace ADB_Explorer.Platform.Linux;

/// <summary>One shape of a symbolic icon: path data in the icon's own coordinates, and its opacity.</summary>
public readonly record struct SymbolicIconPath(string Data, double Opacity);

/// <summary>A freedesktop symbolic icon (such as <c>window-close-symbolic</c>) read as plain path data.</summary>
public sealed partial record SymbolicIcon(double Width, double Height, IReadOnlyList<SymbolicIconPath> Paths)
{
    /// <summary>Finds <paramref name="name"/> in <paramref name="theme"/>, falling back to Adwaita, or null.</summary>
    public static SymbolicIcon? Find(string? theme, string name)
    {
        foreach (var folder in IconThemePaths.Folders(theme))
        {
            var file = Directory.EnumerateFiles(folder, $"{name}.svg", SearchOption.AllDirectories).FirstOrDefault();
            if (file is not null && Parse(File.ReadAllText(file)) is { } icon)
                return icon;
        }

        return null;
    }

    /// <summary>Reads the paths of a symbolic SVG; colors are ignored, since symbolic icons are recolored.</summary>
    public static SymbolicIcon? Parse(string svg)
    {
        XElement root;
        try
        {
            root = XElement.Parse(svg);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        var (width, height) = ViewBoxSize(root);
        var paths = root.Descendants().Where(e => e.Name.LocalName == "path" && e.Attribute("d") is not null)
            .Select(e => new SymbolicIconPath(e.Attribute("d")!.Value, Opacity(e)))
            .ToList();

        if (paths.Count == 0)
            return null;

        // Some icons draw in a scaled group (Yaru's restore icon): size the artboard in the paths' units
        var transform = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "g")?.Attribute("transform")?.Value;
        if (transform is not null
            && ScaleRegex().Match(transform) is { Success: true } match
            && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale)
            && scale > 0)
        {
            width /= scale;
            height /= scale;
        }

        return new(width, height, paths);
    }

    private static (double, double) ViewBoxSize(XElement root)
    {
        var parts = root.Attribute("viewBox")?.Value.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (parts is { Length: 4 }
            && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
            && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var h))
        {
            return (w, h);
        }

        return (16, 16);
    }

    private static double Opacity(XElement element)
    {
        var opacity = 1.0;
        for (var e = element; e is not null; e = e.Parent)
        {
            if (double.TryParse(e.Attribute("opacity")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                opacity *= value;
        }

        return opacity;
    }

    [GeneratedRegex(@"^\s*scale\(\s*([\d.eE+-]+)\s*\)\s*$")]
    private static partial Regex ScaleRegex();
}

namespace ADB_Explorer.Platform.Linux;

/// <summary>Finds full-color icons (PNG or SVG) in the freedesktop icon theme, as file managers show them.</summary>
public static class ThemeIcon
{
    private static readonly Dictionary<(string?, string, int), string?> Cache = [];

    /// <summary>
    /// The icon file for the first of <paramref name="names"/> the theme (or its fallbacks) has: a PNG
    /// of at least <paramref name="pixelSize"/>, else a scalable SVG, else the largest PNG; null if none.
    /// </summary>
    public static string? FindFile(string? theme, int pixelSize, params string[] names)
    {
        foreach (var name in names)
        {
            lock (Cache)
            {
                if (!Cache.TryGetValue((theme, name, pixelSize), out var path))
                {
                    path = Find(theme, name, pixelSize);
                    Cache[(theme, name, pixelSize)] = path;
                }

                if (path is not null)
                    return path;
            }
        }

        return null;
    }

    private static string? Find(string? theme, string name, int pixelSize)
    {
        foreach (var folder in IconThemePaths.Folders(theme))
        {
            var sized = Directory.EnumerateDirectories(folder)
                .Select(dir => (Dir: dir, Size: PixelSize(Path.GetFileName(dir))))
                .Where(c => c.Size > 0)
                .ToList();

            // Big enough PNGs first, then scalable art (Adwaita's file types are SVG only), then smaller PNGs
            IEnumerable<string> candidates =
            [
                .. sized.Where(c => c.Size >= pixelSize).OrderBy(c => c.Size).Select(c => c.Dir),
                .. Directory.EnumerateDirectories(folder, "scalable"),
                .. sized.Where(c => c.Size < pixelSize).OrderByDescending(c => c.Size).Select(c => c.Dir),
            ];

            foreach (var dir in candidates)
            {
                var file = Directory.EnumerateFiles(dir, $"{name}.png", SearchOption.AllDirectories).FirstOrDefault()
                    ?? Directory.EnumerateFiles(dir, $"{name}.svg", SearchOption.AllDirectories).FirstOrDefault();
                if (file is not null)
                    return file;
            }
        }

        return null;
    }

    /// <summary>The pixel size of a theme size folder such as <c>48x48</c> or <c>48x48@2x</c>; 0 for others.</summary>
    public static int PixelSize(string folderName)
    {
        var scale = 1;
        var at = folderName.IndexOf('@');
        if (at > 0)
        {
            if (!int.TryParse(folderName.AsSpan(at + 1).TrimEnd('x'), out scale))
                return 0;

            folderName = folderName[..at];
        }

        var parts = folderName.Split('x');

        return parts.Length == 2 && int.TryParse(parts[0], out var size) && parts[1] == parts[0] ? size * scale : 0;
    }
}

/// <summary>The folders of an icon theme and its fallbacks, in lookup order.</summary>
public static class IconThemePaths
{
    private static readonly string[] Roots = ["/usr/share/icons", "/usr/local/share/icons"];

    public static IEnumerable<string> Folders(string? theme)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] roots = [Path.Combine(home, ".local/share/icons"), Path.Combine(home, ".icons"), .. Roots];

        foreach (var name in Chain(theme))
        {
            foreach (var root in roots)
            {
                var folder = Path.Combine(root, name);
                if (Directory.Exists(folder))
                    yield return folder;
            }
        }
    }

    /// <summary>The theme, its sibling without a <c>-dark</c> suffix, then GNOME's fallbacks.</summary>
    private static IEnumerable<string> Chain(string? theme)
    {
        if (!string.IsNullOrEmpty(theme))
        {
            yield return theme;

            if (theme.EndsWith("-dark", StringComparison.Ordinal))
                yield return theme[..^5];
        }

        yield return "Adwaita";
        yield return "hicolor";
    }
}

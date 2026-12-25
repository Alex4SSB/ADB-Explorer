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
            var file = IconThemePaths.Directories(folder) is { Count: > 0 } directories
                ? FindListed(folder, directories, name, pixelSize)
                : FindBySizeFolders(folder, name, pixelSize);

            if (file is not null)
                return file;
        }

        return null;
    }

    /// <summary>
    /// The icon in the theme's <c>index.theme</c> folders, which may be size first (<c>48x48/places</c>)
    /// or context first (Mint-Y's <c>places/48</c>): big enough PNGs first, then scalable art, then smaller PNGs.
    /// </summary>
    private static string? FindListed(string folder, IReadOnlyList<IconThemeDirectory> directories, string name, int pixelSize)
    {
        IEnumerable<IconThemeDirectory> candidates =
        [
            // At equal pixels, 1x art before scaled (24@2x)
            .. directories.Where(d => !d.Scalable && d.Pixels >= pixelSize).OrderBy(d => d.Pixels).ThenBy(d => d.Path.Contains('@')),
            .. directories.Where(d => d.Scalable),
            .. directories.Where(d => !d.Scalable && d.Pixels < pixelSize).OrderByDescending(d => d.Pixels),
        ];

        foreach (var directory in candidates)
        {
            foreach (var extension in (string[])[".png", ".svg"])
            {
                var file = Path.Combine(folder, directory.Path, name + extension);
                if (File.Exists(file))
                    return file;
            }
        }

        return null;
    }

    /// <summary>For a theme without <c>index.theme</c>: its top folders named by size.</summary>
    private static string? FindBySizeFolders(string folder, string name, int pixelSize)
    {
        var sized = Directory.EnumerateDirectories(folder)
            .Select(dir => (Dir: dir, Size: PixelSize(Path.GetFileName(dir))))
            .Where(c => c.Size > 0)
            .ToList();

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
    private static readonly string[] SystemRoots = ["/usr/share/icons", "/usr/local/share/icons"];

    public static IEnumerable<string> Folders(string? theme)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = Roots(home, FileManagerNameLookup.XdgDataDirs());

        foreach (var name in Chain(theme, name => ReadInherits(roots, name)))
        {
            foreach (var root in roots)
            {
                var folder = Path.Combine(root, name);
                if (Directory.Exists(folder))
                    yield return folder;
            }
        }
    }

    /// <summary>
    /// The folders that hold icon themes: the user's, then the XDG data dirs' (a snap gets the desktop's themes
    /// only there), then the usual system ones.
    /// </summary>
    public static string[] Roots(string home, IEnumerable<string> dataDirs)
    {
        var dataIcons = dataDirs.Select(dir => Path.Combine(dir, "icons"));
        string[] roots = [Path.Combine(home, ".local/share/icons"), Path.Combine(home, ".icons"), .. dataIcons, .. SystemRoots];

        return [.. roots.Distinct()];
    }

    /// <summary>
    /// The theme and the themes its <c>index.theme</c> inherits, depth first as GTK looks them up (Mint-Y-Aqua
    /// has only its folders and inherits Mint-Y's files), then the sibling without <c>-dark</c> and GNOME's fallbacks.
    /// </summary>
    public static IEnumerable<string> Chain(string? theme, Func<string, IEnumerable<string>> inherits)
    {
        HashSet<string> seen = [];
        List<string> order = [];

        void Visit(string name)
        {
            if (!seen.Add(name))
                return;

            order.Add(name);

            foreach (var parent in inherits(name))
            {
                Visit(parent);
            }
        }

        if (!string.IsNullOrEmpty(theme))
        {
            Visit(theme);

            if (theme.EndsWith("-dark", StringComparison.Ordinal))
                Visit(theme[..^5]);
        }

        Visit("Adwaita");
        Visit("hicolor");

        return order;
    }

    private static readonly Dictionary<string, string[]> InheritsCache = [];

    /// <summary>The <c>Inherits=</c> list of the first <c>index.theme</c> found for <paramref name="theme"/>.</summary>
    private static string[] ReadInherits(string[] roots, string theme)
    {
        lock (InheritsCache)
        {
            if (InheritsCache.TryGetValue(theme, out var cached))
                return cached;

            string[] result = [];
            foreach (var root in roots)
            {
                var index = Path.Combine(root, theme, "index.theme");
                if (!File.Exists(index))
                    continue;

                try
                {
                    result = ParseInherits(File.ReadLines(index));
                }
                catch (IOException)
                {
                }

                break;
            }

            InheritsCache[theme] = result;

            return result;
        }
    }

    private static readonly Dictionary<string, IReadOnlyList<IconThemeDirectory>> DirectoriesCache = [];

    /// <summary>The icon folders <paramref name="themeFolder"/>'s <c>index.theme</c> lists; empty without one.</summary>
    public static IReadOnlyList<IconThemeDirectory> Directories(string themeFolder)
    {
        lock (DirectoriesCache)
        {
            if (DirectoriesCache.TryGetValue(themeFolder, out var cached))
                return cached;

            IReadOnlyList<IconThemeDirectory> result = [];
            var index = Path.Combine(themeFolder, "index.theme");
            try
            {
                if (File.Exists(index))
                    result = ParseDirectories(File.ReadLines(index));
            }
            catch (IOException)
            {
            }

            DirectoriesCache[themeFolder] = result;

            return result;
        }
    }

    /// <summary>The folders of <c>Directories=</c> and <c>ScaledDirectories=</c>, with their pixel sizes (size × scale).</summary>
    public static IReadOnlyList<IconThemeDirectory> ParseDirectories(IEnumerable<string> lines)
    {
        Dictionary<string, Dictionary<string, string>> groups = [];
        Dictionary<string, string>? current = null;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = [];
                groups[line[1..^1]] = current;
                continue;
            }

            if (current is not null && line.Split('=', 2) is [{ } key, { } value])
                current[key.Trim()] = value.Trim();
        }

        if (!groups.TryGetValue("Icon Theme", out var header))
            return [];

        IEnumerable<string> List(string key)
            => header.TryGetValue(key, out var value) ? value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];

        List<IconThemeDirectory> result = [];
        foreach (var path in List("Directories").Concat(List("ScaledDirectories")).Distinct())
        {
            if (!groups.TryGetValue(path, out var group) || !group.TryGetValue("Size", out var sizeText) || !int.TryParse(sizeText, out var size))
                continue;

            var scale = group.TryGetValue("Scale", out var scaleText) && int.TryParse(scaleText, out var parsed) ? parsed : 1;
            var scalable = group.TryGetValue("Type", out var type) && type == "Scalable";
            result.Add(new(path, size * scale, scalable));
        }

        return result;
    }

    /// <summary>The themes named by the <c>[Icon Theme]</c> group's <c>Inherits=</c> key.</summary>
    public static string[] ParseInherits(IEnumerable<string> lines)
    {
        var inGroup = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inGroup = line == "[Icon Theme]";
                continue;
            }

            if (inGroup && line.StartsWith("Inherits", StringComparison.Ordinal)
                && line.Split('=', 2) is [{ } key, { } value] && key.Trim() == "Inherits")
            {
                return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
        }

        return [];
    }
}

/// <summary>An icon folder of a theme, relative to it, and the pixel size of its icons.</summary>
public sealed record IconThemeDirectory(string Path, int Pixels, bool Scalable);

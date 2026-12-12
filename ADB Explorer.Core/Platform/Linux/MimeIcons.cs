using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;

namespace ADB_Explorer.Platform.Linux;

/// <summary>
/// File type icons as Linux file managers pick them: the name's MIME type from shared-mime-info
/// globs, then the type's icon names (freedesktop shared-mime-info and icon naming specs).
/// </summary>
public sealed class MimeIcons
{
    public const string FallbackMimeType = "application/octet-stream";

    private readonly record struct Glob(int Weight, string MimeType, string Pattern, bool CaseSensitive, Regex? Regex);

    private readonly Dictionary<string, List<Glob>> _literals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Glob>> _suffixes = new(StringComparer.Ordinal);
    private readonly List<Glob> _complex = [];
    private readonly Dictionary<string, string> _icons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _genericIcons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _cache = new(StringComparer.Ordinal);

    private readonly Dictionary<string, string?> _descriptions = new(StringComparer.Ordinal);
    private readonly IReadOnlyList<string> _mimeFolders;

    private static readonly Lazy<MimeIcons> SystemInstance = new(LoadSystem);

    /// <summary>The database installed on this system, read once.</summary>
    public static MimeIcons System => SystemInstance.Value;

    /// <param name="globs2">Contents of <c>globs2</c> files, most important first.</param>
    /// <param name="genericIcons">Contents of <c>generic-icons</c> files.</param>
    /// <param name="icons">Contents of <c>icons</c> files.</param>
    /// <param name="mimeFolders">The <c>mime</c> folders holding each type's XML file, for descriptions.</param>
    public MimeIcons(IEnumerable<string> globs2, IEnumerable<string> genericIcons, IEnumerable<string> icons, IReadOnlyList<string>? mimeFolders = null)
    {
        _mimeFolders = mimeFolders ?? [];

        // A type listed by an earlier (more important) folder keeps its entries
        HashSet<string> seenTypes = [];
        foreach (var text in globs2)
        {
            HashSet<string> typesHere = [];
            foreach (var glob in ParseGlobs(text))
            {
                if (seenTypes.Contains(glob.MimeType))
                    continue;

                typesHere.Add(glob.MimeType);
                AddGlob(glob);
            }

            seenTypes.UnionWith(typesHere);
        }

        foreach (var text in genericIcons)
            ReadPairs(text, _genericIcons);

        foreach (var text in icons)
            ReadPairs(text, _icons);
    }

    /// <summary>The MIME type for a file name, by its globs; <see cref="FallbackMimeType"/> if none match.</summary>
    public string MimeTypeOf(string fileName)
    {
        Glob? best = null;
        var lower = fileName.ToLowerInvariant();

        void Consider(IEnumerable<Glob>? globs, string name)
        {
            foreach (var glob in globs ?? [])
            {
                if (glob.CaseSensitive && name != fileName)
                    continue;

                if (best is null || glob.Weight > best.Value.Weight
                    || (glob.Weight == best.Value.Weight && glob.Pattern.Length > best.Value.Pattern.Length))
                    best = glob;
            }
        }

        Consider(_literals.GetValueOrDefault(fileName), fileName);
        if (lower != fileName)
            Consider(_literals.GetValueOrDefault(lower), lower);

        // Every suffix starting at a dot, so "a.tar.gz" tries ".tar.gz" and ".gz"
        for (var dot = fileName.IndexOf('.'); dot >= 0; dot = fileName.IndexOf('.', dot + 1))
        {
            var suffix = fileName[dot..];
            Consider(_suffixes.GetValueOrDefault(suffix), fileName);

            var lowerSuffix = lower[dot..];
            if (lowerSuffix != suffix)
                Consider(_suffixes.GetValueOrDefault(lowerSuffix), lower);
        }

        foreach (var glob in _complex)
        {
            if (glob.Regex!.IsMatch(fileName))
                Consider([glob], fileName);
        }

        return best?.MimeType ?? FallbackMimeType;
    }

    /// <summary>Theme icon names for a MIME type, most specific first.</summary>
    public string[] IconNamesForType(string mimeType)
    {
        List<string> names = [];

        if (_icons.TryGetValue(mimeType, out var icon))
            names.Add(icon);

        names.Add(mimeType.Replace('/', '-'));

        if (_genericIcons.TryGetValue(mimeType, out var generic))
            names.Add(generic);

        var slash = mimeType.IndexOf('/');
        if (slash > 0)
            names.Add($"{mimeType[..slash]}-x-generic");

        names.Add("application-x-generic");
        names.Add("text-x-generic");
        names.Add("unknown");

        return [.. names.Distinct()];
    }

    /// <summary>
    /// The type's description in <paramref name="culture"/> (as file managers' Type column shows it,
    /// such as "PNG image"), from its <c>mime/&lt;type&gt;.xml</c>; null if there is none.
    /// </summary>
    public string? Description(string mimeType, CultureInfo culture)
    {
        lock (_descriptions)
        {
            var key = $"{mimeType}|{culture.Name}";
            if (!_descriptions.TryGetValue(key, out var description))
            {
                description = _mimeFolders
                    .Select(folder => Path.Combine(folder, $"{mimeType}.xml"))
                    .Where(File.Exists)
                    .Select(path => ReadComment(path, culture))
                    .FirstOrDefault(comment => comment is not null);
                _descriptions[key] = description;
            }

            return description;
        }
    }

    /// <summary>The <c>comment</c> in the culture's language (pt_BR, then pt), else the untranslated one.</summary>
    public static string? ParseComment(string xml, CultureInfo culture)
    {
        try
        {
            var doc = new XmlDocument();
            doc.LoadXml(xml);
            var comments = doc.GetElementsByTagName("comment").Cast<XmlElement>().ToList();

            // Most files write pt_BR; a few use tags such as zh-Hant-TW
            string?[] langs = [culture.Name.Replace('-', '_'), culture.Name, culture.TwoLetterISOLanguageName];
            foreach (var lang in langs.Where(l => !string.IsNullOrEmpty(l)))
            {
                if (comments.FirstOrDefault(c => c.GetAttribute("xml:lang") == lang) is { } match)
                    return match.InnerText;
            }

            return comments.FirstOrDefault(c => !c.HasAttribute("xml:lang"))?.InnerText;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static string? ReadComment(string path, CultureInfo culture)
    {
        try
        {
            return ParseComment(File.ReadAllText(path), culture);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Theme icon names for a file name, most specific first.</summary>
    public string[] IconNames(string fileName)
    {
        lock (_cache)
        {
            if (!_cache.TryGetValue(fileName, out var names))
            {
                names = IconNamesForType(MimeTypeOf(fileName));
                _cache[fileName] = names;
            }

            return names;
        }
    }

    private void AddGlob(Glob glob)
    {
        var pattern = glob.CaseSensitive ? glob.Pattern : glob.Pattern.ToLowerInvariant();
        var key = glob with { Pattern = pattern };

        if (!HasWildcards(pattern))
            Add(_literals, pattern, key);
        else if (pattern.StartsWith('*') && !HasWildcards(pattern[1..]) && pattern.Length > 1 && pattern[1] == '.')
            Add(_suffixes, pattern[1..], key);
        else
            _complex.Add(glob with { Regex = ToRegex(glob.Pattern, glob.CaseSensitive) });
    }

    private static void Add(Dictionary<string, List<Glob>> map, string key, Glob glob)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = [];
            map[key] = list;
        }

        list.Add(glob);
    }

    private static bool HasWildcards(string pattern) => pattern.IndexOfAny(['*', '?', '[']) >= 0;

    private static Regex ToRegex(string glob, bool caseSensitive)
    {
        var pattern = "^" + Regex.Escape(glob).Replace(@"\*", ".*").Replace(@"\?", ".").Replace(@"\[", "[") + "$";
        var options = RegexOptions.CultureInvariant;
        if (!caseSensitive)
            options |= RegexOptions.IgnoreCase;

        return new Regex(pattern, options);
    }

    /// <summary>Lines of <c>weight:type:glob[:flags]</c>; comments start with #.</summary>
    private static IEnumerable<Glob> ParseGlobs(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
                continue;

            var parts = line.Split(':');
            if (parts.Length < 3 || !int.TryParse(parts[0], out var weight))
                continue;

            // The glob itself may contain ':'; flags, when present, are the last field
            var caseSensitive = false;
            var globEnd = parts.Length;
            if (parts.Length >= 4)
            {
                caseSensitive = parts[^1].Split(',').Contains("cs");
                globEnd = parts.Length - 1;
            }

            var pattern = string.Join(':', parts[2..globEnd]);
            if (pattern.Length > 0)
                yield return new(weight, parts[1], pattern, caseSensitive, null);
        }
    }

    private static void ReadPairs(string text, Dictionary<string, string> map)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var colon = line.IndexOf(':');
            if (colon <= 0 || line[0] == '#')
                continue;

            map.TryAdd(line[..colon], line[(colon + 1)..]);
        }
    }

    /// <summary>The <c>mime</c> folders of the XDG data dirs, most important first.</summary>
    public static IEnumerable<string> MimeFolders()
    {
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(dataHome))
            dataHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share");

        var dataDirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        if (string.IsNullOrEmpty(dataDirs))
            dataDirs = "/usr/local/share:/usr/share";

        foreach (var dir in dataDirs.Split(':').Prepend(dataHome).Where(d => d.Length > 0).Distinct())
        {
            var folder = Path.Combine(dir, "mime");
            if (Directory.Exists(folder))
                yield return folder;
        }
    }

    private static MimeIcons LoadSystem()
    {
        var folders = MimeFolders().ToList();

        IEnumerable<string> Read(string name) => folders
            .Select(folder => Path.Combine(folder, name))
            .Where(File.Exists)
            .Select(path =>
            {
                try { return File.ReadAllText(path); }
                catch (IOException) { return ""; }
                catch (UnauthorizedAccessException) { return ""; }
            });

        return new(Read("globs2"), Read("generic-icons"), Read("icons"), folders);
    }
}

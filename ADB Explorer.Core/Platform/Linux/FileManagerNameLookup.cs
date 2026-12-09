namespace ADB_Explorer.Platform.Linux;

/// <summary>
/// Finds the default file manager's name in a given language: its <c>.desktop</c> file's <c>Name[locale]=</c>,
/// then the distribution's gettext translation (Ubuntu keeps names only there), else <see langword="null"/>.
/// </summary>
public sealed class FileManagerNameLookup(IReadOnlyList<string> dataDirs, IReadOnlyList<string> localeDirs, Func<string?> queryDesktopId)
{
    private const string NautilusDomain = "nautilus";

    private readonly Lazy<string?> _desktopId = new(queryDesktopId);

    private readonly Lazy<DesktopEntry?> _entry = new(() => FindEntry(dataDirs, queryDesktopId()));

    private readonly ConcurrentDictionary<string, string?> _names = new();

    private readonly ConcurrentDictionary<(string, string), string?> _texts = new();

    private static readonly Lazy<FileManagerNameLookup> SystemInstance = new(ForCurrentSystem);

    /// <summary>The shared lookup for this machine.</summary>
    public static FileManagerNameLookup Current => SystemInstance.Value;

    /// <summary>The lookup for this machine, using the XDG folders and <c>xdg-mime</c>.</summary>
    public static FileManagerNameLookup ForCurrentSystem()
        => new(XdgDataDirs(), ["/usr/share/locale-langpack", "/usr/share/locale"], () => QueryDefaultHandler("inode/directory"));

    public string? GetName(CultureInfo culture) => _names.GetOrAdd(culture.Name, _ => Find(culture));

    /// <summary>Whether the default file manager is GNOME Files, so its wording (such as "Link to %s") matches what users see.</summary>
    public bool IsNautilus => _desktopId.Value?.Contains("Nautilus", StringComparison.OrdinalIgnoreCase) is true;

    /// <summary>
    /// A text of the file manager's in <paramref name="culture"/>, from its gettext catalog; the
    /// English <paramref name="msgid"/> itself for English; null when there's no translation.
    /// </summary>
    public string? GetText(string msgid, CultureInfo culture)
        => _texts.GetOrAdd((culture.Name, msgid), _ => FindText(msgid, culture));

    private string? FindText(string msgid, CultureInfo culture)
    {
        if (IsEnglish(culture))
            return msgid;

        var domain = _entry.Value?.GettextDomain;
        if (string.IsNullOrEmpty(domain) && IsNautilus)
            domain = NautilusDomain;

        return string.IsNullOrEmpty(domain) ? null : Translate(domain, msgid, LocaleNames(culture));
    }

    private string? Translate(string domain, string msgid, IReadOnlyList<string> locales)
    {
        foreach (var locale in locales)
        {
            foreach (var dir in localeDirs)
            {
                var translation = MoCatalog.Translate(Path.Combine(dir, locale, "LC_MESSAGES", $"{domain}.mo"), msgid);
                if (translation is not null)
                    return translation;
            }
        }

        return null;
    }

    private string? Find(CultureInfo culture)
    {
        if (_entry.Value is not { } entry)
            return null;

        var locales = LocaleNames(culture);
        if (entry.LocalizedName(locales) is { } localized)
            return localized;

        if (entry.Name is not { Length: > 0 } name)
            return null;

        if (IsEnglish(culture))
            return name;

        if (entry.GettextDomain is not { Length: > 0 } domain)
            return null;

        return Translate(domain, name, locales);
    }

    // Name= is the untranslated (English) name, so it only answers for English
    private static bool IsEnglish(CultureInfo culture) => culture.TwoLetterISOLanguageName == "en";

    /// <summary>The locale names to try for a culture, most specific first: pt-BR gives pt_BR, then pt.</summary>
    public static IReadOnlyList<string> LocaleNames(CultureInfo culture)
    {
        var parts = culture.Name.Split('-');
        var language = parts[0];
        if (parts.Length > 1 && parts[^1].Length == 2)
            return [$"{language}_{parts[^1]}", language];

        return [language];
    }

    internal static DesktopEntry? FindEntry(IEnumerable<string> dataDirs, string? desktopId)
    {
        if (string.IsNullOrWhiteSpace(desktopId))
            return null;

        // A "vendor-name.desktop" ID can also live at "applications/vendor/name.desktop"
        string[] relativePaths = [desktopId];
        var dash = desktopId.IndexOf('-');
        if (dash > 0)
            relativePaths = [desktopId, $"{desktopId[..dash]}/{desktopId[(dash + 1)..]}"];

        foreach (var dir in dataDirs)
        {
            foreach (var relative in relativePaths)
            {
                var path = Path.Combine(dir, "applications", relative);
                if (File.Exists(path))
                    return DesktopEntry.Load(path);
            }
        }

        return null;
    }

    /// <summary>$XDG_DATA_HOME, then $XDG_DATA_DIRS, with the spec's defaults.</summary>
    internal static IReadOnlyList<string> XdgDataDirs()
    {
        var home = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(home))
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");

        var dirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        if (string.IsNullOrEmpty(dirs))
            dirs = "/usr/local/share:/usr/share";

        return [home, .. dirs.Split(':', StringSplitOptions.RemoveEmptyEntries)];
    }

    /// <summary>The desktop ID of the default application for <paramref name="mimeType"/>, from <c>xdg-mime</c>.</summary>
    internal static string? QueryDefaultHandler(string mimeType)
    {
        try
        {
            ProcessStartInfo info = new("xdg-mime") { RedirectStandardOutput = true, UseShellExecute = false };
            info.ArgumentList.Add("query");
            info.ArgumentList.Add("default");
            info.ArgumentList.Add(mimeType);

            using var process = Process.Start(info);
            if (process is null)
                return null;

            var output = process.StandardOutput.ReadToEnd().Trim();
            if (!process.WaitForExit(2000) || process.ExitCode != 0)
                return null;

            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}

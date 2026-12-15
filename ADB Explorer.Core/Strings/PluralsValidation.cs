using System.Text.RegularExpressions;

namespace ADB_Explorer.Strings;

/// <summary>
/// Checks the files Weblate writes back: known keys, the language's own categories, matching placeholders.
/// Also compiled into the build task (netstandard2.0) that drops invalid keys from the embedded files (see the Core csproj),
/// so it may use nothing but <see cref="PluralRules"/> and the BCL.
/// </summary>
public static class PluralsValidation
{
    /// <summary>Keys of strings shown side by side as counters, whose forms must all show the digit.</summary>
    public static readonly IReadOnlyCollection<string> Counters = new HashSet<string>
    {
        "ItemCount",
        "ItemsSelected",
        "ApkInstallers",
        "Packages",
    };

    // no backslashes: MSBuild turns them into slashes when it writes the build task's source on Linux
    private static readonly Regex Placeholder = new("[{][{]([A-Za-z0-9_]+)[}][}]");

    public static string BaseKey(string key) => key.Substring(0, key.LastIndexOf('_'));

    /// <summary>Returns a description of each invalid form in <paramref name="table"/>, keyed by its base key.</summary>
    public static IEnumerable<(string BaseKey, string Problem)> Problems(
        string language, IReadOnlyDictionary<string, string> source, IReadOnlyDictionary<string, string> table)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var keys = source.Keys.Where(k => k.Contains('_')).Select(BaseKey).ToHashSet();
        var categories = PluralRules.Categories(culture);

        foreach (var (key, text) in table)
        {
            // Weblate writes untranslated forms as empty strings
            if (text == "")
                continue;

            if (!key.Contains('_') || !keys.Contains(BaseKey(key)))
            {
                yield return (key, $"{language}: unknown key {key}");
                continue;
            }

            var baseKey = BaseKey(key);
            var category = key.Substring(baseKey.Length + 1);
            if (!categories.Contains(category))
            {
                yield return (baseKey, $"{language}: {key} is not a {language} plural category");
                continue;
            }

            var known = Placeholders(source.GetValueOrDefault($"{baseKey}_other", ""));
            var actual = Placeholders(text);
            if (!actual.IsSubsetOf(known))
            {
                yield return (baseKey, $"{language}: {key} has an unknown placeholder");
                continue;
            }

            // a dialog form for one exact number may spell it out (he: "פריט אחד"), a counter's may not
            if (!Counters.Contains(baseKey) && MayOmitCount(culture, category))
                known.Remove("count");

            if (!known.IsSubsetOf(actual))
                yield return (baseKey, $"{language}: {key} is missing a placeholder");
        }
    }

    /// <summary>
    /// Whether <paramref name="category"/> covers one whole number, or just 0 and 1 (fr, pt-BR) - the same leeway
    /// Weblate's placeholder check gives. CLDR integer rules repeat within 0-999.
    /// </summary>
    public static bool MayOmitCount(CultureInfo culture, string category)
    {
        var numbers = Enumerable.Range(0, 1000).Where(n => PluralRules.Select(culture, n) == category).ToList();

        return numbers.Count == 1 || numbers.SequenceEqual([0, 1]);
    }

    private static HashSet<string> Placeholders(string text)
        => Placeholder.Matches(text).Cast<Match>().Select(m => m.Groups[1].Value).ToHashSet();
}

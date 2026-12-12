using System.Reflection;

namespace ADB_Explorer.Helpers;

/// <summary>The UI languages the app ships, and how much of each is translated.</summary>
public static class Languages
{
    /// <summary>The system default (invariant), English, and every culture with a satellite resource assembly.</summary>
    public static IEnumerable<CultureInfo> GetAvailable()
    {
        var assemblyName = typeof(Strings.Resources).Assembly.GetName().Name;
        yield return CultureInfo.InvariantCulture;
        yield return new CultureInfo("en-US");

        foreach (var dir in Directory.GetDirectories(AppDomain.CurrentDomain.BaseDirectory))
        {
            string folderName = Path.GetFileName(dir);
            CultureInfo culture;
            string resourceAssembly;

            try
            {
                // Attempt to create a CultureInfo from folder name
                culture = new(folderName);

                // Check if satellite assembly exists for this culture
                resourceAssembly = Path.Combine(dir, $"{assemblyName}.resources.dll");
                
            }
            catch (CultureNotFoundException)
            {
                // Folder name is not a valid culture
                continue;
            }

            if (File.Exists(resourceAssembly))
            {
                yield return culture;
            }
        }
    }

    /// <summary>The share (0 to 1) of strings and plurals translated into <paramref name="currentCulture"/>.</summary>
    public static double TranslatedShare(CultureInfo currentCulture)
    {
        var neutralCulture = CultureInfo.InvariantCulture;

        var resourceManager = Strings.Resources.ResourceManager;
        var resourceType = typeof(Strings.Resources);
        var propertyInfos = resourceType.GetProperties(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);

        var stringProps = propertyInfos.Where(p => p.PropertyType == typeof(string));
        var neutralValues = stringProps.Select(p => resourceManager.GetString(p.Name, neutralCulture)).Where(s => s is not null && !s.All(char.IsAsciiLetterUpper));
        var currentValues = stringProps.Select(p => resourceManager.GetString(p.Name, currentCulture));
        var plurals = Strings.Plurals.TranslationProgress(currentCulture);
        double translated = neutralValues.Except(currentValues).Count() + plurals.Translated;
        double total = neutralValues.Count() + plurals.Total;

        return translated / total;
    }

    /// <summary>The share as the language setting shows it, or empty for English and the system default.</summary>
    public static string ProgressLabel(CultureInfo culture)
    {
        if (culture.Equals(CultureInfo.InvariantCulture) || culture.TwoLetterISOLanguageName == "en")
            return "";

        return $"\u200E{TranslatedShare(culture) * 100:f0}%";
    }
}

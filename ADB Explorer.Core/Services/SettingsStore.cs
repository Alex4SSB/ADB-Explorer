namespace ADB_Explorer.Services;

/// <summary>Reads and writes the settings JSON file.</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// The per-user folder for app data outside the Windows app's own lookup:
    /// <c>$XDG_CONFIG_HOME/adb-explorer</c> (<c>~/.config/adb-explorer</c>) on Linux.
    /// </summary>
    public static string DefaultFolder
    {
        get
        {
            var root = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrEmpty(root) || !Path.IsPathRooted(root))
                root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            return Path.Combine(root, OperatingSystem.IsWindows() ? "ADB Explorer" : "adb-explorer");
        }
    }

    /// <summary>Reads the settings at <paramref name="path"/>, or new defaults when the file is missing or unreadable.</summary>
    public static T Read<T>(string path) where T : AppSettingsBase, new()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), _options) ?? new T();
        }
        catch (IOException)
        { }
        catch (UnauthorizedAccessException)
        { }
        catch (JsonException)
        { }

        return new T();
    }

    /// <summary>Writes <paramref name="settings"/> to <paramref name="path"/>. Returns <see langword="false"/> when it can't.</summary>
    public static bool Write<T>(string path, T settings) where T : AppSettingsBase
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, _options));
            return true;
        }
        catch (UnauthorizedAccessException)
        { }
        catch (IOException)
        { }

        return false;
    }
}

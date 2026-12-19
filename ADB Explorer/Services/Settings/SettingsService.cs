namespace ADB_Explorer.Services;

public class SettingsService
{
    private string _path = "";

    public void Load(string settingsPath, string oldFile = "")
    {
        _path = settingsPath;

        if (!File.Exists(_path))
        {
            Data.Settings = new AppSettings();

            if (!string.IsNullOrEmpty(oldFile) && File.Exists(oldFile))
            {
                var oldSettings = File.ReadAllText(oldFile);
                var s1 = oldSettings.Split("ManualAdbPath:\"");
                if (s1.Length > 1)
                {
                    var adbPath = s1[1].Split("\";")[0];
                    if (adbPath.Length > 0)
                    {
                        Data.Settings.ManualAdbPath = adbPath;
                        Data.Settings.AdbSource = AppSettingsBase.AdbSourceMode.CustomPath;
                    }
                }

                File.Delete(oldFile);
            }
        }
        else
        {
            Data.Settings = SettingsStore.Read<AppSettings>(_path);
        }

        // Load vault-backed settings off the UI thread; a slow/unresponsive vault must not block startup.
        _ = Data.Settings.LoadVaultSettingsAsync();
    }

    public void Save()
    {
        SaveSettingsFile();

        // Vault I/O runs after the settings file write so a hung vault cannot delay regular settings
        // (important for Restart App). If this call learns the vault is unusable, rewrite the file so
        // IsCredentialVaultWritable: false is persisted for the next launch.
        bool wasWritable = Data.Settings.IsCredentialVaultWritable;
        Data.Settings.PersistVaultSettings();
        if (wasWritable && !Data.Settings.IsCredentialVaultWritable)
            SaveSettingsFile();
    }

    /// <summary>
    /// Writes <c>settings.json</c> only. Use when the settings file must hit disk before a restart
    /// without waiting on the Credential Vault (which can block for seconds when unresponsive).
    /// </summary>
    public void SaveSettingsFile()
    {
        if (!EnsureWritablePath())
            return;

        SettingsStore.Write(_path, Data.Settings);
    }

    public void DeleteSettingsFile()
    {
        if (!EnsureWritablePath())
            return;

        try
        {
            if (File.Exists(_path))
                File.Delete(_path);
        }
        catch (UnauthorizedAccessException)
        { }
        catch (IOException)
        { }
    }

    private bool EnsureWritablePath()
    {
        if (string.IsNullOrWhiteSpace(_path) || !Path.IsPathRooted(_path))
        {
            if (string.IsNullOrWhiteSpace(Data.AppDataPath))
                return false;

            _path = Path.Combine(Data.AppDataPath, AdbExplorerConst.APP_SETTINGS_FILE);
        }

        var dir = Path.GetDirectoryName(_path);
        return !string.IsNullOrEmpty(dir);
    }
}

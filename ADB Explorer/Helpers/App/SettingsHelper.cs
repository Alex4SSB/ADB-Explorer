namespace ADB_Explorer.Helpers;

public static class SettingsHelper
{
    public static void ResetAppAction()
    {
        // A pending portable update must be applied before any new instance starts, otherwise
        // robocopy would race a live process locking the app binaries.
        if (Data.RuntimeSettings.ApplyUpdateOnExit)
        {
            AppUpdateHelper.ApplyPendingUpdate(restartAfter: true);
            return;
        }

        // Flush settings.json before launching the new instance. OnExit also saves, but that runs after
        // Process.Start — and PersistVaultSettings can block for seconds on a hung vault, so the new
        // process would otherwise race ahead and load a stale settings file. Skip the vault here; OnExit
        // still persists it (timeout-protected) without delaying the restart.
        App.Services.GetService<SettingsService>()?.SaveSettingsFile();

        // Explicit WorkingDirectory: letting it inherit the current process's CWD could
        // resolve to a protected folder (e.g. system32) and fail with "Access is denied".
        Process.Start(new ProcessStartInfo(Environment.ProcessPath)
        {
            WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath) ?? "",
        });
        Application.Current.Shutdown();
    }

    public static void ChangeDefaultPathAction()
    {
        var dialog = new CommonOpenFileDialog()
        {
            IsFolderPicker = true,
            Multiselect = false,
            AllowNonFileSystemItems = false,
            EnsurePathExists = true,
        };
        if (Data.Settings.DefaultFolder != "")
            dialog.DefaultDirectory = Data.Settings.DefaultFolder;

        if (dialog.ShowDialog() == CommonFileDialogResult.Ok)
        {
            DirectoryInfo dir = new(dialog.FileName);
            if (dialog.FileName.StartsWith(@"\\")
                || !dir.Exists
                || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                string message = string.Format(Strings.Resources.S_ADB_PATH_INVALID, "");
                message = message.Replace("  ", " ");

                DialogService.ShowMessage(message,
                                          Strings.Resources.S_SETTINGS_DEFAULT_FOLDER,
                                          DialogService.DialogIcon.Exclamation,
                                          error: DialogError.InvalidDefaultFolder);
                return;
            }

            Data.Settings.DefaultFolder = dialog.FileName;
        }
    }

    public static void ChangeAdbPathAction()
    {
        var dialog = new OpenFileDialog()
        {
            Multiselect = false,
            Title = Strings.Resources.S_OVERRIDE_ADB_BROWSE,
            Filter = $"{Strings.Resources.S_ADB_EXECUTABLE}|adb.exe",
        };

        if (!string.IsNullOrEmpty(Data.Settings.ManualAdbPath))
        {
            try
            {
                var dir = Directory.GetParent(Data.Settings.ManualAdbPath);

                if (dir.Exists)
                    dialog.InitialDirectory = dir.FullName;
            }
            catch (Exception) { }
        }

        if (dialog.ShowDialog() != true)
            return;

        // MainWindow checks a new path and switches adb's server to it; the same path raises no change, so it's checked here
        if (string.Equals(dialog.FileName, Data.Settings.ManualAdbPath, StringComparison.OrdinalIgnoreCase))
            _ = AdbHelper.CheckAdbVersion();
        else
            Data.Settings.ManualAdbPath = dialog.FileName;
    }

    public static IEnumerable<CultureInfo> GetAvailableLanguages() => Languages.GetAvailable();

    public static double GetCurrentPercentageTranslated(CultureInfo currentCulture) => Languages.TranslatedShare(currentCulture);
}

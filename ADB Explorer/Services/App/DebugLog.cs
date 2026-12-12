#if !DEPLOY
using System.Reflection;
using Microsoft.Win32;

namespace ADB_Explorer.Services;

/// <summary>
/// File log for non-Deploy builds. The log file's location is kept in the gitignored
/// <c>DebugLog.path</c> next to the csproj, so each dev machine sets its own.
/// </summary>
public static class DebugLogSetup
{
    /// <summary>Reads the log location, asking for one when it's missing or unusable. Call once at startup.</summary>
    public static void Init()
    {
        // Embedded at build time; see the AssemblyMetadata item in the csproj
        var pathFile = typeof(DebugLogSetup).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "DebugLogPathFile")?.Value;
        if (pathFile is null)
            return;

        var logPath = File.Exists(pathFile) ? File.ReadAllText(pathFile).Trim() : "";
        if (DebugLog.TryCreate(logPath))
        {
            DebugLog.LogPath = logPath;
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Choose the debug log file (Cancel to skip logging this session)",
            FileName = "log.txt",
            Filter = "Log files|*.txt;*.log|All files|*.*",
            OverwritePrompt = false,
        };
        if (dialog.ShowDialog() is not true)
            return;

        if (!DebugLog.TryCreate(dialog.FileName))
        {
            System.Windows.MessageBox.Show($"Can't create {dialog.FileName}\nDebug logging is off for this session.",
                "Debug log", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }

        DebugLog.LogPath = dialog.FileName;
        File.WriteAllText(pathFile, dialog.FileName);
    }

}
#endif

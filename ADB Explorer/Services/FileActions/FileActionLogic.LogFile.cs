using Microsoft.Win32;

namespace ADB_Explorer.Services;

internal static partial class FileActionLogic
{
    /// <summary>Stops writing the command log to a file, or asks for a new or existing file and starts.</summary>
    public static void ToggleLogFile()
    {
        if (CoreData.LogFile.IsActive)
        {
            CoreData.LogFile.Stop();
            return;
        }

        // Patterns only, so there's nothing to translate. An existing file is continued, not replaced.
        var dialog = new SaveFileDialog
        {
            FileName = CommandLogFile.DefaultFileName,
            DefaultExt = ".log",
            Filter = "*.log;*.txt|*.log;*.txt|*.*|*.*",
            OverwritePrompt = false,
        };

        if (dialog.ShowDialog(App.Current.MainWindow) is true)
            StartLogFile(dialog.FileName);
    }

    public static void StartLogFile(string path)
    {
        try
        {
            CoreData.LogFile.Start(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ShowLogFileError(e);
        }
    }

    public static void ShowLogFileError(Exception e)
        => DialogService.ShowMessage(e.Message, Strings.Resources.S_WRITE_FILE_ERROR_TITLE, DialogService.DialogIcon.Critical, copyToClipboard: true);
}

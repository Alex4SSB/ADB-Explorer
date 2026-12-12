#if !DEPLOY
namespace ADB_Explorer.Services;

/// <summary>
/// File log for non-Deploy builds; off until the app sets <see cref="LogPath"/>.
/// </summary>
public static class DebugLog
{
    private static readonly Lock _lock = new();

    /// <summary>Null when logging is off for this session.</summary>
    public static string? LogPath { get; set; }

    /// <summary>Whether <paramref name="path"/> can be used as the log file; creates it if needed.</summary>
    public static bool TryCreate(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.AppendAllText(path, "");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public static void PrintLine(string message)
    {
        if (LogPath is null)
            return;

        lock (_lock)
        {
            try
            {
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss:fff} | {message}\n");
            }
            catch (IOException) { } // e.g. the file is open elsewhere; a lost debug line isn't worth a crash
        }
    }
}
#endif

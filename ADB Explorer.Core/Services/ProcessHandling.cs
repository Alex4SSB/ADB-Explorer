namespace ADB_Explorer.Services;

public static class ProcessHandling
{
    /// <summary>Kills <paramref name="process"/>, and with <paramref name="recursive"/> every process it started.</summary>
    public static void KillProcess(Process process, bool recursive = true)
    {
        try
        {
            process.Kill(entireProcessTree: recursive);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Already exited, or not ours to kill
        }
    }
}

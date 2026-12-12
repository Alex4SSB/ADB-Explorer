using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Starts a new copy of the app with the same arguments and closes this one (the settings page's Restart button).</summary>
public static class AppRestart
{
    public static void Restart()
    {
        if (Environment.ProcessPath is not { } processPath)
            return;

        var args = Environment.GetCommandLineArgs();
        ProcessStartInfo info = new(processPath) { UseShellExecute = false };

        // Under "dotnet adb-explorer.dll" the host is the process; the app's own path is the first argument
        var isHosted = Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        foreach (var arg in isHosted ? args : args.Skip(1))
        {
            info.ArgumentList.Add(arg);
        }

        try
        {
            Process.Start(info)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return;
        }

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }
}

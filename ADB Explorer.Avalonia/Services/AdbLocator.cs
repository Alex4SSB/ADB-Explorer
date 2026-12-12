namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Finds adb: $ADB_PATH, then PATH, then the Android SDK's platform-tools.</summary>
public static class AdbLocator
{
    private static string ExecutableName => OperatingSystem.IsWindows() ? "adb.exe" : "adb";

    public static string? Find()
    {
        var explicitPath = Environment.GetEnvironmentVariable("ADB_PATH");
        if (!string.IsNullOrEmpty(explicitPath) && File.Exists(explicitPath))
            return explicitPath;

        return Candidates().FirstOrDefault(File.Exists);
    }

    private static IEnumerable<string> Candidates()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            yield return Path.Combine(dir, ExecutableName);
        }

        foreach (var variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } sdk)
                yield return Path.Combine(sdk, "platform-tools", ExecutableName);
        }

        // Android Studio's default SDK locations
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", ExecutableName);
        else if (OperatingSystem.IsMacOS())
            yield return Path.Combine(home, "Library", "Android", "sdk", "platform-tools", ExecutableName);
        else
            yield return Path.Combine(home, "Android", "Sdk", "platform-tools", ExecutableName);

        // Where the standalone platform-tools zip is commonly extracted, and distro packages
        foreach (var dir in new[] { "", "android", "Android", "android-sdk" })
        {
            yield return Path.Combine(home, dir, "platform-tools", ExecutableName);
        }

        if (!OperatingSystem.IsWindows())
        {
            yield return "/opt/android-sdk/platform-tools/adb";
            yield return "/usr/lib/android-sdk/platform-tools/adb";
        }
    }
}

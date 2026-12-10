namespace ADB_Explorer.Services;

/// <summary>Installs and uninstalls apps. Each command returns "" on success, "Canceled", or the error.</summary>
public static class PackageCommands
{
    /// <summary>The package id inside an APK on the device; the file's name when pm can't tell.</summary>
    /// <remarks>pm refuses an empty package name, and its error names the APK's real one.</remarks>
    public static string GetPackageName(string deviceId, string fullPath)
    {
        AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                "pm",
                                                out string stdout,
                                                out _,
                                                CancellationToken.None,
                                                "install",
                                                "-R",
                                                "--pkg",
                                                "''",
                                                AdbService.EscapeAdbShellString(fullPath));

        var match = AdbRegEx.RE_PACKAGE_NAME().Match(stdout);

        return match.Success ? match.Groups["package"].Value : fullPath[..fullPath.LastIndexOf('.')][(fullPath.LastIndexOf('/') + 1)..];
    }

    /// <summary>Installs an APK that's on the device, replacing the app and allowing downgrades.</summary>
    /// <remarks>Storage mounted noexec can't be installed from, so the APK is copied to the temp folder first.</remarks>
    public static async Task<string> InstallAsync(string deviceId, string devicePath, CancellationToken cancellationToken)
    {
        string? tempPath = null;
        if (RequiresTempForInstall(devicePath, deviceId))
        {
            tempPath = PathHelper.ConcatPaths(AdbExplorerConst.TEMP_PATH, $"{Guid.NewGuid():N}_{PathHelper.GetFullName(devicePath)}");
            if (!DeviceFileCommands.Copy(deviceId, devicePath, tempPath, false, out var copyError))
                return copyError;
        }

        try
        {
            return await AdbService.ExecuteVoidShellCommand(deviceId,
                                                            cancellationToken,
                                                            "pm",
                                                            "install",
                                                            "-r",
                                                            "-d",
                                                            AdbService.EscapeAdbShellString(tempPath ?? devicePath));
        }
        finally
        {
            if (tempPath is not null)
                DeviceFileCommands.Delete(deviceId, [tempPath], out _);
        }
    }

    /// <summary>Installs an APK from this computer with <c>adb install</c>.</summary>
    public static Task<string> InstallFromHostAsync(string deviceId, string localPath, CancellationToken cancellationToken)
        => AdbService.ExecuteDeviceAdbCommand(deviceId, cancellationToken, "install", AdbService.EscapeAdbString(localPath));

    public static Task<string> UninstallAsync(string deviceId, string packageName, CancellationToken cancellationToken)
        => AdbService.ExecuteVoidShellCommand(deviceId, cancellationToken, "pm", "uninstall", packageName);

    private static readonly string PKG_LIST_SYSTEM = $"{AdbExplorerConst.ADB_UNIT_SEP}SYS{AdbExplorerConst.ADB_UNIT_SEP}";

    private static readonly string PKG_LIST_USER = $"{AdbExplorerConst.ADB_UNIT_SEP}USER{AdbExplorerConst.ADB_UNIT_SEP}";

    /// <summary>The device's apps, user apps only without <paramref name="includeSystem"/>; empty when pm fails.</summary>
    /// <remarks>UIDs and version codes are listed from Android 9.</remarks>
    public static List<T> ListPackages<T>(LogicalDeviceViewModel device, bool includeSystem, Func<string, PackageBase.PackageType, long?, long?, string, T> create)
        where T : PackageBase
    {
        var optional = device.AndroidVersion >= AdbExplorerConst.MIN_PKG_UID_ANDROID_VER ? " -U --show-versioncode" : "";
        var userCmd = $"pm list packages -3 -f{optional}";
        var script = includeSystem
            ? string.Join("; ",
                $"echo {PKG_LIST_SYSTEM}",
                $"pm list packages -s -f{optional}",
                $"echo {AdbExplorerConst.ADB_FIELD_SEP}",
                $"echo {PKG_LIST_USER}",
                userCmd,
                $"echo {AdbExplorerConst.ADB_FIELD_SEP}")
            : userCmd;

        var exitCode = AdbService.ExecuteDeviceAdbShellCommand(device.ID, script, out string stdout, out _, CancellationToken.None);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            return [];

        List<T> packages = [];
        void AddSection(string section, PackageBase.PackageType type)
        {
            foreach (var line in section.Split(AdbService.LINE_SEPARATORS, StringSplitOptions.RemoveEmptyEntries))
            {
                if (PackageBase.Parse(line) is not { } fields)
                    continue;

                var package = create(fields.Name, type, fields.Uid, fields.Version, fields.Path);
                package.DeviceSerial = device.SerialNumber;
                packages.Add(package);
            }
        }

        if (includeSystem)
        {
            AddSection(ExtractSection(stdout, PKG_LIST_SYSTEM), PackageBase.PackageType.System);
            AddSection(ExtractSection(stdout, PKG_LIST_USER), PackageBase.PackageType.User);
        }
        else
        {
            AddSection(stdout, PackageBase.PackageType.User);
        }

        return packages;
    }

    private static string ExtractSection(string stdout, string label)
    {
        var start = stdout.IndexOf(label, StringComparison.Ordinal);
        if (start < 0)
            return "";

        var end = stdout.IndexOf(AdbExplorerConst.ADB_FIELD_SEP, start + label.Length);
        if (end < 0)
            end = stdout.Length;

        return stdout[(start + label.Length)..end].Trim(AdbExplorerConst.ADB_FIELD_SEP, ' ', '\r', '\n');
    }

    /// <summary>How many apps the device has; null when pm fails.</summary>
    public static ulong? CountPackages(string deviceId, bool includeSystem)
    {
        string[] args = includeSystem
            ? ["list", "packages", "|", "wc", "-l"]
            : ["list", "packages", "-3", "|", "wc", "-l"];

        var result = AdbService.ExecuteDeviceAdbShellCommand(deviceId, "pm", out string stdout, out _, CancellationToken.None, args);
        if (result != 0 || !ulong.TryParse(stdout, out ulong value))
            return null;

        return value;
    }

    /// <summary>Whether pm can't read the APK where it is (noexec storage); the temp folder always can.</summary>
    public static bool RequiresTempForInstall(string path, string? deviceId = null)
    {
        if (path == AdbExplorerConst.TEMP_PATH
            || path.StartsWith($"{AdbExplorerConst.TEMP_PATH}/", StringComparison.Ordinal))
            return false;

        return DrivePaths.GetRestrictions(path, deviceId).NoApkInstall;
    }
}

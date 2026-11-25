namespace ADB_Explorer.Services;

/// <summary>Direct file commands on a device's shell, without the operation queue.</summary>
public static class DeviceFileCommands
{
    public static bool Delete(string deviceId, IEnumerable<string> paths, out string stderr)
    {
        string[] args = ["-rf", .. paths.Select(path => AdbService.EscapeAdbShellString(path))];

        return AdbService.ExecuteDeviceAdbShellCommand(deviceId, "rm", out _, out stderr, CancellationToken.None, args) == 0;
    }

    /// <param name="recursive">Required for folders; the target must then not exist yet.</param>
    public static bool Copy(string deviceId, string sourcePath, string targetPath, bool recursive, out string stderr)
    {
        var flags = recursive ? "-pr" : "-p";

        return AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                       "cp",
                                                       out _,
                                                       out stderr,
                                                       CancellationToken.None,
                                                       flags,
                                                       AdbService.EscapeAdbShellString(sourcePath),
                                                       AdbService.EscapeAdbShellString(targetPath)) == 0;
    }

    public static bool Move(string deviceId, string sourcePath, string targetPath, out string stderr)
    {
        return AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                       "mv",
                                                       out _,
                                                       out stderr,
                                                       CancellationToken.None,
                                                       AdbService.EscapeAdbShellString(sourcePath),
                                                       AdbService.EscapeAdbShellString(targetPath)) == 0;
    }

    /// <summary>Creates the folders and any missing parents; throws with the shell's error.</summary>
    public static async Task MakeDirs(string deviceId, IEnumerable<string> paths)
    {
        var result = await AdbService.ExecuteVoidShellCommand(deviceId,
                                                              CancellationToken.None,
                                                              "mkdir",
                                                              ["-p", .. paths.Select(path => AdbService.EscapeAdbShellString(path))]);

        if (!string.IsNullOrEmpty(result))
            throw new Exception(result);
    }

    /// <summary>Creates an empty file; throws with the shell's error.</summary>
    public static async Task MakeFile(string deviceId, string path)
    {
        var result = await AdbService.ExecuteVoidShellCommand(deviceId,
                                                              CancellationToken.None,
                                                              "touch",
                                                              AdbService.EscapeAdbShellString(path));

        if (!string.IsNullOrEmpty(result))
            throw new Exception(result);
    }
}

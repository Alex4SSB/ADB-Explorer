using System.Diagnostics;

namespace ADB_Explorer.Platform.Linux;

/// <summary>The snap's permissions, which the user may have to connect by hand.</summary>
public static class SnapInterfaces
{
    /// <summary>What the snap's adb needs to reach phones over USB: known phone vendors, then any other USB device.</summary>
    private static readonly string[] Usb = ["adb-support", "raw-usb"];

    /// <summary>Whether the app itself runs from a snap; one started from another snap's terminal only inherits its variables.</summary>
    public static bool IsSnap { get; } = IsInSnap(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("SNAP"));

    internal static bool IsInSnap(string appFolder, string? snapFolder)
        => !string.IsNullOrEmpty(snapFolder) && appFolder.StartsWith($"{snapFolder.TrimEnd('/')}/", StringComparison.Ordinal);

    /// <summary>The USB interfaces that aren't connected; none outside a snap, or when snapd doesn't answer.</summary>
    public static string[] MissingUsb() => IsSnap ? Missing(Usb, IsConnected) : [];

    internal static string[] Missing(IEnumerable<string> interfaces, Func<string, bool?> isConnected)
        => [.. interfaces.Where(name => isConnected(name) is false)];

    /// <summary>The terminal commands that connect <paramref name="interfaces"/>, one per line.</summary>
    public static string ConnectCommands(IEnumerable<string> interfaces)
        => ConnectCommands(Environment.GetEnvironmentVariable("SNAP_INSTANCE_NAME") ?? "adb-explorer", interfaces);

    internal static string ConnectCommands(string snap, IEnumerable<string> interfaces)
        => string.Join('\n', interfaces.Select(name => $"sudo snap connect {snap}:{name}"));

    /// <summary><see langword="null"/> when snapctl can't tell: it fails with an error, or isn't there.</summary>
    private static bool? IsConnected(string name)
    {
        try
        {
            ProcessStartInfo info = new("snapctl", ["is-connected", name]) { UseShellExecute = false, RedirectStandardError = true };
            using var process = Process.Start(info);
            if (process is null)
                return null;

            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(2000))
                return null;

            return ResultOf(process.ExitCode, error.Result);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>snapctl exits with 1 both for an interface that isn't connected and, with a message, for errors.</summary>
    internal static bool? ResultOf(int exitCode, string error) => exitCode switch
    {
        0 => true,
        1 when string.IsNullOrWhiteSpace(error) => false,
        _ => null,
    };
}

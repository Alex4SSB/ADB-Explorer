namespace ADB_Explorer.Platform.Linux;

/// <summary>A USB device's link as the kernel reports it in sysfs, as the Windows app reads it from the hub port.</summary>
public static class UsbLink
{
    private const string DevicesFolder = "/sys/bus/usb/devices";

    /// <summary>
    /// The USB version the device with this serial actually runs at (not what it supports), e.g. <c>2.0</c>;
    /// <see langword="null"/> when it isn't found.
    /// </summary>
    public static string? Version(string serial)
    {
        try
        {
            foreach (var device in Directory.EnumerateDirectories(DevicesFolder))
            {
                var serialFile = Path.Combine(device, "serial");
                if (!File.Exists(serialFile) || File.ReadAllText(serialFile).Trim() != serial)
                    continue;

                return VersionOfSpeed(File.ReadAllText(Path.Combine(device, "speed")));
            }
        }
        catch (Exception)
        {
            // No sysfs, or the device went away while reading
        }

        return null;
    }

    /// <summary>The version for sysfs's <c>speed</c> (Mbps): 1.5 and 12 are USB 1.1, 480 is 2.0, 5000 and up are 3.x.</summary>
    internal static string? VersionOfSpeed(string speed)
    {
        if (!double.TryParse(speed.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mbps))
            return null;

        return mbps switch
        {
            <= 12 => "1.1",
            <= 480 => "2.0",
            <= 5000 => "3.0",
            <= 10000 => "3.1",
            _ => "3.2",
        };
    }
}

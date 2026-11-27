namespace ADB_Explorer.Platform.Linux;

/// <summary>
/// The regional format a Linux desktop asks for. .NET only reads <c>LANG</c>, but GNOME keeps the language
/// there and the region in <c>LC_TIME</c> (en_US with en_IL, say), and keeps 12/24-hour time in its own setting.
/// </summary>
public static class LinuxFormatCulture
{
    /// <summary>The culture for dates and numbers on this desktop, or null when the environment names none.</summary>
    public static CultureInfo? Current()
        => Resolve(Environment.GetEnvironmentVariable, ReadClockFormat());

    /// <param name="clockFormat">GNOME's <c>clock-format</c> (<c>24h</c> or <c>12h</c>), or null to keep the culture's.</param>
    public static CultureInfo? Resolve(Func<string, string?> environment, string? clockFormat)
    {
        // The POSIX order for time formats: LC_ALL overrides LC_TIME, which overrides LANG
        string?[] candidates = [environment("LC_ALL"), environment("LC_TIME"), environment("LANG")];
        var name = candidates.Select(ToCultureName).FirstOrDefault(n => n is not null);
        if (name is null)
            return null;

        CultureInfo culture;
        try
        {
            culture = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
        }
        catch (CultureNotFoundException)
        {
            return null;
        }

        if (clockFormat is "24h")
            UseClock(culture.DateTimeFormat, twentyFourHour: true);
        else if (clockFormat is "12h")
            UseClock(culture.DateTimeFormat, twentyFourHour: false);

        return culture;
    }

    /// <summary><c>en_IL.UTF-8</c> (or <c>en_IL@euro</c>) as <c>en-IL</c>; null for C, POSIX and empty values.</summary>
    public static string? ToCultureName(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
            return null;

        var name = locale.Split('.', '@')[0];
        if (name is "C" or "POSIX" || name.Length == 0)
            return null;

        return name.Replace('_', '-');
    }

    private static void UseClock(DateTimeFormatInfo format, bool twentyFourHour)
    {
        format.LongTimePattern = Clock(format.LongTimePattern, twentyFourHour);
        format.ShortTimePattern = Clock(format.ShortTimePattern, twentyFourHour);
    }

    /// <summary>A time pattern switched to 24-hour (HH, no AM/PM) or 12-hour (h with AM/PM).</summary>
    public static string Clock(string pattern, bool twentyFourHour)
    {
        if (twentyFourHour)
        {
            if (!pattern.Contains('h'))
                return pattern;

            var hours = pattern.Replace("hh", "HH").Replace('h', 'H');

            return hours.Replace("tt", "").Replace("t", "").Trim();
        }

        if (!pattern.Contains('H'))
            return pattern;

        return pattern.Replace("HH", "h").Replace('H', 'h') + " tt";
    }

    private static string? ReadClockFormat()
    {
        try
        {
            ProcessStartInfo info = new("gsettings") { RedirectStandardOutput = true, UseShellExecute = false };
            info.ArgumentList.Add("get");
            info.ArgumentList.Add("org.gnome.desktop.interface");
            info.ArgumentList.Add("clock-format");

            using var process = Process.Start(info);
            if (process is null)
                return null;

            var output = process.StandardOutput.ReadToEnd().Trim().Trim('\'');

            return process.WaitForExit(2000) && process.ExitCode == 0 ? output : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}

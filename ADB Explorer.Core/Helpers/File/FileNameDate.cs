using System.Globalization;
using ADB_Explorer.Models;

namespace ADB_Explorer.Helpers;

/// <summary>The capture date in a file's name (IMG_20240131_101500.jpg, Screenshot_2024-01-31-10-15-00.png), for Update modified.</summary>
public static class FileNameDate
{
    public static bool TryParse(string name, out DateTime date)
    {
        date = DateTime.MinValue;

        var match = AdbRegEx.RE_FILE_NAME_DATE().Match(name);
        if (!match.Success)
            return false;

        if (DateOnly.TryParseExact(match.Groups["Date"].Value, "yyyyMMdd", null, DateTimeStyles.None, out var day))
        {
            date = day.ToDateTime(TimeOnly.MinValue);
            if (TimeOnly.TryParseExact(match.Groups["Time"].Value, "HHmmss", null, DateTimeStyles.None, out var time))
                date = day.ToDateTime(time);

            return true;
        }

        return DateTime.TryParseExact(match.Groups["DnT"].Value, "yyyy-MM-dd-HH-mm-ss", null, DateTimeStyles.None, out date);
    }

    /// <summary>The date to set on a file: the one in its name, when that is earlier than <paramref name="modified"/>.</summary>
    public static DateTime? EarlierThanModified(string name, DateTime? modified)
    {
        if (modified is DateTime current && TryParse(name, out var date) && current > date)
            return date;

        return null;
    }
}

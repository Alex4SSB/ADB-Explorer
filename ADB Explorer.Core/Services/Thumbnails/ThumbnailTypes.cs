using System.Globalization;

namespace ADB_Explorer.Services;

public enum MediaType
{
    images,
    video,
}

public enum ThumbnailStep
{
    ReadingDatabase,
    CheckingUpdates,
    Pulling,
}

public enum ThumbnailSize
{
    /// <summary>Details / Explorer view - 16px, no thumbnails</summary>
    Disabled = 0,
    /// <summary>Drive view. For files should be 48px</summary>
    Tiles = 1,
    /// <summary>Content view - 32px</summary>
    Content = 2,
    Medium = 48,
    Large = 96,
    ExtraLarge = 192,
    Drag = 256,
}

/// <summary>An image or video's pixel dimensions.</summary>
public readonly record struct MediaResolution(double Width, double Height);

public record struct ThumbnailInfo(string Id,
                                   MediaType Type,
                                   MediaResolution? Resolution,
                                   TimeSpan? Duration,
                                   DateTime LastUpdate,
                                   string LocalFolder = "",
                                   double? FNumber = null,
                                   int? ISO = null,
                                   double? ExposureTime = null,
                                   int? Bitrate = null,
                                   long? FileSize = null)
{
    const string CsvDateFormat = "yyyy-MM-dd_HH:mm";

    static readonly TimeSpan MONTH = TimeSpan.FromDays(30);
    static readonly TimeSpan WEEK = TimeSpan.FromDays(7);
    static readonly TimeSpan DAY = TimeSpan.FromDays(1);
    static readonly TimeSpan HOUR = TimeSpan.FromHours(1);

    public readonly string ResolutionString => Resolution.HasValue ? $"{Resolution.Value.Width} × {Resolution.Value.Height}" : "";
    public readonly string DurationString => Duration.HasValue ? $"{Duration.Value.Hours:D2}:{Duration.Value.Minutes:D2}:{Duration.Value.Seconds:D2}" : "";
    public readonly string FNumberString => FNumber.HasValue ? $"ƒ/{FNumber.Value}" : "";
    public readonly string ISOString => ISO.HasValue ? $"ISO-{ISO.Value}" : "";
    public readonly string ExposureTimeString => ExposureTime.HasValue ? $"1/{(int)(1 / ExposureTime.Value)} {Strings.Resources.S_SECONDS_SHORT.Trim("{0}")}" : "";
    public readonly string BitrateString => Bitrate.HasValue ? string.Format(Strings.Resources.S_SECONDS_SHORT, $"{string.Format(Strings.Resources.KILO, Bitrate.Value / 1024)}/") : "";

    /// <summary>Holds only the file's image or video data (read when it was pushed), with no thumbnail of it.</summary>
    public readonly bool IsInfoOnly => string.IsNullOrEmpty(Id);

    /// <summary>This entry with the image or video data <paramref name="media"/> has, which wins over its own.</summary>
    public readonly ThumbnailInfo WithMediaInfo(ThumbnailInfo media) => this with
    {
        Resolution = media.Resolution ?? Resolution,
        Duration = media.Duration ?? Duration,
        FNumber = media.FNumber ?? FNumber,
        ISO = media.ISO ?? ISO,
        ExposureTime = media.ExposureTime ?? ExposureTime,
        Bitrate = media.Bitrate ?? Bitrate,
    };

    public readonly string ToCsv() => $"{Id}|{Type}|{Resolution?.Width}|{Resolution?.Height}|{Duration?.TotalMilliseconds}|{(LastUpdate == DateTime.MinValue ? null : LastUpdate.ToString(CsvDateFormat))}|{LocalFolder}|{FNumber}|{ISO}|{ExposureTime}|{Bitrate}|{FileSize}";

    public static ThumbnailInfo? FromCsv(string csv)
    {
        var parts = csv.Split('|');
        if (parts.Length < 6)
            return null;

        string id = parts[0];
        MediaType type = Enum.Parse<MediaType>(parts[1]);
        MediaResolution? resolution = null;
        if (double.TryParse(parts[2], out double width) && double.TryParse(parts[3], out double height))
            resolution = new(width, height);

        TimeSpan? duration = double.TryParse(parts[4], out double ms) ? TimeSpan.FromMilliseconds(ms) : null;

        DateTime lastUpdate = DateTime.TryParseExact(parts[5], CsvDateFormat, null, DateTimeStyles.None, out DateTime parsedDate)
            ? parsedDate
            : DateTime.MinValue;

        string localFolder = parts.Length > 6 ? parts[6] : "";
        double? fNumber = parts.Length > 7 && double.TryParse(parts[7], out double f) ? f : null;
        int? iso = parts.Length > 8 && int.TryParse(parts[8], out int i) ? i : null;
        double? exposureTime = parts.Length > 9 && double.TryParse(parts[9], out double e) ? e : null;
        int? bitrate = parts.Length > 10 && int.TryParse(parts[10], out int b) ? b : null;
        long? fileSize = parts.Length > 11 && long.TryParse(parts[11], out long bytes) ? bytes : null;

        return new(id, type, resolution, duration, lastUpdate, localFolder, fNumber, iso, exposureTime, bitrate, fileSize);
    }

    public readonly bool IsOverdue
    {
        get
        {
            var age = DateTime.Now - LastUpdate;

            return CoreData.Settings.ThumbsAge switch
            {
                AppSettingsBase.ThumbnailAge.OneHour => age > HOUR,
                AppSettingsBase.ThumbnailAge.OneDay => age > DAY,
                AppSettingsBase.ThumbnailAge.OneWeek => age > WEEK,
                AppSettingsBase.ThumbnailAge.OneMonth => age > MONTH,
                _ => false,
            };
        }
    }
}

/// <summary>A cache hit: the entry, and its local image file when one is there to decode.</summary>
public readonly record struct ThumbnailLookup(ThumbnailInfo Info, string? LocalFile);

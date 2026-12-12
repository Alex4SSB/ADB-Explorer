namespace ADB_Explorer.Models;

/// <summary>An installed app, as <c>pm list packages</c> shows it.</summary>
public partial class PackageBase : ObservableObject
{
    public enum PackageType
    {
        System,
        User,
    }

    public PackageBase(string name, PackageType type, long? uid, long? version, string path)
    {
        Name = name;
        Type = type;
        Uid = uid;
        Version = version;
        Path = path;
    }

    /// <summary>A <c>pm list packages -f [-U --show-versioncode]</c> line; null when it isn't one.</summary>
    public static (string Name, long? Uid, long? Version, string Path)? Parse(string line)
    {
        var match = AdbRegEx.RE_PACKAGE_LISTING().Match(line);
        if (!match.Success)
            return null;

        return (match.Groups["Name"].Value,
                long.TryParse(match.Groups["Uid"].Value, out var uid) ? uid : null,
                long.TryParse(match.Groups["Version"].Value, out var version) ? version : null,
                match.Groups["Path"].Value);
    }

    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>The installed APK on the device.</summary>
    [ObservableProperty]
    public partial string Path { get; set; }

    /// <summary>Serial of the device this package was listed from.</summary>
    public string? DeviceSerial { get; set; }

    /// <summary>Localized application label when known; otherwise the package id.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Label) ? Name : Label!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    public partial string? Label { get; set; }

    [ObservableProperty]
    public partial PackageType Type { get; set; }

    [ObservableProperty]
    public partial long? Uid { get; set; }

    [ObservableProperty]
    public partial long? Version { get; set; }

    [ObservableProperty]
    public partial string? VersionName { get; set; }

    [ObservableProperty]
    public partial DateTime? LastUpdateTime { get; set; }

    /// <summary>The launcher icon read from the APK; null until it's loaded, or when it has none.</summary>
    [ObservableProperty]
    public partial SkiaSharp.SKBitmap? IconBitmap { get; set; }

    /// <summary>True after an icon fetch finished, found or not; until then the icon shows as a placeholder.</summary>
    [ObservableProperty]
    public partial bool IconLoadCompleted { get; set; }

    partial void OnIconBitmapChanged(SkiaSharp.SKBitmap? value)
    {
        if (value is not null)
            IconLoadCompleted = true;
    }

    /// <summary>Raised by <see cref="InvalidateDisplayedIcon"/> unless a derived class handles it itself.</summary>
    public event EventHandler? DisplayedIconInvalidated;

    /// <summary>Redraws a shown icon whose look depends on the time, such as a clock's hands.</summary>
    public virtual void InvalidateDisplayedIcon() => DisplayedIconInvalidated?.Invoke(this, EventArgs.Empty);

    /// <summary>The version name, or the version code until the name is known.</summary>
    public string VersionText => string.IsNullOrEmpty(VersionName) ? $"{Version}" : VersionName;

    public override string ToString() => $"{Name}\n{Type}\n{Uid}\n{Version}\n{Path}";
}

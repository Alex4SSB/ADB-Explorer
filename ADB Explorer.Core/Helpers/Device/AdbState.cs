namespace ADB_Explorer.Helpers;

public enum AdbStatus
{
    NotFound,       // we don't know where to look
    PathInvalid,    // we know where to look but we'd rather not
    Compromised,    // we found it but we'd rather not execute it
    VersionUnknown, // it is safe but it doesn't report its version
    Outdated,       // it is definitely ADB but it is too old
    Valid           // all good
}

/// <summary>The adb executable in use and whether it passed the checks.</summary>
public partial class AdbState : ObservableObject
{
    public static AdbState Current { get; } = new();

    [ObservableProperty]
    public partial string Path { get; set; } = "";

    [ObservableProperty]
    public partial AdbStatus Status { get; set; } = AdbStatus.NotFound;

    [ObservableProperty]
    public partial Version? Version { get; set; }

    public string VersionString => $"v{Version}";

    /// <summary>What's wrong with adb, as the settings page shows it; null when it's valid.</summary>
    public string? StatusMessage => Status switch
    {
        AdbStatus.NotFound => string.Format(Strings.Resources.S_ADB_NOT_FOUND, Strings.Resources.S_SETTINGS_OVERRIDE_ADB),
        AdbStatus.PathInvalid => string.Format(Strings.Resources.S_ADB_PATH_INVALID, "ADB"),
        AdbStatus.Compromised => Strings.Resources.S_ADB_COMPROMISED,
        AdbStatus.VersionUnknown => Strings.Resources.S_MISSING_ADB_OVERRIDE,
        AdbStatus.Outdated => Strings.Resources.S_ADB_VERSION_LOW_OVERRIDE,
        _ => null,
    };

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        // Checks run off the UI thread, and the settings' ADB title missed changes raised there
        if (PlatformServices.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.Post(() => OnPropertyChanged(e));
            return;
        }

        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Version))
            OnPropertyChanged(nameof(VersionString));

        if (e.PropertyName == nameof(Status))
            OnPropertyChanged(nameof(StatusMessage));
    }
}

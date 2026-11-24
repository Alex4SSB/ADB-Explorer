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

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Version))
        {
            OnPropertyChanged(nameof(VersionString));
        }
    }
}

namespace ADB_Explorer.Models;

/// <summary>
/// App-wide state shared code reads, the Core counterpart of the Windows app's <c>Data</c>.
/// The Windows app keeps <see cref="Settings"/> pointing at its own settings object.
/// </summary>
public static class CoreData
{
    public static IAppSettings Settings { get; set; } = new DefaultAppSettings();

    /// <summary>The ID of the device the UI is showing, or <see langword="null"/>; set by the app.</summary>
    public static Func<string?> GetActiveDeviceId { get; set; } = () => null;

    /// <summary>adb commands run, when <see cref="IAppSettings.EnableLog"/> is on.</summary>
    public static ObservableCollection<Log> CommandLog { get; } = [];

    public static ObservableProperty<bool> IsLogPaused { get; } = new();

    /// <summary>Receives timing steps for debug load timing; set by the app.</summary>
    public static Action<string>? LoadStepMarker { get; set; }

    public static void MarkLoadStep(string step) => LoadStepMarker?.Invoke(step);
}

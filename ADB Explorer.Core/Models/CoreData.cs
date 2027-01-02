namespace ADB_Explorer.Models;

/// <summary>
/// App-wide state shared code reads, the Core counterpart of the Windows app's <c>Data</c>.
/// The Windows app keeps <see cref="Settings"/> pointing at its own settings object.
/// </summary>
public static class CoreData
{
    public static AppSettingsBase Settings { get; set; } = new();

    /// <summary>The device list, once the app has created it.</summary>
    public static Devices? Devices { get; set; }

    /// <summary>What device view-models ask the UI to do; set by the app.</summary>
    public static DeviceUiActions DeviceActions { get; set; } = new();

    /// <summary>What the navigation tree asks of the UI; set by the app.</summary>
    public static NavigationTreeActions TreeActions { get; set; } = new();

    /// <summary>The active explorer tab or pane, or <see langword="null"/>; set by the app.</summary>
    public static Func<ExplorerTabState?> GetActiveTab { get; set; } = () => null;

    /// <summary>Whether the app's explorer filter hides an item; set by the app.</summary>
    public static Func<FilePath, bool> IsHiddenByFilter { get; set; } = _ => false;

    /// <summary>The device the UI is showing, or <see langword="null"/>; set by the app.</summary>
    public static Func<LogicalDeviceViewModel?> GetActiveDevice { get; set; } = () => null;

    /// <summary>The ID of the device the UI is showing, or <see langword="null"/>.</summary>
    public static Func<string?> GetActiveDeviceId { get; set; } = () => GetActiveDevice()?.ID;

    /// <summary>The folder the active tab's search started from, or <see langword="null"/>; set by the app.</summary>
    public static Func<string?> GetSearchOriginPath { get; set; } = () => null;

    /// <summary>Friendly display names for special/drive paths, keyed by owning device.</summary>
    public static Dictionary<(string? DeviceId, string Path), string> CurrentDisplayNames { get; set; } = [];

    /// <summary>Cancelled when the open device closes; set by the app.</summary>
    public static Func<CancellationToken> GetDeviceToken { get; set; } = () => CancellationToken.None;

    /// <summary>Whether the UI is laid out right to left; set by the app.</summary>
    public static Func<bool> IsRightToLeft { get; set; } = () => false;

    /// <summary>adb commands run, when <see cref="AppSettingsBase.EnableLog"/> is on.</summary>
    public static LogCollection CommandLog { get; } = [];

    /// <summary>Writes <see cref="CommandLog"/> to a file while the user has that on.</summary>
    public static CommandLogFile LogFile { get; } = new(CommandLog);

    public static ObservableProperty<bool> IsLogPaused { get; } = new();

    /// <summary>Receives timing steps for debug load timing; set by the app.</summary>
    public static Action<string>? LoadStepMarker { get; set; }

    public static void MarkLoadStep(string step) => LoadStepMarker?.Invoke(step);
}

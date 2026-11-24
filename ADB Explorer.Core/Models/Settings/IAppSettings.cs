using System.Collections.ObjectModel;

namespace ADB_Explorer.Models;

/// <summary>
/// The settings shared code reads. The Windows app's <c>AppSettings</c> implements it;
/// a UI without its own settings store yet uses <see cref="DefaultAppSettings"/>.
/// </summary>
public interface IAppSettings : INotifyPropertyChanged
{
    string ManualAdbPath { get; }

    bool PollDevices { get; }

    bool PollDrives { get; }

    bool PollBattery { get; }

    bool EnableEmulatorDiscovery { get; }

    bool EnableWsa { get; }

    bool ShowLaunchWsaMessage { get; set; }

    bool EnableBusyBox { get; }

    bool EnableApk { get; }

    bool AutoRoot { get; }

    bool AutoOpen { get; }

    bool? UnrootOnDisconnect { get; set; }

    bool SaveDevices { get; }

    string? LastDevice { get; set; }

    Dictionary<string, string> CustomDeviceNames { get; }

    StorageDevice[] StorageDevices { get; set; }

    ObservableCollection<SavedLocationEntry> SavedLocations { get; }

    bool SearchCaseSensitive { get; }

    bool SearchContents { get; }

    bool SearchArchives { get; }

    FileSizeDisplay FileSizeMode { get; }

    int FileSizeDecimal { get; }

    /// <summary>Whether adb commands are added to the command log.</summary>
    bool EnableLog { get; }

    /// <summary>Whether the checks on the adb executable's path and signature are off for this session.</summary>
    bool DisableAdbRestrictionsActive { get; }

    /// <summary>Culture for numbers, dates and times.</summary>
    CultureInfo ActualFormatCulture { get; }
}

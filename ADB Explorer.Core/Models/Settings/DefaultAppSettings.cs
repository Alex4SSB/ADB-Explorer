using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.Models;

/// <summary>In-memory settings with the Windows app's defaults, kept until the next start.</summary>
public partial class DefaultAppSettings : ObservableObject, IAppSettings
{
    [ObservableProperty]
    public partial string ManualAdbPath { get; set; } = "";

    [ObservableProperty]
    public partial bool PollDevices { get; set; } = true;

    [ObservableProperty]
    public partial bool PollDrives { get; set; } = true;

    [ObservableProperty]
    public partial bool PollBattery { get; set; } = true;

    [ObservableProperty]
    public partial bool EnableEmulatorDiscovery { get; set; }

    [ObservableProperty]
    public partial bool EnableWsa { get; set; }

    [ObservableProperty]
    public partial bool ShowLaunchWsaMessage { get; set; } = true;

    [ObservableProperty]
    public partial bool EnableBusyBox { get; set; }

    [ObservableProperty]
    public partial bool EnableApk { get; set; }

    [ObservableProperty]
    public partial bool AutoRoot { get; set; }

    [ObservableProperty]
    public partial bool AutoOpen { get; set; }

    public bool? UnrootOnDisconnect { get; set; }

    [ObservableProperty]
    public partial bool SaveDevices { get; set; } = true;

    public string? LastDevice { get; set; }

    public Dictionary<string, string> CustomDeviceNames { get; set; } = [];

    public StorageDevice[] StorageDevices { get; set; } = [];

    public ObservableCollection<SavedLocationEntry> SavedLocations { get; set; } = [];

    [ObservableProperty]
    public partial bool SearchCaseSensitive { get; set; }

    [ObservableProperty]
    public partial bool SearchContents { get; set; }

    [ObservableProperty]
    public partial bool SearchArchives { get; set; }

    [ObservableProperty]
    public partial FileSizeDisplay FileSizeMode { get; set; } = FileSizeDisplay.KMG;

    [ObservableProperty]
    public partial int FileSizeDecimal { get; set; } = 1;

    [ObservableProperty]
    public partial bool EnableLog { get; set; }

    public bool DisableAdbRestrictionsActive { get; set; }

    public CultureInfo ActualFormatCulture { get; set; } = CultureInfo.CurrentCulture;
}

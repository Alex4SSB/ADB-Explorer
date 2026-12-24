namespace ADB_Explorer.Models;

/// <summary>
/// One explorer tab or split pane: its device, where it is, its back/forward history and its file-browsing session.
/// The Windows app's <c>ExplorerInstance</c> adds the tab strip and view state.
/// </summary>
public partial class ExplorerTabState : ObservableObject
{
    public ExplorerTabState()
        : this(new FileListBase())
    { }

    protected ExplorerTabState(FileListBase files)
    {
        Files = files;
        History = new(this);
    }

    /// <summary>Where this tab's file-browsing session is.</summary>
    public FileListBase Files { get; }

    public InstanceNavHistory History { get; }

    /// <summary>True while this tab's current history entry is an app page (Settings, Devices...) rather than a folder / drive.</summary>
    public bool IsShowingPage => History.Current?.IsPage is true;

    /// <summary>
    /// For a tab opened in the background, where its device opens once the tab is first switched to; null otherwise.
    /// Until then the tab strip shows it by this location.
    /// </summary>
    public AdbLocation? DeferredLocation
    {
        get;
        set
        {
            field = value;
            NotifyTabChanged();
        }
    }

    /// <summary>The location the tab shows: where the tab is, or where it will open.</summary>
    protected AdbLocation? ShownLocation => History.Current ?? DeferredLocation;

    public LogicalDeviceViewModel? Device
    {
        get;
        set
        {
            field = value;
            NotifyEffectiveDeviceChanged();
        }
    }

    /// <summary>This tab's own device once pinned to one, else the app-wide current device.</summary>
    public LogicalDeviceViewModel? EffectiveDevice => Device ?? CoreData.Devices?.Current;

    /// <summary>Call when the app-wide current device changes under a tab that tracks it.</summary>
    public virtual void NotifyEffectiveDeviceChanged()
    {
        OnPropertyChanged(nameof(EffectiveDevice));
        RefreshSavedItems();
    }

    /// <summary>Saved locations of this tab's own device - per tab, not shared, so switching
    /// tabs can never show another device's list.</summary>
    [ObservableProperty]
    public partial ObservableList<SavedLocation> SavedItems { get; set; } = [];

    /// <summary>Call when the saved locations change.</summary>
    public void RefreshSavedItems()
    {
        var deviceId = EffectiveDevice?.SavedLocationsKey;
        if (CoreData.Settings?.SavedLocations is not { } saved)
        {
            SavedItems = [];
            return;
        }

        SavedItems = [.. saved
            .Where(entry => entry.DeviceId == deviceId)
            .Select(entry => new SavedLocation(entry.Path, deviceId))];
    }

    /// <summary>Call after navigating this tab's <see cref="History"/>, which isn't observable itself.</summary>
    public virtual void NotifyTabChanged() => OnPropertyChanged(nameof(IsShowingPage));

    /// <summary>Whether this pane's directory listing is still running past its short grace period.</summary>
    [ObservableProperty]
    public partial bool IsListingUnfinished { get; set; }

    /// <summary>True until this tab is explicitly pointed at a device - while true, it follows <see cref="Devices.Current"/>.</summary>
    public bool TracksAppWideCurrentDevice { get; set; } = true;
}

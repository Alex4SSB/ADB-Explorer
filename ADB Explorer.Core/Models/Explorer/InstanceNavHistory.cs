namespace ADB_Explorer.Models;

/// <summary>
/// Per-tab back/forward history. Entries are folder / drive locations (stamped with their device)
/// or app pages, so one tab can walk through several devices and pages.
/// </summary>
public class InstanceNavHistory(ExplorerTabState owner)
{
    public List<AdbLocation> PathHistory { get; private set; } = [];

    /// <summary>The tab this history belongs to.</summary>
    public ExplorerTabState Owner => owner;

    /// <summary>Raised after the entries or the current one change, with the device the caller named.</summary>
    public event Action<LogicalDeviceViewModel?>? Changed;

    /// <summary>The last folder / drive location this tab's explorer showed - it stays as is while a page is on top.</summary>
    public AdbLocation? LastExplorerLocation { get; private set; }

    /// <summary>Gives a location the tab's current device, unless it's a page or already has one.</summary>
    public AdbLocation Stamp(AdbLocation location)
    {
        if (location.IsPage || location.DeviceId is not null)
            return location;

        return location.WithDevice(owner.EffectiveDevice?.ID);
    }

    private static bool IsReachable(AdbLocation entry)
    {
        // Its pane item is hidden and its tabs closed while the log is off
        if (entry.Location is Navigation.SpecialLocation.Log)
            return CoreData.Settings.EnableLog;

        if (entry.IsPage || entry.DeviceId is null)
            return true;

        return CoreData.Devices?.LogicalDeviceViewModels?.Any(device => device.Matches(entry.DeviceId) && device.Status is DeviceStatus.Ok) is true;
    }

    private void UpdateMenuHistory(LogicalDeviceViewModel? device) => Changed?.Invoke(device);

    /// <summary>Asks listeners to rebuild what they show from the history, e.g. after the recycle bin's empty/full state changes.</summary>
    public void Refresh(LogicalDeviceViewModel? device = null) => UpdateMenuHistory(device);

    private int _historyIndex = -1;

    /// <summary>
    /// Device path left when navigating back; consumed to restore selection in the parent listing.
    /// </summary>
    private string? _pendingSelectionPath;

    /// <summary>Returns and clears the path to select after a back-navigation completes.</summary>
    public string? TakePendingSelectionPath()
    {
        var path = _pendingSelectionPath;
        _pendingSelectionPath = null;
        return path;
    }

    /// <summary>
    /// The listed item to select after going back from <paramref name="path"/>: the item itself, or the archive the
    /// path was in when its folder is listed.
    /// </summary>
    public static T? FindBackItem<T>(IEnumerable<T> items, Func<T, string> pathOf, string path, string listedPath, string? deviceId) where T : class
    {
        if (items.FirstOrDefault(item => pathOf(item) == path) is { } exact)
            return exact;

        if (deviceId is null || ArchivePath.IsArchivePath(listedPath, deviceId) || !ArchivePath.IsArchivePath(path, deviceId))
            return null;

        var archive = ArchivePath.GetArchivePath(path, deviceId);

        return items.FirstOrDefault(item => pathOf(item) == archive);
    }

    /// <summary>Nearest entry in the given direction whose device is still connected, or -1.</summary>
    private int FindReachable(int step)
    {
        for (var i = _historyIndex + step; i >= 0 && i < PathHistory.Count; i += step)
        {
            if (IsReachable(PathHistory[i]))
                return i;
        }

        return -1;
    }

    public bool BackAvailable => FindReachable(-1) >= 0;

    public bool ForwardAvailable => FindReachable(1) >= 0;

    public AdbLocation? GoBack(LogicalDeviceViewModel? device = null)
    {
        var target = FindReachable(-1);
        if (target < 0)
            return null;

        var departed = PathHistory[_historyIndex].Path;
        _pendingSelectionPath = string.IsNullOrEmpty(departed) ? null : departed;

        _historyIndex = target;

        UpdateMenuHistory(device);

        return PathHistory[_historyIndex];
    }

    public AdbLocation? GoForward(LogicalDeviceViewModel? device = null)
    {
        var target = FindReachable(1);
        if (target < 0)
            return null;

        _pendingSelectionPath = null;

        _historyIndex = target;

        UpdateMenuHistory(device);

        return PathHistory[_historyIndex];
    }

    public AdbLocation? Current => PathHistory.Count > 0 ? PathHistory[_historyIndex] : null;

    public void Navigate(string path, LogicalDeviceViewModel? device = null) => Navigate(new AdbLocation(path), device);

    public void Navigate(Navigation.SpecialLocation location, LogicalDeviceViewModel? device = null) => Navigate(new AdbLocation(location), device);

    /// <summary>For any non back / forward navigation.</summary>
    public void Navigate(AdbLocation path, LogicalDeviceViewModel? device = null)
    {
        path = Stamp(path);

        if (!path.IsPage)
            LastExplorerLocation = path;

        if (PathHistory.Count > 0 && path.Equals(PathHistory[_historyIndex]))
        {
            return;
        }

        _pendingSelectionPath = null;

        if (_historyIndex < PathHistory.Count - 1)
        {
            PathHistory.RemoveRange(_historyIndex + 1, PathHistory.Count - _historyIndex - 1);
        }

        PathHistory.Add(path);
        _historyIndex++;

        UpdateMenuHistory(device);
    }

    /// <summary>Records a search; refining the one already current rewrites its entry instead of adding one per keystroke.</summary>
    public void NavigateSearch(AdbLocation search, LogicalDeviceViewModel? device = null)
    {
        search = Stamp(search);

        if (Current is not { Location: Navigation.SpecialLocation.SearchMode } current
            || current.DeviceId != search.DeviceId
            || current.SearchOrigin != search.SearchOrigin
            || current.Equals(search))
        {
            Navigate(search, device);
            return;
        }

        _pendingSelectionPath = null;

        if (_historyIndex < PathHistory.Count - 1)
            PathHistory.RemoveRange(_historyIndex + 1, PathHistory.Count - _historyIndex - 1);

        PathHistory[_historyIndex] = search;
        LastExplorerLocation = search;

        UpdateMenuHistory(device);
    }

    public void Reset()
    {
        PathHistory.Clear();
        _historyIndex = -1;
        _pendingSelectionPath = null;
        LastExplorerLocation = null;

        UpdateMenuHistory(null);
    }
}

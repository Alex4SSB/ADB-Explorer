using ADB_Explorer.Models.Icons;

namespace ADB_Explorer.Models;

/// <summary>A place a tab can show: a device folder or drive, a special location, a search or an app page.</summary>
public class AdbLocation : Navigation
{
    public AdbLocation(SpecialLocation location)
    {
        Location = location;
    }

    public AdbLocation(string path)
    {
        var specialLocation = LocationFromString(path);
        if (specialLocation is not SpecialLocation.None)
            Location = specialLocation;
        else
            Path = path;
    }

    private AdbLocation(AdbLocation other)
    {
        Path = other.Path;
        Location = other.Location;
        SearchQuery = other.SearchQuery;
        SearchOrigin = other.SearchOrigin;
    }

    public string Path { get; private set; } = "";

    public SpecialLocation Location { get; private set; }

    /// <summary>For a search-mode location, the text that was searched for.</summary>
    public string? SearchQuery { get; private set; }

    /// <summary>For a search-mode location, the folder the search started from.</summary>
    public string? SearchOrigin { get; private set; }

    /// <summary>A search-mode location's query and what it is, or null when it has no query.</summary>
    public string? SearchTitle => string.IsNullOrEmpty(SearchQuery)
        ? null
        : $"{SearchQuery} - {Strings.Resources.S_SEARCH}";

    public static AdbLocation ForSearch(string query, string origin) =>
        new(SpecialLocation.SearchMode) { SearchQuery = query, SearchOrigin = origin };

    /// <summary>The device this location belongs to, once it's part of a tab's history. Null for pages and not-yet-stamped locations.</summary>
    public string? DeviceId { get; private set; }

    public AdbLocation WithDevice(string? deviceId) => new(this) { DeviceId = deviceId };

    /// <summary>The locations shown by an app page rather than by the explorer.</summary>
    public static readonly IReadOnlySet<SpecialLocation> PageLocations = new HashSet<SpecialLocation>
    {
        SpecialLocation.Devices,
        SpecialLocation.Settings,
        SpecialLocation.Terminal,
        SpecialLocation.Operations,
        SpecialLocation.Log,
    };

    public bool IsPage => PageLocations.Contains(Location);

    /// <summary>Each page's icon where a location shows one (tab, history, breadcrumb), as in the Windows app.</summary>
    public static readonly IReadOnlyDictionary<SpecialLocation, AppIcon> PageIcons = new Dictionary<SpecialLocation, AppIcon>
    {
        [SpecialLocation.Devices] = AppIcon.PhoneTablet,
        [SpecialLocation.Settings] = AppIcon.Settings,
        [SpecialLocation.Terminal] = AppIcon.Console,
        [SpecialLocation.Operations] = AppIcon.ClipboardTasks,
        [SpecialLocation.Log] = AppIcon.BulletList,
    };

    public LogicalDeviceViewModel? DeviceFor(LogicalDeviceViewModel? fallback)
    {
        if (DeviceId is null)
            return fallback;

        return CoreData.Devices?.LogicalDeviceViewModels?.FirstOrDefault(device => device.Matches(DeviceId));
    }

    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrEmpty(Path))
                return Path;

            return Location switch
            {
                SpecialLocation.RecycleBin => AbstractDrive.GetDriveDisplayName(AbstractDrive.DriveType.Trash),
                SpecialLocation.PackageDrive => AbstractDrive.GetDriveDisplayName(AbstractDrive.DriveType.Package),
                SpecialLocation.Back or SpecialLocation.Forward or SpecialLocation.Up => Location.ToString(),
                SpecialLocation.DriveView => Strings.Resources.S_BUTTON_DRIVES,
                SpecialLocation.SearchMode => SearchResultsLabel(DeviceFor(null)),
                SpecialLocation.devNull => Strings.Resources.S_LOCATION_PERM_DEL,
                SpecialLocation.Unknown => Strings.Resources.S_LOCATION_NA,
                SpecialLocation.Devices => Strings.Resources.S_BUTTON_DEVICES,
                SpecialLocation.Settings => Strings.Resources.S_SETTINGS_TITLE,
                SpecialLocation.Terminal => Strings.Resources.S_TERMINAL,
                SpecialLocation.Operations => Strings.Resources.S_ACTION_OPERATION_PLURAL,
                SpecialLocation.Log => Strings.Resources.S_BUTTON_LOG,
                SpecialLocation.Windows => "Windows",
                _ => "",
            };
        }
    }

    public string BreadcrumbLabel => GetBreadcrumbLabel(CoreData.GetActiveDevice());

    /// <summary>Same as <see cref="BreadcrumbLabel"/>, against an explicit device - see the Windows app's <c>GetIcon</c>.</summary>
    public string GetBreadcrumbLabel(LogicalDeviceViewModel? device)
    {
        device = DeviceFor(device);

        if (IsPage)
            return DisplayName;

        if (!string.IsNullOrEmpty(Path) && ArchivePath.IsArchivePath(Path, device?.ID))
            return ArchivePath.GetBreadcrumbLabel(Path, device?.ID);

        if (Location is SpecialLocation.SearchMode)
            return SearchResultsLabel(device);

        return GetNavigationName(device);
    }

    public bool IsNavigable
    {
        get
        {
            if (!string.IsNullOrEmpty(Path))
                return true;

            return Location switch
            {
                SpecialLocation.DriveView => true,
                SpecialLocation.Back => true,
                SpecialLocation.Forward => true,
                SpecialLocation.Up => true,
                SpecialLocation.RecycleBin => true,
                SpecialLocation.PackageDrive => true,
                SpecialLocation.SearchMode => true,
                _ => IsPage,
            };
        }
    }

    public bool IsNoneOrNavigable
    {
        get
        {
            if (!string.IsNullOrEmpty(Path))
                return true;

            return Location is SpecialLocation.None || IsNavigable;
        }
    }

    public string StringFromLocation() => !string.IsNullOrEmpty(Path)
        ? Path
        : StringFromLocation(Location);

    private string SearchResultsLabel(LogicalDeviceViewModel? device)
    {
        var root = SearchOrigin ?? CoreData.GetSearchOriginPath();
        if (string.IsNullOrEmpty(root))
            return Strings.Resources.S_SEARCH;

        var pathLabel = CoreData.CurrentDisplayNames.TryGetValue((device?.ID ?? CoreData.GetActiveDeviceId(), root), out var displayName)
            ? displayName
            : PathHelper.GetFullName(root);

        return string.Format(Strings.Resources.S_SEARCH_RESULTS_IN, pathLabel);
    }

    public string HistoryName => GetHistoryName(CoreData.GetActiveDevice());

    /// <summary>Same as <see cref="HistoryName"/>, against an explicit device - see the Windows app's <c>GetIcon</c>.</summary>
    public string GetHistoryName(LogicalDeviceViewModel? device)
    {
        device = DeviceFor(device);

        if (SearchTitle is { } searchTitle)
            return searchTitle;

        if (CoreData.CurrentDisplayNames.TryGetValue((device?.ID, DisplayName), out var name))
            return name;

        return DisplayName;
    }

    public string NavigationName => GetNavigationName(CoreData.GetActiveDevice());

    /// <summary>Same as <see cref="NavigationName"/>, against an explicit device - see the Windows app's <c>GetIcon</c>.</summary>
    public string GetNavigationName(LogicalDeviceViewModel? device)
    {
        device = DeviceFor(device);

        if (IsPage)
            return DisplayName;

        // The device's own name, not the display-name cache, which is only filled once its
        // props are loaded and can be emptied while another device is being opened.
        if (Location is SpecialLocation.DriveView && device is not null)
            return device.Name;

        if (CoreData.CurrentDisplayNames.TryGetValue((device?.ID, StringFromLocation(Location)), out var name))
            return name;

        if (CoreData.CurrentDisplayNames.TryGetValue((device?.ID, DisplayName), out var display))
            return display;

        return PathHelper.GetFullName(DisplayName);
    }

    public override bool Equals(object? other)
    {
        if (other is not AdbLocation location)
            return false;

        if (IsPage || location.IsPage)
            return Location == location.Location;

        if (DeviceId != location.DeviceId)
            return false;

        if (Location is SpecialLocation.SearchMode && location.Location is SpecialLocation.SearchMode)
            return SearchQuery == location.SearchQuery && SearchOrigin == location.SearchOrigin;

        if (string.IsNullOrEmpty(Path) && string.IsNullOrEmpty(location.Path))
            return Location == location.Location;

        return Path == location.Path;
    }

    public override int GetHashCode() => 
        HashCode.Combine(Path, Location, DeviceId, SearchQuery, SearchOrigin);

    /// <summary>Splits a location into its breadcrumb locations: drive view, drive, folders, archive levels, search.</summary>
    public static IEnumerable<AdbLocation> SeparatePath(string path, LogicalDeviceViewModel? device = null)
    {
        string current = path;

        var driveView = AdbLocation.StringFromLocation(Navigation.SpecialLocation.DriveView);
        if (path.StartsWith(driveView))
        {
            yield return new(Navigation.SpecialLocation.DriveView);
            current = current[driveView.Length..];
        }

        if (current.Length == 0)
            yield break;

        var searchModePath = AdbLocation.StringFromLocation(Navigation.SpecialLocation.SearchMode);
        if (current.EndsWith(searchModePath, StringComparison.Ordinal))
        {
            var pathBeforeSearch = current.Length == searchModePath.Length
                ? ""
                : current[..^searchModePath.Length];

            if (!string.IsNullOrEmpty(pathBeforeSearch))
            {
                foreach (var loc in SeparatePath($"{driveView}{pathBeforeSearch}", device))
                {
                    if (loc.Location is Navigation.SpecialLocation.DriveView)
                        continue;

                    yield return loc;
                }
            }

            yield return new(Navigation.SpecialLocation.SearchMode);
            yield break;
        }

        if (AdbLocation.LocationFromString(current) is Navigation.SpecialLocation special
            and not Navigation.SpecialLocation.None)
        {
            yield return new(special);
            yield break;
        }

        var deviceId = device?.ID;
        var pairs = CoreData.CurrentDisplayNames.Where(kv => kv.Key.DeviceId == deviceId && current.StartsWith(kv.Key.Path));
        var drive = pairs.Count() > 1
            ? pairs.OrderBy(kv => kv.Key.Path.Length).Last()
            : pairs.FirstOrDefault();

        if (string.IsNullOrEmpty(drive.Key.Path))
            yield break;

        yield return new(drive.Key.Path);

        if (current.Length == 0)
            yield break;

        var index = drive.Key.Path.Length;

        if (current.Length == index)
            yield break;

        var tail = current[index..].TrimStart('/');
        if (string.IsNullOrEmpty(tail))
            yield break;

        var fullPath = PathHelper.ConcatPaths(drive.Key.Path, tail);
        var prefix = drive.Key.Path;

        if (ArchivePath.TryParse(fullPath, out var archivePath, out var internalPath, deviceId))
        {
            var afterDrive = archivePath[drive.Key.Path.Length..].TrimStart('/');
            var deviceSegments = afterDrive.Split('/', StringSplitOptions.RemoveEmptyEntries);

            foreach (var segment in deviceSegments[..Math.Max(0, deviceSegments.Length - 1)])
            {
                prefix = $"{prefix.TrimEnd('/')}/{segment}";
                yield return new(prefix);
            }

            yield return new(ArchivePath.Join(archivePath, ""));

            if (!string.IsNullOrEmpty(internalPath))
            {
                var internalPrefix = "";
                foreach (var segment in internalPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
                {
                    internalPrefix = string.IsNullOrEmpty(internalPrefix)
                        ? segment
                        : $"{internalPrefix}/{segment}";
                    yield return new(ArchivePath.Join(archivePath, internalPrefix));
                }
            }

            yield break;
        }

        // Trimmed, or the root drive "/" would give "//system"
        foreach (var segment in tail.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            prefix = $"{prefix.TrimEnd('/')}/{segment}";
            yield return new(prefix);
        }
    }
}

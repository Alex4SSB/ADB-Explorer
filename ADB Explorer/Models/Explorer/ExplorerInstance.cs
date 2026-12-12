namespace ADB_Explorer.Models;

/// <summary>
/// Per-tab explorer state: the file-browsing session (<see cref="FileList"/>), its own
/// navigation history, and the view state its explorer content binds to (sort, thumbnails,
/// view mode, selection), on top of the shared <see cref="ExplorerTabState"/>. One instance is active app-wide, via <see cref="Data.ActiveExplorerInstance"/>.
/// </summary>
public partial class ExplorerInstance : ExplorerPane<ExplorerInstance>
{
    public ExplorerInstance()
        : base(new FileList())
    {
        History.Changed += device => MenuHistory.Value = BuildMenuHistory(device);
    }

    public FileList FileList => (FileList)Files;

    /// <summary>This tab's history entries other than the current one, as menu items.</summary>
    public ObservableProperty<IEnumerable<SubMenu>> MenuHistory { get; } = new() { Value = [] };

    private IEnumerable<SubMenu> BuildMenuHistory(LogicalDeviceViewModel? device)
    {
        var entries = History.PathHistory
            .Distinct()
            .Where(path => !path.Equals(History.Current))
            .ToList();

        var spansDevices = History.PathHistory
            .Select(path => path.DeviceId)
            .OfType<string>()
            .Distinct()
            .Skip(1)
            .Any();

        return entries.Select(path => path.GetIconSubMenu(device, spansDevices));
    }

    /// <summary>Call when the app-wide current device changes under a tab that tracks it.</summary>
    public override void NotifyEffectiveDeviceChanged()
    {
        base.NotifyEffectiveDeviceChanged();
        RefreshSavedItems();
    }

    /// <summary>Saved locations of this tab's own device - per tab, not shared, so switching
    /// tabs can never show another device's list.</summary>
    [ObservableProperty]
    public partial ObservableList<SavedLocation> SavedItems { get; set; } = [];

    public void RefreshSavedItems()
    {
        var deviceId = EffectiveDevice?.SavedLocationsKey;
        if (Data.Settings.SavedLocations is not { } saved)
        {
            SavedItems = [];
            return;
        }

        SavedItems = [.. saved
            .Where(entry => entry.DeviceId == deviceId)
            .Select(entry => new SavedLocation(entry.Path, deviceId))];
    }

    protected override bool IsRightToLeft => Data.RuntimeSettings.IsRTL;

    // The folder's search is named as a search of all subfolders is
    protected override string? OwnLabelOverride => FileList.Actions.IsFolderFilter && ShownLocation is { } location
        ? AdbLocation.ForSearch(FileList.Actions.ExplorerFilter.Trim(), location.Path ?? "").GetBreadcrumbLabel(EffectiveDevice)
        : null;

    public override void NotifyTabLabelChanged()
    {
        base.NotifyTabLabelChanged();
        NotifyTooltipChanged();
    }

    /// <summary>Tab-strip tooltip: both panes' paths (" | ") while the tab is split.</summary>
    public string TabTooltipPath
    {
        get
        {
            var own = OwnTooltipPath;
            if (SplitInstance is not { } split)
                return own;

            var other = split.OwnTooltipPath;
            if (own.Length == 0)
                return other;

            if (other.Length == 0)
                return own;

            // The tooltip always reads left to right, and in right-to-left the first pane is on the right.
            if (Data.RuntimeSettings.IsRTL)
                return $"{other} | {own}";

            return $"{own} | {other}";
        }
    }

    /// <summary>Full current path for the tab strip's tooltip - empty for a special location, whose
    /// short name is already everything there is to show.</summary>
    private string OwnTooltipPath
    {
        get
        {
            if (History.Current is { Location: Navigation.SpecialLocation.SearchMode } search)
            {
                // Reads like the search's breadcrumb; the device is only named when tabs aren't all on one.
                var label = search.GetBreadcrumbLabel(EffectiveDevice);
                var spansDevices = App.Services.GetService<ExplorerTabsViewModel>() is { SpansMultipleDevices: true };
                if (EffectiveDevice is { } searchDevice && spansDevices)
                    return $"{searchDevice.Name} - {label}";

                return label;
            }

            var path = ShownLocation?.Path ?? "";
            if (path == AdbExplorerConst.RECYCLE_PATH)
                path = AbstractDrive.GetDriveDisplayName(AbstractDrive.DriveType.Trash);

            if (path.Length == 0 || EffectiveDevice is not { } device)
                return path;

            // Which device a path belongs to only needs saying when tabs aren't all on one.
            return App.Services.GetService<ExplorerTabsViewModel>() is { SpansMultipleDevices: true }
                ? $"{device.Name} - {path}"
                : path;
        }
    }

    /// <summary>Call when whether the tabs span several devices may have changed.</summary>
    public void NotifyTooltipChanged()
    {
        OnPropertyChanged(nameof(TabTooltipPath));
        OnPropertyChanged(nameof(TabTooltipFlowDirection));
    }

    /// <summary>Paths always read left to right; a search's localized text follows the app's own direction.</summary>
    public FlowDirection TabTooltipFlowDirection
    {
        get
        {
            var isSearch = History.Current is { Location: Navigation.SpecialLocation.SearchMode };
            if (isSearch && SplitInstance is null && Data.RuntimeSettings.IsRTL)
                return FlowDirection.RightToLeft;

            return FlowDirection.LeftToRight;
        }
    }

    /// <summary>Tab-strip icon, resolved against this tab's own device rather than the app-wide
    /// current one. Drive roots and special locations use their own icon; a plain folder falls
    /// back to the same special-folder-aware icon the Explorer list itself uses.</summary>
    public BaseIcon? TabIcon
    {
        get
        {
            if (ShownLocation is not { } location)
                return new BaseIcon(FileIconProvider.GetPhoneIcon(16), 16);

            return location.GetIconOrFolderIcon(EffectiveDevice);
        }
    }

    /// <summary>Call after navigating this tab's <see cref="History"/> so the tab strip refreshes -
    /// History itself isn't observable.</summary>
    public override void NotifyTabChanged()
    {
        base.NotifyTabChanged();
        OnPropertyChanged(nameof(TabIcon));
        TabPageSync.ShowTabPage(this);
    }

    [ObservableProperty]
    public partial bool IsSearchExpanded { get; set; }

    [ObservableProperty]
    public partial ICollectionView ExplorerItemsSource { get; set; }

    [ObservableProperty]
    public partial IEnumerable<IBrowserItem> ExplorerSource { get; set; }

    [ObservableProperty]
    public partial ICollectionView DriveItemsSource { get; set; }

    [ObservableProperty]
    public partial ListSortDirection? SortDirection { get; set; }

    [ObservableProperty]
    public partial SortingSelector.SortingProperty? SortedColumn { get; set; }

    [ObservableProperty]
    public partial ListSortDirection? PackageTypeColumnSortDirection { get; set; }

    [ObservableProperty]
    public partial bool IsIconView { get; set; } = false;

    [ObservableProperty]
    public partial bool IsContentView { get; set; } = false;

    [ObservableProperty]
    public partial NavigationBox.ViewMode NavigationBoxMode { get; set; }

    [ObservableProperty]
    public partial bool IsSearchBoxFiltered { get; set; }

    [ObservableProperty]
    public partial ThumbnailSize CurrentThumbsSize { get; set; }

    public int FirstSelectedIndex { get; set; } = -1;

    public int CurrentSelectedIndex { get; set; } = -1;

    public int NextSelectedIndex { get; set; }

    public bool IsMenuOpen { get; set; }

    public bool SelectionInProgress { get; set; }

    /// <summary>Sets index to First, Current, and Next.</summary>
    public void SetIndexSingle(int value)
    {
        FirstSelectedIndex = value;
        CurrentSelectedIndex = value;
        NextSelectedIndex = value;
    }
}

/// <summary>The Windows app's menu of a tab's history.</summary>
public static class InstanceNavHistoryMenus
{
    extension(InstanceNavHistory history)
    {
        /// <summary>This tab's history entries other than the current one, as menu items.</summary>
        public ObservableProperty<IEnumerable<SubMenu>> MenuHistory => ((ExplorerInstance)history.Owner).MenuHistory;

        /// <summary>Rebuilds history menu icons, e.g. after the recycle bin's empty/full state changes.</summary>
        public void RefreshMenuHistory(LogicalDeviceViewModel? device = null) => history.Refresh(device);
    }
}

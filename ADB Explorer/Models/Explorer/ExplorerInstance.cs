namespace ADB_Explorer.Models;

/// <summary>Which edge of a tab's page area a new split pane is placed against.</summary>
public enum SplitSide
{
    Left,
    Right,
    Top,
    Bottom,
}

public static class SplitSideExtensions
{
    /// <summary>The pane goes above or below the tab's own, rather than beside it.</summary>
    public static bool IsStacked(this SplitSide side) => side is SplitSide.Top or SplitSide.Bottom;

    /// <summary>The pane takes the tab's own place in the list, the left or top one.</summary>
    public static bool IsFirst(this SplitSide side) => side is SplitSide.Left or SplitSide.Top;
}

/// <summary>
/// Per-tab explorer state: the file-browsing session (<see cref="FileList"/>), its own
/// navigation history, and the view state its explorer content binds to (sort, thumbnails,
/// view mode, selection), on top of the shared <see cref="ExplorerTabState"/>. One instance is active app-wide, via <see cref="Data.ActiveExplorerInstance"/>.
/// </summary>
public partial class ExplorerInstance : ExplorerTabState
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
        NotifyOwnerTabChanged();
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

    /// <summary>Tab-strip label: this pane's own label, joined with the split view's second
    /// pane's label (" | ") while the tab is split.</summary>
    public string TabDisplayName
    {
        get
        {
            if (SplitInstance is not { } split)
            {
                if (Data.RuntimeSettings.IsRTL)
                    return TextHelper.GuardLtrInRtl(OwnDisplayName);

                return OwnDisplayName;
            }

            // In right-to-left the first pane is on the right; the marks make even left-to-right names read from there.
            if (Data.RuntimeSettings.IsRTL)
                return $"{TextHelper.GuardLtrInRtl(OwnDisplayName)}{TextHelper.RTL_MARK} | {TextHelper.RTL_MARK}{TextHelper.GuardLtrInRtl(split.OwnDisplayName)}";

            return $"{OwnDisplayName} | {split.OwnDisplayName}";
        }
    }

    /// <summary>This pane's label: whatever the nav tree would show for this same node - the device
    /// name for drive view, a drive's own name (Internal storage, SD card...) for its root, this
    /// tab's current folder name for a plain path, or a placeholder before it has navigated anywhere.</summary>
    private string OwnDisplayName
    {
        get
        {
            if (ShownLocation is not { } location)
                return EffectiveDevice?.Name ?? Strings.Resources.S_NEW_TAB;

            if (location.IsPage)
                return location.DisplayName;

            if (location.SearchTitle is { } searchTitle)
                return searchTitle;

            if (location.Location is Navigation.SpecialLocation.DriveView)
                return EffectiveDevice?.Name ?? location.GetHistoryName(EffectiveDevice);

            if (string.IsNullOrEmpty(location.Path))
                return location.GetHistoryName(EffectiveDevice);

            if (location.Path == AdbExplorerConst.RECYCLE_PATH)
                return AbstractDrive.GetDriveDisplayName(AbstractDrive.DriveType.Trash);

            if (EffectiveDevice?.Drives.FirstOrDefault(d => d.Path == location.Path) is { } drive)
                return drive.DisplayName;

            return NavigationTreeNode.FolderDisplayName(location.Path, EffectiveDevice?.ID);
        }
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
        OnPropertyChanged(nameof(TabDisplayName));
        NotifyTooltipChanged();
        OnPropertyChanged(nameof(TabIcon));

        NotifyOwnerTabChanged();
        TabPageSync.ShowTabPage(this);
    }

    /// <summary>A split view's second pane feeds its tab's merged label, so the tab refreshes too.</summary>
    private void NotifyOwnerTabChanged()
    {
        if (SplitOwner is not { } owner)
            return;

        owner.OnPropertyChanged(nameof(TabDisplayName));
        owner.NotifyTooltipChanged();
    }

    /// <summary>The second pane shown beside this tab's own while it is in split view, else null.</summary>
    public ExplorerInstance? SplitInstance
    {
        get;
        set
        {
            if (!FieldHelper.TrySet(ref field, value))
                return;

            OnPropertyChanged(nameof(TabDisplayName));
            NotifyTooltipChanged();
        }
    }

    /// <summary>Whether this tab's split view has its panes one above the other instead of side by side.</summary>
    public bool IsSplitStacked { get; set; }

    /// <summary>For a split view's second pane, the tab that hosts it; null for a tab's own instance.</summary>
    public ExplorerInstance? SplitOwner { get; set; }

    /// <summary>The tab this instance belongs to - itself, unless it is a split view's second pane.</summary>
    public ExplorerInstance OwningTab => SplitOwner ?? this;

    /// <summary>The pane last focused in this tab, restored when the tab is switched back to.</summary>
    public ExplorerInstance? LastFocusedPane { get; set; }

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
    public partial ThumbnailService.ThumbnailSize CurrentThumbsSize { get; set; }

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

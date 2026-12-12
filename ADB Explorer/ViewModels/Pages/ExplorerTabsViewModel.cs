namespace ADB_Explorer.ViewModels.Pages;

/// <summary>
/// Owns the Explorer's open tabs; the tab and split rules are Core's <see cref="ExplorerTabsBase{TPane}"/>.
/// <see cref="Data.ActiveExplorerInstance"/> always mirrors <see cref="ExplorerTabsBase{TPane}.FocusedPane"/>
/// (the active tab, or its split view's second pane), so every Data.*/NavHistory call site means the focused pane.
/// </summary>
public partial class ExplorerTabsViewModel : ExplorerTabsBase<ExplorerInstance>
{
    private readonly HashSet<ExplorerInstance> _watchedTabs = [];

    public ExplorerTabsViewModel()
    {
        Data.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.EnableLog) && !Data.Settings.EnableLog)
                App.SafeInvoke(() => ClosePage(typeof(Views.Pages.LogPage)));
        };
    }

    protected override ExplorerInstance CreatePane() => new();

    /// <summary>The first tab is the app-wide default instance everything is already wired to.</summary>
    protected override ExplorerInstance CreateFirstTab() => Data.ActiveExplorerInstance;

    protected override void OnPaneFocused(ExplorerInstance pane) => Data.ActiveExplorerInstance = pane;

    protected override void StopPane(ExplorerInstance pane) => pane.FileList.DirList?.Stop();

    /// <summary>Points the focused pane's explorer content at the location <paramref name="source"/> shows, through the app-wide navigation signals that only the focused one reacts to.</summary>
    protected override void NavigateFocusedPaneLike(ExplorerInstance source)
    {
        Data.RequestExplorer(ExplorerRequest.InitLister);

        if (source.FileList.Actions.IsDriveViewVisible)
            Data.RequestExplorer(ExplorerRequest.DriveViewNav);
        else if (!string.IsNullOrEmpty(source.FileList.Path))
            Data.RequestPathNavigation(source.FileList.Path);
    }

    protected override void PrepareNewTab(ExplorerInstance tab, AppSettings.NewTabLocationMode mode, ExplorerInstance? source)
    {
        if (mode is AppSettings.NewTabLocationMode.DuplicateCurrentTab && source is not null)
            tab.FileList.Path = source.FileList.Path;
    }

    protected override void ShowNewTab(ExplorerInstance tab, AppSettings.NewTabLocationMode mode, ExplorerInstance? source)
    {
        // ActiveTab is now this instance, so these (guarded) app-wide signals reach its explorer content.
        Data.RequestExplorer(ExplorerRequest.InitLister);

        if (mode is AppSettings.NewTabLocationMode.DriveView)
            Data.RequestExplorer(ExplorerRequest.DriveViewNav);
        else if (mode is AppSettings.NewTabLocationMode.DuplicateCurrentTab && !string.IsNullOrEmpty(tab.FileList.Path))
            Data.RequestPathNavigation(tab.FileList.Path);
    }

    private static bool ShowsPage(ExplorerInstance pane, Type pageType) => pane.History.Current?.PageType == pageType;

    /// <summary>Closes every tab and pane showing <paramref name="pageType"/>; the last tab left goes back to its explorer instead.</summary>
    public void ClosePage(Type pageType)
    {
        foreach (var tab in Tabs.ToList())
        {
            if (tab.SplitInstance is { } split && ShowsPage(split, pageType))
                CloseSplit(tab);

            if (!ShowsPage(tab, pageType))
                continue;

            if (tab.SplitInstance is not null)
                ClosePane(tab, closeFirst: true);
            else if (Tabs.Count > 1)
                CloseTab(tab);
            else
                LeavePage(tab);
        }
    }

    /// <summary>Shows the tab's explorer again, where it was left under the page - or its drives if it never browsed.</summary>
    private void LeavePage(ExplorerInstance tab)
    {
        if (tab.History.LastExplorerLocation is { } location)
        {
            tab.History.Navigate(location);
            tab.NotifyTabChanged();
            return;
        }

        FocusPane(tab);
        Data.RequestNavigation(new(Navigation.SpecialLocation.DriveView));
    }

    protected override void OnTabsChanged()
    {
        foreach (var gone in _watchedTabs.Except(AllInstances).ToList())
        {
            gone.PropertyChanged -= Tab_PropertyChanged;
            _watchedTabs.Remove(gone);
        }

        foreach (var tab in AllInstances)
        {
            if (_watchedTabs.Add(tab))
                tab.PropertyChanged += Tab_PropertyChanged;
        }

        RefreshTooltips();
    }

    private void Tab_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExplorerInstance.EffectiveDevice))
            RefreshTooltips();
    }

    private void RefreshTooltips()
    {
        foreach (var tab in Tabs)
            tab.NotifyTooltipChanged();
    }

    /// <summary>
    /// A tab opened in the background opens its device once switched to - after everything following the
    /// active tab has, so the window shows its content first, as when a tab is opened in front.
    /// </summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName is nameof(ActiveTab) && ActiveTab is { DeferredLocation: not null } tab)
            DeviceHelper.OpenDeferredTab(tab);
    }

    public string NewTabTooltip => AppActions.Tooltip(FileAction.FileActionType.NewTab);

    public string CloseTabTooltip => AppActions.Tooltip(FileAction.FileActionType.CloseTab);

    /// <summary>
    /// Opens an app page (Settings, Devices...) in a tab of its own, or a new explorer tab for the Explorer page. As a
    /// folder does, it opens in the background right after the active tab, unless it's dropped at <paramref name="index"/>.
    /// </summary>
    public void OpenPageInNewTab(Type pageType, int? index = null)
    {
        var activate = index is not null;

        // An explorer tab browses through the active tab's signals, so it can't open in the background
        if (pageType == typeof(Views.Pages.ExplorerPage))
        {
            AddTab(NewTabIndex(index));
            return;
        }

        if (AdbLocation.ForPage(pageType) is not { } location)
            return;

        var instance = new ExplorerInstance
        {
            Device = ActiveTab?.Device ?? Data.DevicesObject?.Current,
            TracksAppWideCurrentDevice = ActiveTab?.TracksAppWideCurrentDevice ?? true,
        };

        Tabs.Insert(NewTabIndex(index), instance);
        if (activate)
            ActiveTab = instance;

        instance.History.Navigate(location);
        instance.NotifyTabChanged();
    }
}

using ADB_Explorer.Models;

namespace ADB_Explorer.ViewModels;

/// <summary>
/// The explorer's open tabs and their split views, shared by both apps: which tab is active, which pane has
/// focus, and opening, closing, duplicating, merging and splitting them. Each app shows the panes and moves
/// them to their locations through the hooks.
/// </summary>
public abstract partial class ExplorerTabsBase<TPane> : ObservableObject
    where TPane : ExplorerPane<TPane>
{
    public ObservableList<TPane> Tabs { get; } = [];

    protected ExplorerTabsBase()
    {
        Tabs.CollectionChanged += (_, _) => OnTabsChanged();
        SplitChanged += (_, _) => OnTabsChanged();
    }

    /// <summary>A new pane, not yet in any tab.</summary>
    protected abstract TPane CreatePane();

    /// <summary>Points the focused pane at the location <paramref name="source"/> shows.</summary>
    protected abstract void NavigateFocusedPaneLike(TPane source);

    /// <summary>Moves a tab just added by <see cref="AddTab"/> to where the new-tab setting says, copying <paramref name="source"/> when duplicating.</summary>
    protected abstract void ShowNewTab(TPane tab, AppSettingsBase.NewTabLocationMode mode, TPane? source);

    /// <summary>Sets up a tab made by <see cref="AddTab"/> before it's added and activated.</summary>
    protected virtual void PrepareNewTab(TPane tab, AppSettingsBase.NewTabLocationMode mode, TPane? source)
    { }

    /// <summary>Stops a split pane that's going away, e.g. its directory listing.</summary>
    protected virtual void StopPane(TPane pane)
    { }

    /// <summary>After tabs are added, removed or split.</summary>
    protected virtual void OnTabsChanged()
    { }

    /// <summary>After focus moved to <paramref name="pane"/>.</summary>
    protected virtual void OnPaneFocused(TPane pane)
    { }

    /// <summary>The very first tab, created when the explorer is first shown.</summary>
    protected virtual TPane CreateFirstTab() => CreatePane();

    /// <summary>Whether the open tabs, split panes included, are browsing more than one device.</summary>
    public bool SpansMultipleDevices => AllInstances
        .Select(tab => tab.EffectiveDevice?.ID)
        .OfType<string>()
        .Distinct()
        .Skip(1)
        .Any();

    [ObservableProperty]
    public partial TPane? ActiveTab { get; set; }

    /// <summary>The pane with focus - the active tab's own instance, or its split view's second pane.</summary>
    [ObservableProperty]
    public partial TPane? FocusedPane { get; set; }

    partial void OnActiveTabChanged(TPane? value)
    {
        if (value is not null)
            FocusedPane = value.LastFocusedPane ?? value;
    }

    /// <summary>Raised before focus moves, while the previously focused pane is still the active one.</summary>
    public event Action<TPane, TPane>? PaneFocusChanging;

    partial void OnFocusedPaneChanging(TPane? oldValue, TPane? newValue)
    {
        if (oldValue is not null && newValue is not null)
            PaneFocusChanging?.Invoke(oldValue, newValue);
    }

    partial void OnFocusedPaneChanged(TPane? value)
    {
        if (value is null)
            return;

        value.OwningTab.LastFocusedPane = value;
        OnPaneFocused(value);
    }

    /// <summary>Raised after a tab enters or leaves split view; carries the second pane that was removed, if any.</summary>
    public event Action<TPane, TPane?>? SplitChanged;

    /// <summary>Every open tab's instances: each tab's own, plus its split view's second pane.</summary>
    public IEnumerable<TPane> AllInstances => Tabs.SelectMany(PanesOf);

    private static IEnumerable<TPane> PanesOf(TPane tab)
    {
        yield return tab;

        if (tab.SplitInstance is { } split)
            yield return split;
    }

    public bool OwnsInstance(TPane instance) => AllInstances.Contains(instance);

    /// <summary>The pane that browsing actions target, lazily creating the first tab if none exists yet.</summary>
    public TPane EnsureFocusedPane() => FocusedPane ?? EnsureActiveTab();

    /// <summary>Returns the active tab, creating the very first one if none exists yet.</summary>
    public TPane EnsureActiveTab()
    {
        if (ActiveTab is null)
        {
            var first = CreateFirstTab();
            Tabs.Add(first);
            ActiveTab = first;
        }

        return ActiveTab;
    }

    /// <summary>Focuses <paramref name="pane"/>, switching to its tab first if that isn't the active one.</summary>
    public void FocusPane(TPane pane)
    {
        var tab = pane.OwningTab;
        tab.LastFocusedPane = pane;

        if (!ReferenceEquals(ActiveTab, tab))
            ActiveTab = tab;
        else
            FocusedPane = pane;
    }

    /// <summary>Turns a split view from side by side to stacked, or back, without changing which pane is first.</summary>
    public void SwitchSplitOrientation(TPane tab)
    {
        if (tab.SplitInstance is null)
            return;

        tab.IsSplitStacked = !tab.IsSplitStacked;
        SplitChanged?.Invoke(tab, null);
    }

    public void ToggleSplit(TPane tab, bool stacked = false)
    {
        if (tab.SplitInstance is not null)
            CloseSplit(tab);
        else if (stacked)
            OpenSplit(tab, SplitSide.Bottom);
        else
            OpenSplit(tab);
    }

    private TPane CreatePaneOn(LogicalDeviceViewModel? device, bool tracksCurrentDevice)
    {
        var pane = CreatePane();
        pane.Device = device;
        pane.TracksAppWideCurrentDevice = tracksCurrentDevice;

        return pane;
    }

    /// <summary>Shows a second pane beside or above the tab's own, starting at the same location - on the right by default.</summary>
    public void OpenSplit(TPane tab, SplitSide side = SplitSide.Right)
    {
        if (tab.SplitInstance is not null)
            return;

        var split = CreatePaneOn(tab.EffectiveDevice, tracksCurrentDevice: false);
        var primary = tab;

        if (side.IsFirst())
        {
            // The new pane takes the tab's place in the list, and the tab's own pane becomes its second one.
            primary = split;

            MergingTabs.Add(tab);

            try
            {
                var index = Tabs.IndexOf(tab);
                Tabs.RemoveAt(index);
                Tabs.Insert(index, split);
            }
            finally
            {
                MergingTabs.Clear();
            }

            var wasActive = ReferenceEquals(ActiveTab, tab);

            tab.LastFocusedPane = null;
            tab.SplitOwner = split;
            split.SplitInstance = tab;

            if (wasActive)
                ActiveTab = split;
        }
        else
        {
            split.SplitOwner = tab;
            tab.SplitInstance = split;
        }

        primary.IsSplitStacked = side.IsStacked();

        SplitChanged?.Invoke(primary, null);

        FocusPane(split);
        NavigateFocusedPaneLike(tab);
    }

    /// <summary>Tabs being folded into a split view: they leave the tab list but stay alive as panes.</summary>
    public HashSet<TPane> MergingTabs { get; } = [];

    /// <summary>Whether <paramref name="dragged"/> can become the split view's other pane of <paramref name="target"/> - or, dragged onto its own tab, split it.</summary>
    public bool CanMerge(TPane target, TPane dragged)
    {
        if (!Tabs.Contains(target) || !Tabs.Contains(dragged) || target.SplitInstance is not null)
            return false;

        return ReferenceEquals(target, dragged) || dragged.SplitInstance is null;
    }

    /// <summary>Folds <paramref name="dragged"/> into <paramref name="target"/> as a split view, against the given edge.</summary>
    public void MergeTab(TPane target, TPane dragged, SplitSide draggedSide)
    {
        if (!CanMerge(target, dragged))
            return;

        var primary = target;
        var secondary = dragged;
        var draggedOnLeft = draggedSide.IsFirst();

        if (draggedOnLeft)
        {
            primary = dragged;
            secondary = target;
        }

        MergingTabs.Add(target);
        MergingTabs.Add(dragged);

        try
        {
            Tabs.Remove(dragged);

            if (draggedOnLeft)
            {
                var index = Tabs.IndexOf(target);
                Tabs.Remove(target);
                Tabs.Insert(index, dragged);
            }
        }
        finally
        {
            MergingTabs.Clear();
        }

        target.LastFocusedPane = null;
        dragged.LastFocusedPane = null;

        secondary.SplitOwner = primary;
        primary.SplitInstance = secondary;
        primary.IsSplitStacked = draggedSide.IsStacked();

        if (!ReferenceEquals(ActiveTab, primary))
            ActiveTab = primary;

        SplitChanged?.Invoke(primary, null);

        FocusPane(dragged);
    }

    /// <summary>Raised after a split tab's panes trade places, before the new primary pane becomes the active tab.</summary>
    public event Action<TPane, TPane>? PanesSwapped;

    /// <summary>Exchanges the two panes of a split tab: the second pane becomes the tab's own, taking its place in the list.</summary>
    public void SwapPanes(TPane tab)
    {
        if (tab.SplitInstance is not { } split)
            return;

        var focused = FocusedPane;
        var wasActive = ReferenceEquals(ActiveTab, tab);

        MergingTabs.Add(tab);

        try
        {
            var index = Tabs.IndexOf(tab);
            Tabs.RemoveAt(index);
            Tabs.Insert(index, split);
        }
        finally
        {
            MergingTabs.Clear();
        }

        tab.SplitInstance = null;
        tab.SplitOwner = split;
        split.SplitOwner = null;
        split.SplitInstance = tab;
        split.IsSplitStacked = tab.IsSplitStacked;
        tab.IsSplitStacked = false;

        // The window restructures before the tab list's selection follows, so the focused pane is kept as it was.
        split.LastFocusedPane = focused;
        tab.LastFocusedPane = null;

        PanesSwapped?.Invoke(tab, split);

        if (wasActive)
            ActiveTab = split;
    }

    /// <summary>Closes one pane of a split tab; the other one stays as the tab.</summary>
    public void ClosePane(TPane tab, bool closeFirst)
    {
        if (tab.SplitInstance is not { } split)
            return;

        if (!closeFirst)
        {
            CloseSplit(tab);
            return;
        }

        // Closing the first pane is closing the second one after they trade places.
        SwapPanes(tab);
        CloseSplit(split);
    }

    /// <summary>Removes the tab's second pane; the tab's own pane keeps the focus.</summary>
    public void CloseSplit(TPane tab)
    {
        if (tab.SplitInstance is not { } split)
            return;

        if (ReferenceEquals(FocusedPane, split))
            FocusPane(tab);

        tab.LastFocusedPane = null;
        tab.SplitInstance = null;
        tab.IsSplitStacked = false;
        StopPane(split);

        SplitChanged?.Invoke(tab, split);
    }

    /// <summary>Where a tab opened from an item goes: at <paramref name="index"/> when dropped there, otherwise right after the active tab.</summary>
    protected int NewTabIndex(int? index)
    {
        if (index is { } at)
            return Math.Clamp(at, 0, Tabs.Count);

        var active = ActiveTab is null ? -1 : Tabs.IndexOf(ActiveTab);
        if (active < 0)
            return Tabs.Count;

        return active + 1;
    }

    /// <summary>
    /// Adds a tab pinned to <paramref name="device"/>, activated unless it's opened in the background; the caller opens the device in it.
    /// It goes at <paramref name="index"/>, or right after the active tab.
    /// </summary>
    public TPane AddDeviceTab(LogicalDeviceViewModel device, bool activate = true, int? index = null)
    {
        var instance = CreatePaneOn(device, tracksCurrentDevice: false);

        Tabs.Insert(NewTabIndex(index), instance);
        if (activate)
            ActiveTab = instance;

        return instance;
    }

    /// <summary>
    /// Opens an app page (Settings, Devices...) in a tab of its own. As a folder does, it opens in the background
    /// right after the active tab, unless it's dropped at <paramref name="index"/>.
    /// </summary>
    public TPane AddPageTab(AdbLocation page, int? index = null)
    {
        var device = ActiveTab?.Device ?? CoreData.Devices?.Current;
        var instance = CreatePaneOn(device, ActiveTab?.TracksAppWideCurrentDevice ?? true);

        Tabs.Insert(NewTabIndex(index), instance);
        if (index is not null)
            ActiveTab = instance;

        instance.History.Navigate(page);
        instance.NotifyTabChanged();

        return instance;
    }

    /// <summary>Adds and activates an explorer tab, last in the strip unless <paramref name="index"/> places it.</summary>
    public TPane AddTab(int? index = null)
    {
        var mode = CoreData.Settings.NewTabLocation;
        var device = ActiveTab?.Device ?? CoreData.Devices?.Current;
        var source = ActiveTab;

        LogicalDeviceViewModel? tabDevice = device;
        if (mode is AppSettingsBase.NewTabLocationMode.NoLocation)
            tabDevice = null;

        var instance = CreatePaneOn(tabDevice, mode is not AppSettingsBase.NewTabLocationMode.DuplicateCurrentTab);
        PrepareNewTab(instance, mode, source);

        Tabs.Insert(index ?? Tabs.Count, instance);
        ActiveTab = instance;

        ShowNewTab(instance, mode, source);

        return instance;
    }

    /// <summary>Activates the tab <paramref name="offset"/> places from the active one, wrapping around the ends.</summary>
    public void CycleTab(int offset)
    {
        if (Tabs.Count < 2 || ActiveTab is null)
            return;

        var index = Tabs.IndexOf(ActiveTab);
        if (index < 0)
            return;

        var next = (index + offset) % Tabs.Count;
        if (next < 0)
            next += Tabs.Count;

        ActiveTab = Tabs[next];
    }

    /// <summary>The tabs listed before <paramref name="tab"/>.</summary>
    public List<TPane> TabsBefore(TPane tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index <= 0)
            return [];

        return [.. Tabs.Take(index)];
    }

    /// <summary>The tabs listed after <paramref name="tab"/>.</summary>
    public List<TPane> TabsAfter(TPane tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
            return [];

        return [.. Tabs.Skip(index + 1)];
    }

    /// <summary>Closes <paramref name="toClose"/>, leaving <paramref name="keep"/> as the active tab.</summary>
    public void CloseTabs(IEnumerable<TPane> toClose, TPane keep)
    {
        var closing = toClose.Where(t => !ReferenceEquals(t, keep)).ToList();

        if (ActiveTab is not null && closing.Contains(ActiveTab))
            ActiveTab = keep;

        foreach (var tab in closing)
            CloseTab(tab);
    }

    /// <summary>The tab <paramref name="offset"/> places from <paramref name="tab"/> in the list, if there is one.</summary>
    public TPane? NeighborOf(TPane tab, int offset)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
            return null;

        var neighbor = index + offset;
        if (neighbor < 0 || neighbor >= Tabs.Count)
            return null;

        return Tabs[neighbor];
    }

    /// <summary>Whether the tab next to <paramref name="tab"/> can be folded into a split view with it.</summary>
    public bool CanMergeWithNeighbor(TPane tab, int offset)
        => NeighborOf(tab, offset) is { } other && !ReferenceEquals(tab, other) && CanMerge(tab, other);

    /// <summary>Combines <paramref name="tab"/> and its neighbor into a side by side split view, keeping their order.</summary>
    public void MergeWithNeighbor(TPane tab, int offset)
    {
        if (NeighborOf(tab, offset) is not { } other || !CanMerge(tab, other))
            return;

        var side = SplitSide.Right;
        if (offset < 0)
            side = SplitSide.Left;

        MergeTab(tab, other, side);
    }

    /// <summary>Adds a tab beside <paramref name="tab"/> at the same location, on the same device.</summary>
    public TPane DuplicateTab(TPane tab)
    {
        var instance = CreatePaneOn(tab.EffectiveDevice, tracksCurrentDevice: false);

        Tabs.Insert(Tabs.IndexOf(tab) + 1, instance);
        ActiveTab = instance;

        if (tab.History.Current is { IsPage: true } page)
        {
            instance.History.Navigate(page);
            instance.NotifyTabChanged();
            return instance;
        }

        NavigateFocusedPaneLike(tab);

        return instance;
    }

    public void CloseTab(TPane tab)
    {
        if (Tabs.Count <= 1)
            return;

        var index = Tabs.IndexOf(tab);
        if (index < 0)
            return;

        // Removing the selected item makes the tab list clear ActiveTab, so whether it was active is read first.
        var wasActive = ReferenceEquals(ActiveTab, tab);

        if (tab.SplitInstance is { } split)
            StopPane(split);

        Tabs.RemoveAt(index);

        if (wasActive)
            ActiveTab = Tabs[Math.Max(0, index - 1)];
    }
}

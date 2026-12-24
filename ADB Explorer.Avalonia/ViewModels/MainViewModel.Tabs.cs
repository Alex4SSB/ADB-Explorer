using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>This window's explorer tabs, on the shared tab and split rules.</summary>
public sealed class ExplorerTabs(MainViewModel host) : ExplorerTabsBase<ExplorerPaneViewModel>
{
    protected override ExplorerPaneViewModel CreatePane() => new(host);

    protected override void NavigateFocusedPaneLike(ExplorerPaneViewModel source) => EnsureFocusedPane().NavigateLike(source);

    protected override void ShowNewTab(ExplorerPaneViewModel tab, AppSettingsBase.NewTabLocationMode mode, ExplorerPaneViewModel? source)
    {
        if (mode is AppSettingsBase.NewTabLocationMode.DuplicateCurrentTab && source is not null)
            tab.NavigateLike(source);
        else if (mode is not AppSettingsBase.NewTabLocationMode.NoLocation)
            tab.OpenAt(tab.Device, ExplorerPaneViewModel.DrivesLocation);
    }

    protected override void StopPane(ExplorerPaneViewModel pane) => pane.Stop();

    // After the window has followed the focus, so the pane opens as the one it shows
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName is nameof(FocusedPane))
            FocusedPane?.OpenDeferred();
    }
}

public sealed partial class MainViewModel
{
    /// <summary>The pane whose items are being dragged, so a drop on the other side of a split moves them.</summary>
    public ExplorerPaneViewModel? DragSource { get; internal set; }

    /// <summary>A new tab where the new-tab setting says, as Ctrl+T does.</summary>
    [RelayCommand]
    private void NewTab()
    {
        // The new tab shows the explorer once it's active; the one left keeps its page
        Tabs.AddTab();
    }

    [RelayCommand]
    private void CloseTab(ExplorerPaneViewModel? tab)
    {
        tab ??= Tabs.ActiveTab;
        if (tab is not null)
            Tabs.CloseTab(tab);
    }

    [RelayCommand]
    private void DuplicateTab(ExplorerPaneViewModel? tab)
    {
        tab ??= Tabs.ActiveTab;
        if (tab is null)
            return;

        Tabs.DuplicateTab(tab);

        // A page's copy got its page after it was switched to
        if (Pane.History.Current is { IsPage: true } page)
        {
            Pane.OpenDeferred();
            ShowPageOf(page);
        }
    }

    [RelayCommand]
    private void CloseOtherTabs(ExplorerPaneViewModel? tab)
    {
        tab ??= Tabs.ActiveTab;
        if (tab is not null)
            Tabs.CloseTabs([.. Tabs.Tabs], tab);
    }

    [RelayCommand]
    private void CloseTabsToRight(ExplorerPaneViewModel? tab)
    {
        tab ??= Tabs.ActiveTab;
        if (tab is not null)
            Tabs.CloseTabs(Tabs.TabsAfter(tab), tab);
    }

    /// <summary>Splits the tab side by side, or closes its split, as the Windows app's tab menu.</summary>
    [RelayCommand]
    private void SplitTab(ExplorerPaneViewModel? tab) => Split(tab, stacked: false);

    /// <summary>Splits the tab top and bottom, or closes its split.</summary>
    [RelayCommand]
    private void SplitTabStacked(ExplorerPaneViewModel? tab) => Split(tab, stacked: true);

    private void Split(ExplorerPaneViewModel? tab, bool stacked)
    {
        tab = (tab ?? Tabs.ActiveTab)?.OwningTab ?? tab ?? Tabs.ActiveTab;
        if (tab is null)
            return;

        ShowExplorer();
        Tabs.ToggleSplit(tab, stacked);
    }

    [RelayCommand]
    private void SwapPanes(ExplorerPaneViewModel? tab)
    {
        tab = (tab ?? Tabs.ActiveTab)?.OwningTab ?? tab ?? Tabs.ActiveTab;
        if (tab?.SplitInstance is not null)
            Tabs.SwapPanes(tab);
    }

    [RelayCommand]
    private void SwitchSplitOrientation(ExplorerPaneViewModel? tab)
    {
        tab = (tab ?? Tabs.ActiveTab)?.OwningTab ?? tab ?? Tabs.ActiveTab;
        if (tab?.SplitInstance is not null)
            Tabs.SwitchSplitOrientation(tab);
    }

    /// <summary>Closes the split's second pane, keeping the tab's own.</summary>
    [RelayCommand]
    private void CloseSplit(ExplorerPaneViewModel? tab)
    {
        tab = (tab ?? Tabs.ActiveTab)?.OwningTab ?? tab ?? Tabs.ActiveTab;
        if (tab?.SplitInstance is not null)
            Tabs.CloseSplit(tab);
    }

    [RelayCommand]
    private void NextTab() => Tabs.CycleTab(1);

    [RelayCommand]
    private void PreviousTab() => Tabs.CycleTab(-1);

    /// <summary>Opens an app page in a background tab, as a middle click on its sidebar item does in the Windows app.</summary>
    public void OpenPageInNewTab(Navigation.SpecialLocation page) => Tabs.AddPageTab(new(page));

    /// <summary>Opens a folder of the pane's device in a background tab, as the Windows app's Open in new tab.</summary>
    public void OpenInNewTab(string path)
    {
        if (Pane.ActionDevice is { } device)
            OpenInNewTab(device, ExplorerPaneViewModel.LocationOf(path));
    }

    /// <summary>
    /// Opens a device at a location, or its drives, in a tab beside the active one, which stays active: as a browser's,
    /// the tab opens the device once it's switched to.
    /// </summary>
    public void OpenInNewTab(LogicalDeviceViewModel device, AdbLocation? location)
        => Tabs.AddDeviceTab(device, activate: false).DeferredLocation = location ?? new(Navigation.SpecialLocation.DriveView);
}

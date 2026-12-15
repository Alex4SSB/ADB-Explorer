using System.Text.Json.Nodes;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.Services;

/// <summary>A crash report's tabs and split view state: counts, active tab, focused pane, location kind - never paths.</summary>
public static class CrashLayoutContext
{
    public static void Add<TPane>(JsonObject context, ExplorerTabsBase<TPane> tabsViewModel)
        where TPane : ExplorerPane<TPane>
    {
        var tabs = tabsViewModel.Tabs.ToList();
        var active = tabsViewModel.ActiveTab;
        var focused = tabsViewModel.FocusedPane;

        context["tabCount"] = tabs.Count;
        context["splitTabCount"] = tabs.Count(tab => tab.SplitInstance is not null);
        context["activeTabIndex"] = active is null ? -1 : tabs.IndexOf(active);
        context["activeTabSplit"] = active?.SplitInstance is not null;

        if (active?.SplitInstance is not null)
            context["splitOrientation"] = active.IsSplitStacked ? "stacked" : "sideBySide";

        context["focusedPane"] = DescribeFocusedPane(focused);
        context["focusedPaneLocation"] = DescribeLocation(focused);

        if (active?.SplitInstance is { } split)
        {
            var otherPane = ReferenceEquals(focused, split) ? active : split;
            context["otherPaneLocation"] = DescribeLocation(otherPane);
        }
    }

    private static string DescribeFocusedPane<TPane>(TPane? focused)
        where TPane : ExplorerPane<TPane>
    {
        if (focused is null)
            return "none";

        if (focused.SplitOwner is null)
            return focused.SplitInstance is null ? "single" : "first";

        return "second";
    }

    private static string DescribeLocation(ExplorerTabState? pane)
    {
        if (pane?.History.Current is not { } location)
            return "none";

        if (location.IsPage)
            return "page";

        if (location.Location is not Navigation.SpecialLocation.None)
            return location.Location.ToString();

        return "folder";
    }
}

#if DEBUG
namespace ADB_Explorer.Services;

/// <summary>Debug builds only: the file list's, tree's and drive cards' menus and the main toolbar, for the debug pipe.</summary>
internal static class DebugMenus
{
    /// <summary>The menu a right-click in the file list opens.</summary>
    public static string ContextMenu(string path)
    {
        FileActionLogic.UpdateFileActions();
        ExplorerContextMenu.UpdateSeparators();

        return DebugMenu.ListOrRun(Entries(ExplorerContextMenu.VisibleList), path, Post);
    }

    /// <summary>"nodemenu /sdcard/DCIM :: Copy"; "card:" before the path is that drive's card in the drive view.</summary>
    public static string NodeMenu(string arg)
    {
        var parts = arg.Split(" :: ");
        var path = parts.Length > 1 ? parts[1] : "";
        var isCard = parts[0].StartsWith("card:", StringComparison.Ordinal);
        var target = isCard ? parts[0][5..] : parts[0];

        var tree = App.Services.GetService<ExplorerViewModel>()?.Tree;
        if (tree is null || DebugMenu.FindNode(tree.TreeSource, target) is not { } node)
            return $"error: no node {target}";

        if (node.Device is { } device)
        {
            DeviceContextMenu.SetFor(device);

            return DebugMenu.ListOrRun(Entries(DeviceContextMenu.VisibleList), path, Post);
        }

        if (FileList.FromTreeNode(node) is not { } list)
            return "error: no menu";

        if (isCard)
        {
            list.ForbidNew = true;
            list.Actions.AddSavedLocationEnabled = false;
            list.Actions.RemoveSavedLocationEnabled = false;
        }

        var scope = Data.Use(list);
        FileActionLogic.SetTreeContextTarget(node);
        FileActionLogic.UpdateFileActions(list);
        ExplorerContextMenu.UpdateSeparators(showEmptyPlaceholder: false);

        var result = DebugMenu.ListOrRun(Entries(ExplorerContextMenu.VisibleList), path, Post);

        // After a posted command, as the menus' own Closed handlers do
        App.Current.Dispatcher.BeginInvoke(() =>
        {
            scope.Dispose();
            FileActionLogic.SetTreeContextTarget(null);
            FileActionLogic.UpdateFileActions();
            tree.StartQueuedEdit();
        }, DispatcherPriority.Loaded);

        return result;
    }

    public static string Toolbar(string path, IEnumerable<IMenuItem> items)
        => DebugMenu.ListOrRun(Entries(items), path, Post);

    private static void Post(Action action) => App.Current.Dispatcher.BeginInvoke(action, DispatcherPriority.Normal);

    private static List<DebugMenu> Entries(IEnumerable<IMenuItem> items)
    {
        List<DebugMenu> entries = [];
        foreach (var item in items)
        {
            if (item is MenuSeparator or SubMenuSeparator { HideSeparator: false })
                entries.Add(DebugMenu.Separator);
            else if (item is ActionMenu { IsVisible: true } menu and not SubMenuSeparator)
                entries.Add(Entry(menu));
        }

        return entries;
    }

    private static DebugMenu Entry(ActionMenu menu)
    {
        var action = menu.Action;
        var children = menu.Children is null ? null : Entries(menu.Children);

        // The toolbar names its items by their tooltips
        var header = menu is SubMenu ? action.DisplayName : menu.Tooltip;

        return new(header, menu is SubMenu ? action.GestureString : null, action.Command.IsEnabled, menu is SelectorSubMenu { IsChecked: true }, action.Command.Execute, children);
    }
}
#endif

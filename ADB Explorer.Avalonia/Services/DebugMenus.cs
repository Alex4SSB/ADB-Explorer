#if DEBUG
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.AvaloniaUI.Views;
using ADB_Explorer.Services;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Debug builds only: the file list's, tree's and drive cards' menus and the main toolbar, for the debug pipe.</summary>
internal static class DebugMenus
{
    /// <summary>The menu a right-click in the file list opens.</summary>
    public static string ContextMenu(MainViewModel viewModel, string path)
    {
        MenuFlyout menu = new();
        FileContextMenu.Fill(menu, viewModel);

        return DebugMenu.ListOrRun(Entries(menu.Items), path, Post);
    }

    /// <summary>"nodemenu /sdcard/DCIM :: Copy"; "card:" before the path is that drive's card in the drive view.</summary>
    public static string NodeMenu(MainViewModel viewModel, string arg)
    {
        var parts = arg.Split(" :: ");
        var path = parts.Length > 1 ? parts[1] : "";
        var isCard = parts[0].StartsWith("card:", StringComparison.Ordinal);
        var target = isCard ? parts[0][5..] : parts[0];

        if (DebugMenu.FindNode(viewModel.Tree.TreeSource, target) is not { } node)
            return $"error: no node {target}";

        MenuFlyout menu = new();
        if (node.Device is { } device)
        {
            FileContextMenu.FillDevice(menu, device, viewModel);

            return DebugMenu.ListOrRun(Entries(menu.Items), path, Post);
        }

        if (!viewModel.Pane.BeginActionScope(node, forbidNew: isCard))
            return "error: no menu";

        FileContextMenu.Fill(menu, viewModel, isTreeMenu: true);
        var result = DebugMenu.ListOrRun(Entries(menu.Items), path, Post);

        // After a posted command, as the menu's own Closed handler does
        Dispatcher.UIThread.Post(() =>
        {
            viewModel.Pane.EndActionScope();
            viewModel.Tree.StartQueuedEdit();
        }, DispatcherPriority.Background);

        return result;
    }

    public static string Toolbar(FileActionsBar toolbar, string path)
    {
        List<DebugMenu> entries = [];
        foreach (var item in toolbar.ToolbarItems.GetLogicalChildren().OfType<Control>().Where(c => c.IsVisible))
        {
            if (item is Border)
                entries.Add(DebugMenu.Separator);
            else if (item is Button button)
                entries.Add(Entry(button));
        }

        // Once the menus opened for listing have closed and given the focus back
        return DebugMenu.ListOrRun(entries, path, action => DispatcherTimer.RunOnce(action, TimeSpan.FromMilliseconds(200)));
    }

    private static void Post(Action action) => Dispatcher.UIThread.Post(action);

    private static DebugMenu Entry(Button button)
    {
        // Opened, as only then its items have their bindings and the tooltip its text
        List<DebugMenu>? children = null;
        if (button.Flyout is MenuFlyout menu)
        {
            menu.ShowAt(button);
            children = Entries(menu.Items);
            menu.Hide();
        }

        button.RaiseEvent(new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent));

        return new(ToolTip.GetTip(button)?.ToString(), null, button.IsEffectivelyEnabled, Run: () => Click(button), Children: children);
    }

    // As a real click: the button's handlers and its command
    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (button.Command?.CanExecute(button.CommandParameter) is true)
            button.Command.Execute(button.CommandParameter);
    }

    private static List<DebugMenu> Entries(IEnumerable<object?> items)
    {
        List<DebugMenu> entries = [];
        foreach (var item in items)
        {
            if (item is Separator { IsVisible: true })
                entries.Add(DebugMenu.Separator);
            else if (item is MenuItem { IsVisible: true } menuItem)
                entries.Add(Entry(menuItem));
        }

        return entries;
    }

    private static DebugMenu Entry(MenuItem item)
    {
        var enabled = item.IsEnabled && item.Command?.CanExecute(item.CommandParameter) is not false;

        // The sort and view menus' headers are panels with the name in them
        var text = (item.Header as Panel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? item.Header?.ToString();

        // Its bindings are gone once the menu closes
        var (command, parameter) = (item.Command, item.CommandParameter);

        return new(text, item.InputGesture?.ToString(), enabled, item.IsChecked, () => Click(item, command, parameter), Entries(item.Items));
    }

    private static void Click(MenuItem item, System.Windows.Input.ICommand? command, object? parameter)
    {
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        command?.Execute(parameter);
    }
}
#endif

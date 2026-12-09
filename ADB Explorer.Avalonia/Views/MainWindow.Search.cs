using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The search box, as the Windows app's: Ctrl+F opens it, opening focuses it, Esc clears it.</summary>
public partial class MainWindow
{
    private void InitializeSearch()
    {
        SearchToggle.IsCheckedChanged += (_, _) =>
        {
            if (SearchToggle.IsChecked is true)
                Dispatcher.UIThread.Post(() => SearchBox.Focus(), DispatcherPriority.Input);
        };

        AddHandler(KeyDownEvent, OnWindowSearchKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnWindowSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not Key.F || e.KeyModifiers != KeyModifiers.Control || ViewModel is not { IsExplorerPage: true })
            return;

        e.Handled = true;

        if (SearchToggle.IsChecked is true)
            SearchBox.Focus();
        else
            SearchToggle.IsChecked = true;
    }

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not Key.Escape)
            return;

        e.Handled = true;
        ViewModel?.ClearSearch();
        FileList.Focus();
    }
}

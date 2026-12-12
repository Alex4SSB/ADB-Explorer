using ADB_Explorer.AvaloniaUI.Services;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The search box, as the Windows app's: Ctrl+F opens it or closes it, opening focuses it, Esc clears it.</summary>
public partial class MainWindow
{
    private void InitializeSearch()
    {
        // Only opening it focuses the box; a pane switch that shows another pane's open box leaves focus be
        SearchToggle.Click += (_, _) =>
        {
            if (SearchToggle.IsChecked is true)
                FocusSearchBox();
        };

        AddHandler(KeyDownEvent, OnWindowSearchKeyDown, RoutingStrategies.Tunnel);

        // The box slides open from the icon, as the Windows app's
        SearchToggle.IsCheckedChanged += (_, _) => Motion.AnimateWidth(SearchBox, SearchBoxWidth, SearchToggle.IsChecked is true);
    }

    // The box's 200, and the button's 35 it runs under
    private const double SearchBoxWidth = 235;

    private void OnWindowSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not Key.F || e.KeyModifiers != KeyModifiers.Control || ViewModel is not { IsExplorerPage: true })
            return;

        e.Handled = true;

        // A second Ctrl+F closes the box again
        if (SearchToggle.IsChecked is true)
        {
            SearchToggle.IsChecked = false;
            FocusedPaneView.FocusFileList();
            return;
        }

        SearchToggle.IsChecked = true;
        FocusSearchBox();
    }

    // Posted, as the box only becomes visible with the toggle
    private void FocusSearchBox() => Dispatcher.UIThread.Post(() => SearchBox.Focus(), DispatcherPriority.Input);

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not Key.Escape)
            return;

        e.Handled = true;
        ViewModel?.Pane.ClearSearch();
        FocusedPaneView.FocusFileList();
    }
}

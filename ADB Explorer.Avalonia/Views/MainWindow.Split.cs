using ADB_Explorer.AvaloniaUI.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// Split view, as the Windows app's: the active tab's pane, and its split pane beside or below it. The focused
/// one has an accent border; a press in either focuses it.
/// </summary>
public partial class MainWindow
{
    private MainViewModel? _splitViewModel;

    private void InitializeSplit() => DataContextChanged += (_, _) =>
    {
        if (_splitViewModel is not null)
        {
            _splitViewModel.Tabs.PropertyChanged -= OnTabsChangedForSplit;
            _splitViewModel.Tabs.SplitChanged -= OnSplitChanged;
            _splitViewModel.Tabs.PanesSwapped -= OnSplitChanged;
        }

        _splitViewModel = ViewModel;

        if (_splitViewModel is not null)
        {
            _splitViewModel.Tabs.PropertyChanged += OnTabsChangedForSplit;
            _splitViewModel.Tabs.SplitChanged += OnSplitChanged;
            _splitViewModel.Tabs.PanesSwapped += OnSplitChanged;
        }

        UpdateSplit();
    };

    /// <summary>The pane view of the focused pane, which the window's actions on the list go to.</summary>
    internal ExplorerPaneView FocusedPaneView
        => SecondPaneView.IsVisible && ViewModel is { } viewModel && ReferenceEquals(SecondPaneView.Pane, viewModel.Pane) ? SecondPaneView : FirstPaneView;

    private void OnTabsChangedForSplit(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExplorerTabs.ActiveTab) or nameof(ExplorerTabs.FocusedPane))
            UpdateSplit();
    }

    private void OnSplitChanged(ExplorerPaneViewModel tab, ExplorerPaneViewModel? other) => UpdateSplit();

    private void UpdateSplit()
    {
        var tab = ViewModel?.Tabs.ActiveTab;
        var split = tab?.SplitInstance;

        if (!ReferenceEquals(FirstPaneView.DataContext, tab))
            FirstPaneView.DataContext = tab;

        if (!ReferenceEquals(SecondPaneView.DataContext, split))
            SecondPaneView.DataContext = split;

        SecondPaneView.IsVisible = split is not null;
        SplitSplitter.IsVisible = split is not null;
        SplitButtons.IsVisible = split is not null;

        var stacked = tab?.IsSplitStacked is true;
        var layout = (split is not null, stacked);
        if (layout != _splitLayout)
        {
            _splitLayout = layout;
            LayOutSplit(split is not null, stacked);
        }

        var focused = ViewModel?.Pane;
        MarkFocused(FirstPaneView, split is not null && ReferenceEquals(focused, tab));
        MarkFocused(SecondPaneView, split is not null && ReferenceEquals(focused, split));
    }

    /// <summary>Whether the split host shows a split, and stacked; changed only when that does, so a resized split keeps its sizes.</summary>
    private (bool HasSplit, bool Stacked) _splitLayout;

    private void LayOutSplit(bool hasSplit, bool stacked)
    {
        // The grid keeps the cells it measured children in; taking them out and back makes it place them again
        List<Control> children = [FirstPaneView, SplitSplitter, SecondPaneView, SplitButtons];
        SplitHost.Children.Clear();
        SplitHost.RowDefinitions.Clear();
        SplitHost.ColumnDefinitions.Clear();

        if (hasSplit && stacked)
            SplitHost.RowDefinitions.AddRange([new(GridLength.Star), new(GridLength.Auto), new(GridLength.Star)]);
        else if (hasSplit)
            SplitHost.ColumnDefinitions.AddRange([new(GridLength.Star), new(GridLength.Auto), new(GridLength.Star)]);

        for (var i = 0; i < 3; i++)
        {
            Place(children[i], i, stacked);
        }

        // The buttons sit on the splitter, across it as the Windows app's
        Place(SplitButtons, 1, stacked);
        SplitButtons.Orientation = stacked ? Orientation.Horizontal : Orientation.Vertical;

        // The arrows point along the panes, and the switch shows the split it changes to
        ArrangeCloseHandles(stacked);
        SwapPanesIcon.RenderTransform = stacked ? new Avalonia.Media.RotateTransform(90) : null;
        SwitchOrientationIcon.Data = Avalonia.Media.StreamGeometry.Parse(stacked ? LayoutColumnTwo : LayoutRowTwo);
        ToolTip.SetTip(SwitchOrientationButton, stacked ? Strings.Resources.S_SPLIT_HORIZONTALLY : Strings.Resources.S_SPLIT_VERTICALLY);

        SplitSplitter.ResizeDirection = stacked ? GridResizeDirection.Rows : GridResizeDirection.Columns;
        SplitSplitter.Width = stacked ? double.NaN : SplitterThickness;
        SplitSplitter.Height = stacked ? SplitterThickness : double.NaN;
        SplitHost.Children.AddRange(children);
    }

    // Fluent ic_fluent_layout_column_two_20_regular and ic_fluent_layout_row_two_20_regular, as the Windows app's
    private const string LayoutColumnTwo = "M6 3C4.34315 3 3 4.34315 3 6V14C3 15.6569 4.34315 17 6 17H14C15.6569 17 17 15.6569 17 14V6C17 4.34315 15.6569 3 14 3H6ZM4 6C4 4.89543 4.89543 4 6 4H9.5V16H6C4.89543 16 4 15.1046 4 14V6ZM10.5 16V4H14C15.1046 4 16 4.89543 16 6V14C16 15.1046 15.1046 16 14 16H10.5Z";

    private const string LayoutRowTwo = "M6 3C4.34315 3 3 4.34315 3 6V14C3 15.6569 4.34315 17 6 17H14C15.6569 17 17 15.6569 17 14V6C17 4.34315 15.6569 3 14 3H6ZM4 6C4 4.89543 4.89543 4 6 4H14C15.1046 4 16 4.89543 16 6V9.5H4V6ZM4 10.5H16V14C16 15.1046 15.1046 16 14 16H6C4.89543 16 4 15.1046 4 14V10.5Z";

    private const double HandleDepth = 16;

    private const double HandleLength = 24;

    /// <summary>The stacked splitter's strip: room for a handle on each of its edges, as the Windows app's.</summary>
    private const double HandleStripHeight = 28;

    /// <summary>As the Windows app's: each close button is a handle on its own pane's side of the splitter, the others between.</summary>
    private void ArrangeCloseHandles(bool stacked)
    {
        ClosePrimaryFlare.AttachedEdge = stacked ? Dock.Top : Dock.Left;
        CloseSecondaryFlare.AttachedEdge = stacked ? Dock.Bottom : Dock.Right;

        foreach (var control in new Control[] { ClosePrimaryHandle, CloseSecondaryHandle, ClosePrimaryPaneButton, CloseSecondaryPaneButton })
        {
            control.Width = stacked ? HandleLength : HandleDepth;
            control.Height = stacked ? HandleDepth : HandleLength;
        }

        ClosePrimaryHandle.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        ClosePrimaryHandle.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        CloseSecondaryHandle.VerticalAlignment = stacked ? Avalonia.Layout.VerticalAlignment.Bottom : Avalonia.Layout.VerticalAlignment.Top;
        CloseSecondaryHandle.HorizontalAlignment = stacked ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Right;

        SplitButtons.Height = stacked ? HandleStripHeight : double.NaN;
        SplitButtons.Width = stacked ? double.NaN : SplitterThickness;
    }

    /// <summary>The Windows app's splitter: wide enough for its buttons.</summary>
    private const double SplitterThickness = 20;

    private void OnClosePrimaryPane(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel?.Tabs is { ActiveTab: { } tab } tabs)
            tabs.ClosePane(tab, closeFirst: true);
    }

    private void OnCloseSecondaryPane(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel?.Tabs is { ActiveTab: { } tab } tabs)
            tabs.ClosePane(tab, closeFirst: false);
    }

    private void OnSwapPanes(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel?.Tabs is { ActiveTab: { } tab } tabs)
            tabs.SwapPanes(tab);
    }

    private void OnSwitchOrientation(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel?.Tabs is { ActiveTab: { } tab } tabs)
            tabs.SwitchSplitOrientation(tab);
    }

    private static void Place(Control control, int index, bool stacked)
    {
        Grid.SetRow(control, stacked ? index : 0);
        Grid.SetColumn(control, stacked ? 0 : index);
    }

    private static void MarkFocused(ExplorerPaneView view, bool focused)
    {
        view.BorderThickness = new Thickness(focused ? 1 : 0);
        view.BorderBrush = focused && Application.Current?.TryFindResource("AccentFillColorDefaultBrush", Application.Current.ActualThemeVariant, out var brush) is true
            ? brush as Avalonia.Media.IBrush
            : null;
    }
}

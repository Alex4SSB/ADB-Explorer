using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using static ADB_Explorer.Services.FileOperationBase;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class OperationsView : UserControl
{
    // Filled before it opens: a menu filled in its Opening event keeps its empty size on X11
    private readonly MenuFlyout _filterMenu = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };

    private readonly MenuFlyout _columnMenu = new() { Placement = PlacementMode.Pointer };

    public OperationsView()
    {
        InitializeComponent();
        InitializeColumnDrag();

        // A pull's target and a push's source are folders of this computer
        DataContextChanged += (_, _) =>
        {
            if (ViewModel is { } viewModel)
                viewModel.OpenLocal = path => _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));
        };
    }

    /// <summary>The header's menu shows or hides each column; the last shown one stays, as in the Windows app.</summary>
    private void OnColumnsRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        e.Handled = true;
        _columnMenu.Items.Clear();
        foreach (var column in viewModel.Columns)
        {
            MenuItem item = new()
            {
                Header = column.Name,
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = column.IsVisible,
                IsEnabled = viewModel.CanHide(column),
                StaysOpenOnClick = true,
            };

            item.Click += (_, _) =>
            {
                column.IsVisible = !column.IsVisible;
                item.IsChecked = column.IsVisible;
                RefreshColumnsEnabled(viewModel);
            };

            _columnMenu.Items.Add(item);
        }

        _columnMenu.ShowAt(ColumnHeaders, showAtPointer: true);
    }

    private void RefreshColumnsEnabled(OperationsPageViewModel viewModel)
    {
        foreach (var (item, column) in _columnMenu.Items.OfType<MenuItem>().Zip(viewModel.Columns))
            item.IsEnabled = viewModel.CanHide(column);
    }

    private void OnColumnResize(object? sender, VectorEventArgs e)
    {
        if (sender is Thumb { DataContext: OperationColumn column })
            ViewModel?.ResizeColumn(column, e.Vector.X);
    }

    #region Column drag

    private Border? _draggedHeader;

    private Point _dragStart;

    private bool _isDraggingColumn;

    private void InitializeColumnDrag()
    {
        ColumnHeaders.AddHandler(PointerPressedEvent, OnHeaderPressed, RoutingStrategies.Tunnel);
        ColumnHeaders.AddHandler(PointerMovedEvent, OnHeaderMoved, RoutingStrategies.Tunnel);
        ColumnHeaders.AddHandler(PointerReleasedEvent, OnHeaderReleased, RoutingStrategies.Tunnel);
        ColumnHeaders.AddHandler(PointerCaptureLostEvent, (_, _) => EndColumnDrag(), RoutingStrategies.Tunnel);
    }

    private void OnHeaderPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(ColumnHeaders).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.FindAncestorOfType<Thumb>(includeSelf: true) is not null
            || (e.Source as Visual)?.FindAncestorOfType<Border>(includeSelf: true) is not { } header
            || !header.Classes.Contains("columnHeader"))
            return;

        _draggedHeader = header;
        _dragStart = e.GetPosition(ColumnHeaders);
        e.Pointer.Capture(ColumnHeaders);
    }

    // The header follows the pointer once it moved a few pixels
    private void OnHeaderMoved(object? sender, PointerEventArgs e)
    {
        if (_draggedHeader is null)
            return;

        var offset = e.GetPosition(ColumnHeaders).X - _dragStart.X;
        if (!_isDraggingColumn && Math.Abs(offset) < 4)
            return;

        _isDraggingColumn = true;
        _draggedHeader.Classes.Add("dragged");
        _draggedHeader.RenderTransform = new TranslateTransform(offset, 0);
    }

    /// <summary>Drops the column at the shown column under the pointer.</summary>
    private void OnHeaderReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isDraggingColumn && _draggedHeader?.DataContext is OperationColumn dragged && ViewModel is { } viewModel)
        {
            var x = e.GetPosition(ColumnHeaders).X;
            var target = ColumnHeaders.Children.OfType<Border>()
                .Where(h => h != _draggedHeader && h.IsVisible && h.DataContext is OperationColumn)
                .FirstOrDefault(h => x >= h.Bounds.Left && x < h.Bounds.Right);

            if (target?.DataContext is OperationColumn column)
                viewModel.MoveColumn(dragged, column.Index);
        }

        e.Pointer.Capture(null);
        EndColumnDrag();
    }

    private void EndColumnDrag()
    {
        if (_draggedHeader is not null)
        {
            _draggedHeader.Classes.Remove("dragged");
            _draggedHeader.RenderTransform = null;
        }

        _draggedHeader = null;
        _isDraggingColumn = false;
    }

    #endregion

    // Only a failed operation, or one whose files differ, has an error to copy
    private void OnRowMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is ContextMenu { DataContext: TransferOperation { Error: not null } })
            return;

        e.Cancel = true;
    }

    private async void OnCopyError(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: TransferOperation { Error: { } error } }
            && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(error);
        }
    }

    private OperationsPageViewModel? ViewModel => DataContext as OperationsPageViewModel;

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        foreach (var removed in e.RemovedItems.OfType<TransferOperation>())
            viewModel.Selected.Remove(removed);

        foreach (var added in e.AddedItems.OfType<TransferOperation>())
            viewModel.Selected.Add(added);
    }

    /// <summary>A checkable item per filter; the last one checked can't be unchecked, as in the Windows app.</summary>
    private void OnFilterClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        _filterMenu.Items.Clear();
        foreach (var filter in viewModel.Filters)
        {
            MenuItem item = new()
            {
                Header = filter.Name,
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = filter.IsChecked,
                IsEnabled = filter.IsEnabled,
                StaysOpenOnClick = true,
            };

            item.Click += (_, _) =>
            {
                filter.IsChecked = !filter.IsChecked;
                item.IsChecked = filter.IsChecked;
                RefreshEnabled();
            };

            _filterMenu.Items.Add(item);
        }

        _filterMenu.ShowAt(FilterButton);
    }

    private void RefreshEnabled()
    {
        if (ViewModel is not { } viewModel)
            return;

        foreach (var (item, filter) in _filterMenu.Items.OfType<MenuItem>().Zip(viewModel.Filters))
            item.IsEnabled = filter.IsEnabled;
    }
}

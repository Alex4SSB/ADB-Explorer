using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using static ADB_Explorer.Services.FileOperationBase;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class OperationsView : UserControl
{
    /// <summary>The arrow beside the phone: out of it for a pull, into it for a push, as the toolbar's buttons.</summary>
    public static readonly FuncValueConverter<OperationType, AppIcon> DirectionIcon = new(type => type is OperationType.Push
        ? AppIcon.ChevronLeft
        : AppIcon.ChevronRight);

    // Filled before it opens: a menu filled in its Opening event keeps its empty size on X11
    private readonly MenuFlyout _filterMenu = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };

    public OperationsView() => InitializeComponent();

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

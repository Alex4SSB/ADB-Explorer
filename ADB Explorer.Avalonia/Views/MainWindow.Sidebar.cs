using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class MainWindow
{
    /// <summary>The row the selection bar marks; moving to another row animates, following the same row doesn't.</summary>
    private Control? _barTarget;

    private Transitions? _barTransitions;

    private MainViewModel? _sidebarViewModel;

    private void InitializeSidebar()
    {
        _barTransitions =
        [
            new DoubleTransition { Property = Canvas.TopProperty, Duration = TimeSpan.FromMilliseconds(250), Easing = new CubicEaseOut() },
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) },
        ];

        Sidebar.LayoutUpdated += (_, _) => UpdateSelectionBar();
        NavigationTree.SelectionChanged += (_, _) => UpdateSelectionBar();
    }

    private void AttachSidebar(MainViewModel? viewModel)
    {
        if (_sidebarViewModel is not null)
            _sidebarViewModel.PropertyChanged -= OnSidebarViewModelChanged;

        _sidebarViewModel = viewModel;

        if (viewModel is not null)
            viewModel.PropertyChanged += OnSidebarViewModelChanged;
    }

    private void OnSidebarViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.ActivePage))
            UpdateSelectionBar();
    }

    private void OnFooterPointerEntered(object? sender, PointerEventArgs e) => SetFooterHovered(true);

    private void OnFooterPointerExited(object? sender, PointerEventArgs e) => SetFooterHovered(false);

    private void SetFooterHovered(bool hovered)
    {
        if (ViewModel is { } viewModel)
            viewModel.IsFooterHovered = hovered;
    }

    private void UpdateSelectionBar()
    {
        var target = ActiveRow();
        UpdateFooterHighlight();

        if (target is null || !IsRowVisible(target, out var top))
        {
            SelectionBar.Transitions = _barTransitions;
            SelectionBar.Opacity = 0;
            _barTarget = null;

            return;
        }

        // Scrolling or resizing moves the same row: follow it without animating
        var animate = _barTarget is not null && target != _barTarget;
        SelectionBar.Transitions = animate ? _barTransitions : null;
        _barTarget = target;

        Canvas.SetLeft(SelectionBar, 4);
        if (Canvas.GetTop(SelectionBar) != top)
            Canvas.SetTop(SelectionBar, top);

        SelectionBar.Opacity = 1;
    }

    /// <summary>The active page's footer row, or the selected tree row on the explorer.</summary>
    private Control? ActiveRow()
    {
        if (ViewModel is not { } viewModel)
            return null;

        if (!viewModel.IsExplorerPage)
        {
            var item = viewModel.Sidebar.FooterItems.FirstOrDefault(i => i.Page == viewModel.ActivePage);

            return item is null ? null : FooterList.ContainerFromItem(item);
        }

        if (NavigationTree.SelectedItem is not { } selected || NavigationTree.TreeContainerFromItem(selected) is not TreeViewItem container)
            return null;

        // The item's own row, not its children below it
        return container.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "PART_Header") ?? container;
    }

    private bool IsRowVisible(Control row, out double top)
    {
        top = 0;
        if (!row.IsEffectivelyVisible || row.Bounds.Height <= 0)
            return false;

        var height = Math.Min(row.Bounds.Height, 40);
        if (row.TranslatePoint(new Point(0, (height - SelectionBar.Height) / 2), Sidebar) is not { } point)
            return false;

        top = Math.Round(point.Y);

        // Tree rows scrolled out of the tree's viewport
        if (row.FindAncestorOfType<TreeView>() is { } tree
            && tree.TranslatePoint(default, Sidebar) is { } treeTop)
        {
            return top >= treeTop.Y && top + SelectionBar.Height <= treeTop.Y + tree.Bounds.Height;
        }

        return true;
    }

    private void UpdateFooterHighlight()
    {
        if (ViewModel is not { } viewModel)
            return;

        foreach (var item in viewModel.Sidebar.FooterItems)
        {
            if (FooterList.ContainerFromItem(item) is not { } container)
                continue;

            var active = !viewModel.IsExplorerPage && item.Page == viewModel.ActivePage && item.Kind is SidebarItemKind.Page;
            foreach (var button in container.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("sidebarItem")))
            {
                button.Classes.Set("active", active);
            }
        }
    }
}

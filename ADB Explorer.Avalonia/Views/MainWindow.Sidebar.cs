using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class MainWindow
{
    /// <summary>The row the selection bar marks; moving to another row animates, following the same row doesn't.</summary>
    private Control? _barTarget;

    private Transitions? _barTransitions;

    private PillFlight? _barFlight;

    private MainViewModel? _sidebarViewModel;

    private void InitializeSidebar()
    {
        _barTransitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) },
        ];
        _barFlight = new PillFlight(SelectionBar, SelectionBar.Height);

        Sidebar.LayoutUpdated += (_, _) => UpdateSelectionBar();
        NavigationTree.SelectionChanged += (_, _) => UpdateSelectionBar();
        Sidebar.AddHandler(PointerReleasedEvent, OnSidebarMiddleReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>A middle click on a page's item opens that page in a new tab, as in the Windows app.</summary>
    private void OnSidebarMiddleReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton is not MouseButton.Middle || ViewModel is not { } viewModel
            || (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true)?.DataContext is not SidebarItem { Kind: SidebarItemKind.Page } item)
            return;

        e.Handled = true;
        viewModel.OpenPageInNewTab(item.Page);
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

    /// <summary>The collapsed pages slide out above the others, and back in.</summary>
    private void SetFooterHovered(bool hovered)
    {
        if (ViewModel is not { } viewModel || viewModel.IsFooterHovered == hovered)
            return;

        Motion.AnimateHeight(FooterList, () => viewModel.IsFooterHovered = hovered);
    }

    private void UpdateSelectionBar()
    {
        var target = ActiveRow();
        UpdateFooterHighlight();

        if (target is null || !IsRowVisible(target, out var top))
        {
            // The row it last marked stays, so the pill slides from there to the next one
            SelectionBar.Transitions = Motion.Enabled ? _barTransitions : null;
            SelectionBar.Opacity = 0;

            return;
        }

        // Scrolling or resizing moves the same row: follow it without animating
        var animate = Motion.Enabled && _barTarget is not null && target != _barTarget;
        SelectionBar.Transitions = Motion.Enabled ? _barTransitions : null;
        _barTarget = target;

        PlaceBarHorizontally(target);
        _barFlight?.MoveTo(top, animate);

        SelectionBar.Opacity = 1;
    }

    /// <summary>On a tree row the pill scrolls sideways with the tree and is clipped to its viewport.</summary>
    private void PlaceBarHorizontally(Control row)
    {
        var left = 4.0;
        Geometry? clip = null;

        if (row.FindAncestorOfType<TreeView>() is { } tree && tree.TranslatePoint(default, Sidebar) is { } treeTop)
        {
            left -= tree.FindDescendantOfType<ScrollViewer>()?.Offset.X ?? 0;
            clip = new RectangleGeometry(new Rect(treeTop.X, treeTop.Y, tree.Bounds.Width, tree.Bounds.Height));
        }

        Canvas.SetLeft(SelectionBar, left);

        if (SelectionBar.Parent is Canvas canvas && !Equals(canvas.Clip?.Bounds, clip?.Bounds))
            canvas.Clip = clip;
    }

    /// <summary>The active page's footer row, or the selected tree row on the explorer.</summary>
    private Control? ActiveRow()
    {
        if (ViewModel is not { } viewModel)
            return null;

        if (!viewModel.IsExplorerPage)
        {
            var item = viewModel.Sidebar.FooterItems.FirstOrDefault(i => i.Page == viewModel.ActivePage);

            return item is null ? null : FooterContainer(item);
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
        if (row.TranslatePoint(new Point(0, (height - (_barFlight?.Height ?? SelectionBar.Height)) / 2), Sidebar) is not { } point)
            return false;

        top = Math.Round(point.Y);

        // Tree rows scrolled out of the tree's viewport
        if (row.FindAncestorOfType<TreeView>() is { } tree
            && tree.TranslatePoint(default, Sidebar) is { } treeTop)
        {
            return top >= treeTop.Y && top + (_barFlight?.Height ?? SelectionBar.Height) <= treeTop.Y + tree.Bounds.Height;
        }

        return true;
    }

    private Control? FooterContainer(SidebarItem item)
        => FooterList.ContainerFromItem(item) ?? SettingsList.ContainerFromItem(item);

    private void UpdateFooterHighlight()
    {
        if (ViewModel is not { } viewModel)
            return;

        foreach (var item in viewModel.Sidebar.FooterItems)
        {
            if (FooterContainer(item) is not { } container)
                continue;

            var active = !viewModel.IsExplorerPage && item.Page == viewModel.ActivePage && item.Kind is SidebarItemKind.Page;
            foreach (var button in container.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("sidebarItem")))
            {
                button.Classes.Set("active", active);
            }
        }
    }
}

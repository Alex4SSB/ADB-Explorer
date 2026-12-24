using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// The file list's mouse handling, as the Windows app's ExplorerListHost.Mouse:
/// <list type="bullet">
/// <item>A press on an unselected row selects only it; a selected one keeps the selection until the release.</item>
/// <item>A press on a selected row, or on an unselected row's icon or name text, arms a drag; anywhere else a rubber band.</item>
/// <item>A press on empty space (also beside the rows) clears the selection, without Ctrl or Shift.</item>
/// <item>Ctrl and Shift clicks toggle and select ranges on the release, so a drag of the selection stays possible.</item>
/// </list>
/// </summary>
public partial class ExplorerPaneView
{
    private enum DragState { None, Pending, Active }

    private Point? _downPoint;
    private FileItem? _downItem;
    private int _anchorIndex = -1;
    private DragState _drag;
    private bool _bandActive;
    private Point _bandOrigin;
    private HashSet<int> _preBandSelection = [];
    private bool _downWasSelected;
    private bool _downOnName;
    private DispatcherTimer? _clickRenameTimer;

    private void InitializeFileListMouse()
    {
        // Tunnel and handled, so the list's own click selection never runs
        FileList.AddHandler(PointerPressedEvent, OnFileListTunnelPressed, RoutingStrategies.Tunnel);
        FileList.AddHandler(PointerMovedEvent, OnFileListPointerMoved, RoutingStrategies.Tunnel);
        FileList.AddHandler(PointerReleasedEvent, OnFileListTunnelReleased, RoutingStrategies.Tunnel);
        FileList.AddHandler(PointerCaptureLostEvent, (_, _) => EndGesture(), RoutingStrategies.Bubble);
    }

    private void OnFileListTunnelPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } viewModel || (e.Source as Visual)?.FindAncestorOfType<ScrollBar>(includeSelf: true) is not null)
            return;

        // The rename box places its caret and selects text itself
        if (RenameItemOf(e.Source, out _) is not null)
            return;

        CancelClickRename();

        var point = e.GetCurrentPoint(FileList);
        var properties = point.Properties;
        var container = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        var item = container?.DataContext as FileItem;
        var index = item is null ? -1 : Pane!.Items.IndexOf(item);
        var modifiers = e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift);
        var wasSelected = index >= 0 && FileList.Selection.IsSelected(index);

        // The list's own click would focus the row; keyboard shortcuts (F2, Delete...) need it
        if (container is not null)
            container.Focus(NavigationMethod.Pointer);
        else
            FileList.Focus(NavigationMethod.Pointer);

        e.Handled = true;

        if (properties.IsMiddleButtonPressed)
        {
            if (index >= 0 && !wasSelected)
                SelectOnly(index);

            return;
        }

        if (properties.IsRightButtonPressed)
        {
            if (index >= 0 && !wasSelected)
                SelectOnly(index);
            else if (index < 0 && modifiers is KeyModifiers.None)
                FileList.Selection.Clear();

            return;
        }

        if (!properties.IsLeftButtonPressed)
            return;

        if (e.ClickCount > 1)
        {
            if (item is not null)
                Pane!.DoubleClick(item);

            EndGesture();
            return;
        }

        if (index >= 0)
        {
            if (!wasSelected && modifiers is KeyModifiers.None)
                SelectOnly(index);

            _drag = wasSelected || IsIconOrNameHit(e, container!) ? DragState.Pending : DragState.None;
            _downWasSelected = wasSelected;
            _downOnName = IsNameHit(e, container!);
        }
        else
        {
            if (modifiers is KeyModifiers.None)
                FileList.Selection.Clear();

            _drag = DragState.None;
        }

        _downItem = item;
        _downPoint = point.Position;
        _pressArgs = e;
        e.Pointer.Capture(FileList);
    }

    private void OnFileListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_downPoint is not { } down || _drag is DragState.Active)
            return;

        if (!e.GetCurrentPoint(FileList).Properties.IsLeftButtonPressed)
        {
            EndGesture();
            return;
        }

        var position = e.GetPosition(FileList);
        if (_bandActive)
        {
            UpdateBand(e);
            return;
        }

        var delta = position - down;
        if (delta.X * delta.X + delta.Y * delta.Y < AdbExplorerConst.DRAG_START_DISTANCE_SQUARED)
            return;

        if (_drag is DragState.Pending && FileList.Selection.Count > 0)
        {
            BeginFileDrag();
            return;
        }

        _drag = DragState.None;
        StartBand(e);
    }

    private void OnFileListTunnelReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton is not MouseButton.Left)
            return;

        var item = _downItem;
        var clicked = _downPoint is not null && !_bandActive && _drag is not DragState.Active;
        EndGesture();
        e.Pointer.Capture(null);
        e.Handled = true;

        if (!clicked || item is null || ViewModel is not { } viewModel)
            return;

        var index = Pane!.Items.IndexOf(item);
        if (index < 0)
            return;

        var modifiers = e.KeyModifiers;
        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            SelectRange(_anchorIndex < 0 ? index : _anchorIndex, index);
        }
        else if (modifiers.HasFlag(KeyModifiers.Control))
        {
            if (FileList.Selection.IsSelected(index))
                FileList.Selection.Deselect(index);
            else
                FileList.Selection.Select(index);

            _anchorIndex = index;
        }
        else if (!FileList.Selection.IsSelected(index) || FileList.Selection.Count != 1)
        {
            SelectOnly(index);
        }
        else if (_downWasSelected && _downOnName && Pane!.Actions.RenameEnabled && !item.Rename.IsActive)
        {
            StartClickRename(item);
        }
    }

    /// <summary>
    /// A click on the name of the only selected item renames it once the double-click time has passed
    /// without another click, as in the Windows app.
    /// </summary>
    private void StartClickRename(FileItem item)
    {
        CancelClickRename();
        _clickRenameTimer = new DispatcherTimer { Interval = AdbExplorerConst.RENAME_CLICK_DELAY };
        _clickRenameTimer.Tick += (_, _) =>
        {
            CancelClickRename();
            if (ViewModel is { } viewModel && FileList.Selection.Count == 1 && FileList.SelectedItem == item && Pane!.Actions.RenameEnabled)
                Pane!.StartRename(item);
        };
        _clickRenameTimer.Start();
    }

    private void CancelClickRename()
    {
        _clickRenameTimer?.Stop();
        _clickRenameTimer = null;
    }

    private void EndGesture()
    {
        _downPoint = null;
        _downItem = null;
        _pressArgs = null;
        _drag = DragState.None;
        _bandActive = false;
        SelectionRect.IsVisible = false;
    }

    /// <summary>Back to the list after an edit: the selected row, as a click would leave it.</summary>
    private void FocusList()
    {
        if (FileList.SelectedIndex >= 0 && FileList.ContainerFromIndex(FileList.SelectedIndex) is { } row)
            row.Focus();
        else
            FileList.Focus();
    }

    private void SelectOnly(int index)
    {
        FileList.Selection.Clear();
        FileList.Selection.Select(index);
        _anchorIndex = index;
    }

    private void SelectRange(int from, int to)
    {
        FileList.Selection.BeginBatchUpdate();
        FileList.Selection.Clear();
        FileList.Selection.SelectRange(Math.Min(from, to), Math.Max(from, to));
        FileList.Selection.EndBatchUpdate();
    }

    /// <summary>
    /// In Details the whole Name column, elsewhere the name's text: a click there renames, as the Windows app's MouseUpOnName.
    /// </summary>
    private bool IsNameHit(PointerEventArgs e, ListBoxItem container)
    {
        if (Pane is { IsDetailsView: false })
            return IsIconOrNameHit(e, container, nameOnly: true);

        var x = e.GetPosition(container).X - container.Padding.Left;

        return ViewModel is { } viewModel && x >= DetailsColumns.IconWidth && x < DetailsColumns.IconWidth + viewModel.Columns.NameWidth;
    }

    /// <summary>
    /// As the Windows app's IsExplorerNameOrIconHit, in every view: the press is on the item's picture or on its name's
    /// text itself. Elsewhere on an unselected item a rubber band starts instead of a drag.
    /// </summary>
    private bool IsIconOrNameHit(PointerEventArgs e, ListBoxItem container, bool nameOnly = false)
    {
        // In Details, only the icon and Name columns count, not the other columns' text
        double? maxX = null;
        if (Pane is { IsDetailsView: true } && ViewModel is { } viewModel)
            maxX = container.Padding.Left + DetailsColumns.IconWidth + viewModel.Columns.NameWidth;

        foreach (var visual in container.GetVisualDescendants().OfType<Control>())
        {
            if (!visual.IsEffectivelyVisible || visual.FindAncestorOfType<TextBox>() is not null || (nameOnly && visual is not HighlightTextBlock))
                continue;

            var width = visual.Bounds.Width;
            if (visual is TextBlock text)
                width = Math.Min(width, text.TextLayout.WidthIncludingTrailingWhitespace);
            else if (visual is not (Image or FileThumbnailView or AppIconView or ComposedIconView))
                continue;

            if (visual.TranslatePoint(default, container) is not { } origin || (maxX is { } limit && origin.X >= limit))
                continue;

            if (new Rect(origin, new Size(width, visual.Bounds.Height)).Contains(e.GetPosition(container)))
                return true;
        }

        return false;
    }

    // Rows are positioned in the items panel's space, which scrolls with them
    private Visual? ContentSpace => FileList.ItemsPanelRoot;

    private double RowHeight => FileList.GetRealizedContainers().FirstOrDefault()?.Bounds.Height is > 0 and var height ? height : 32;

    private double RowWidth => FileList.GetRealizedContainers().FirstOrDefault()?.Bounds.Width ?? double.PositiveInfinity;

    private void StartBand(PointerEventArgs e)
    {
        if (ContentSpace is not { } content || _downPoint is not { } down || FileList.TranslatePoint(down, content) is not { } origin)
            return;

        _bandOrigin = origin;
        _preBandSelection = [.. FileList.Selection.SelectedIndexes];
        _bandActive = true;
        PaintSelectionRect();
        SelectionRect.IsVisible = true;
        UpdateBand(e);
    }

    private void UpdateBand(PointerEventArgs e)
    {
        if (ContentSpace is not { } content || ViewModel is not { } viewModel)
            return;

        // The band stays inside the list's viewport, as in the Windows app
        var viewport = FileList.Bounds.Size;
        var position = e.GetPosition(FileList);
        position = new(Math.Clamp(position.X, 0, viewport.Width), Math.Clamp(position.Y, 0, viewport.Height));
        if (FileList.TranslatePoint(position, content) is not { } current)
            return;

        var band = new Rect(_bandOrigin, current).Normalize();
        if (content.TranslatePoint(band.TopLeft, FileListHost) is { } topLeft)
        {
            Canvas.SetLeft(SelectionRect, topLeft.X);
            Canvas.SetTop(SelectionRect, topLeft.Y);
            SelectionRect.Width = band.Width;
            SelectionRect.Height = band.Height;
        }

        var rowHeight = RowHeight;
        var rowWidth = RowWidth;
        var toggle = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        // Icons sit in the panel's spaced cells, realized or not; the other views list one item per row
        var iconPanel = Pane!.IsIconView ? content as AdbVirtualizingWrapPanel : null;

        FileList.Selection.BeginBatchUpdate();
        try
        {
            for (var i = 0; i < Pane!.Items.Count; i++)
            {
                var row = iconPanel?.CellRect(i) ?? new Rect(0, i * rowHeight, rowWidth, rowHeight);
                var intersects = row.Intersects(band) && band.Width > 0 && band.Height > 0;
                var wasSelected = _preBandSelection.Contains(i);
                var select = toggle ? wasSelected ^ intersects : wasSelected || intersects;

                if (select != FileList.Selection.IsSelected(i))
                {
                    if (select)
                        FileList.Selection.Select(i);
                    else
                        FileList.Selection.Deselect(i);
                }
            }
        }
        finally
        {
            FileList.Selection.EndBatchUpdate();
        }
    }

    /// <summary>
    /// As the default file manager draws it, from the CSS it runs with: libadwaita ones (Nautilus) from libadwaita's
    /// and their own stylesheets in their binaries, GTK 3 ones (Nemo, Caja, Thunar) from the GTK theme's rubberband rule.
    /// Without either, a 1 px border of the accent over a 20% fill of it.
    /// </summary>
    private void PaintSelectionRect()
    {
        var isDark = Avalonia.Application.Current?.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        var appearance = Services.LinuxLook.Appearance;

        string? program = null;
        if (Platform.Linux.DirectSaveSupport.Current is { IsCompletedSuccessfully: true } probe)
            program = probe.Result.Program;

        var band = Platform.Linux.AdwaitaRubberband.ForProgram(program, isDark, appearance.Accent)
            ?? Platform.Linux.GtkRubberband.ForTheme(appearance.GtkTheme);

        if (band is not null)
        {
            SelectionRect.BorderBrush = band.Border is { } border ? Brush(border) : null;
            SelectionRect.BorderThickness = new(band.Border is null ? 0 : 1);
            SelectionRect.Background = band.Fill is { } fill ? Brush(fill) : null;
            SelectionRect.CornerRadius = new(band.CornerRadius);

            return;
        }

        var accent = this.TryFindResource("AccentFillColorDefaultBrush", ActualThemeVariant, out var resource) && resource is Avalonia.Media.ISolidColorBrush solid
            ? solid.Color
            : Avalonia.Media.Colors.Gray;
        SelectionRect.BorderBrush = new Avalonia.Media.SolidColorBrush(accent);
        SelectionRect.BorderThickness = new(1);
        SelectionRect.Background = new Avalonia.Media.SolidColorBrush(accent, 0.2);
        SelectionRect.CornerRadius = new(0);
    }

    private static Avalonia.Media.SolidColorBrush Brush(Platform.Linux.CssColor color)
        => new(Avalonia.Media.Color.FromArgb((byte)Math.Round(color.Alpha * 255), color.Red, color.Green, color.Blue));
}

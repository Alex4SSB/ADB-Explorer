using System.Collections.Specialized;
using ADB_Explorer.AvaloniaUI.Models;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>
/// The icon view's panel, as the Windows app's AdbVirtualizingWrapPanel over Wpf.Ui's VirtualizingWrapPanel:
/// equal cells sized by the first one, leftover width spread evenly, and containers only for the rows
/// in view plus <see cref="CachePages"/> pages on each side, recycled as they scroll out.
/// </summary>
public class AdbVirtualizingWrapPanel : VirtualizingPanel
{
    /// <summary>Pages realized before and after the viewport, as the Windows app's CacheLength="2,2" in pages.</summary>
    private const int CachePages = 2;

    /// <summary>
    /// Reserved strip on the right so icons are not laid out under / flush against the scrollbar.
    /// Applied in both measure and arrange, so the even spacing can't hand it back to the icons.
    /// </summary>
    private const double ScrollbarGutter = 12;

    /// <summary>Rows realized in the layout pass right after a Reset, before the rest follow at Background priority.</summary>
    private const int ResetInitialRows = 2;

    private readonly Dictionary<int, Control> _realized = [];
    private readonly Stack<Control> _recyclePool = new();
    private Rect _viewport;
    private Size _childSize;
    private int _perRow = 1;
    private int _start = -1;
    private int _end = -1;

    private int _prevEndIndex = -1;
    private int _prevItemsCount = -1;
    private CancellationTokenSource? _placeholderCts;
    private int _earliestPlaceholderIndex = -1;
    private bool _itemsReset;

    /// <summary>Rows realized from the top of the viewport since the last Reset, or -1 once the full range is.</summary>
    private int _resetRealizedRows = -1;
    private bool _rowGrowthScheduled;
    private bool _remeasureScheduled;

    /// <summary>The item <see cref="ScrollIntoView"/> brought in, until the view reaches it.</summary>
    private int _scrollToIndex = -1;

    public AdbVirtualizingWrapPanel()
    {
        EffectiveViewportChanged += OnEffectiveViewportChanged;
    }

    /// <summary>Cells in one row, as last laid out.</summary>
    public int ItemsPerRow => _perRow;

    /// <summary>The size every cell is laid out with.</summary>
    public Size ChildSize => _childSize;

    public int ItemsInView => _childSize.Height > 0
        ? (int)Math.Ceiling(_viewport.Height / _childSize.Height) * _perRow
        : 0;

    /// <summary>Last realized item index range (visible + cache), or (-1, -1).</summary>
    public (int Start, int End) VisibleRange => (_start, _end);

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        var old = _viewport;
        _viewport = e.EffectiveViewport;

        if (_scrollToIndex >= 0 && _viewport.Intersects(CellRect(_scrollToIndex)))
            _scrollToIndex = -1;

        if (_childSize.Height <= 0 || RowOf(old.Top) != RowOf(_viewport.Top) || RowOf(old.Bottom) != RowOf(_viewport.Bottom))
            InvalidateMeasure();
    }

    private int RowOf(double y)
    {
        if (_childSize.Height <= 0)
            return 0;

        var rows = (Items.Count + _perRow - 1) / _perRow;
        return Math.Clamp((int)Math.Floor(y / _childSize.Height), 0, rows);
    }

    private static Size ShrinkWidthForScrollbar(Size size)
    {
        if (double.IsInfinity(size.Width) || size.Width <= ScrollbarGutter * 2)
            return size;

        return new Size(Math.Max(0, size.Width - ScrollbarGutter), size.Height);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = Items.Count;
        if (count == 0)
        {
            RecycleOutside(0, -1);
            _start = _end = -1;
            return default;
        }

        var outer = availableSize;
        availableSize = ShrinkWidthForScrollbar(availableSize);

        // The first container gives the cell size, which decides how many rows are in view
        if (_childSize == default)
        {
            var first = Realize(0);
            first.Measure(Size.Infinity);
            _childSize = first.DesiredSize;
        }

        _perRow = double.IsInfinity(availableSize.Width)
            ? count
            : Math.Max(1, (int)Math.Floor(availableSize.Width / Math.Max(1, _childSize.Width)));

        var rows = (count + _perRow - 1) / _perRow;
        var (start, end) = LimitRangeAfterReset(UpdateItemRange(count));
        TrackPlaceholders(start, end, count);

        RecycleOutside(start, end);
        _start = start;
        _end = end;

        for (var index = start; index <= end; index++)
            Realize(index).Measure(Size.Infinity);

        // A cell size other than this pass's leaves a stale layout, so measure again
        if (CellSize() is { } cell && cell != _childSize)
        {
            _childSize = cell;
            ScheduleRemeasure();
        }

        var width = double.IsInfinity(outer.Width) ? _childSize.Width * _perRow : outer.Width;        return new Size(width, rows * _childSize.Height);
    }

    /// <summary>The visible rows, plus <see cref="CachePages"/> pages before and after, as Wpf.Ui's UpdateItemRange.</summary>
    private (int Start, int End) UpdateItemRange(int count)
    {
        var viewport = _viewport;
        if (viewport.Height <= 0)
            viewport = new Rect(0, 0, 0, _childSize.Height * 4);

        var startIndex = RowOf(viewport.Top) * _perRow;
        var endIndex = Math.Min((RowOf(viewport.Bottom) * _perRow) + (_perRow - 1), count - 1);

        var itemsPerPage = endIndex - startIndex + 1;
        startIndex = Math.Max(startIndex - (CachePages * itemsPerPage), 0);
        endIndex = Math.Min(endIndex + (CachePages * itemsPerPage), count - 1);

        return (startIndex, endIndex);
    }

    /// <summary>
    /// A Reset (e.g. a sort) drops every container, and rebuilding a full viewport of tiles blocks the UI.
    /// Realize the top rows right away and the rest one row per Background pass, top-down.
    /// </summary>
    private (int Start, int End) LimitRangeAfterReset((int Start, int End) range)
    {
        if (_itemsReset)
        {
            _itemsReset = false;
            _resetRealizedRows = ResetInitialRows;
        }

        if (_resetRealizedRows < 0)
            return range;

        if (Items.Count == 0 || _childSize.Height <= 0)
        {
            _resetRealizedRows = -1;
            return range;
        }

        var firstRow = RowOf(_viewport.Top);
        var start = Math.Max(range.Start, firstRow * _perRow);
        var end = Math.Min(range.End, ((firstRow + _resetRealizedRows) * _perRow) - 1);

        if (end >= range.End)
        {
            _resetRealizedRows = -1;
            return range;
        }

        ScheduleRowGrowth();
        return (start, end);
    }

    private void ScheduleRowGrowth()
    {
        if (_rowGrowthScheduled)
            return;

        _rowGrowthScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _rowGrowthScheduled = false;
            if (_resetRealizedRows < 0)
                return;

            _resetRealizedRows++;
            InvalidateMeasure();
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// The tallest realized cell: names wrap to one line or two, and sizing rows from one cell
    /// clipped the others, and changed the row height back and forth while scrolling. A new
    /// cell width (another view size) starts over; placeholders say nothing about the real cell.
    /// </summary>
    private Size? CellSize()
    {
        var cells = _realized.Where(pair => !IsPlaceholder(pair.Key))
            .Select(pair => pair.Value.DesiredSize)
            .Where(size => size != default)
            .ToList();

        if (cells.Count == 0)
            return null;

        var width = cells[0].Width;
        var height = cells.Where(size => size.Width == width).Max(size => size.Height);
        if (width == _childSize.Width)
            height = Math.Max(height, _childSize.Height);

        return new Size(width, height);
    }

    /// <summary>Measures again once the current layout pass is over - invalidating from within it is ignored.</summary>
    private void ScheduleRemeasure()
    {
        if (_remeasureScheduled)
            return;

        _remeasureScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _remeasureScheduled = false;
            InvalidateMeasure();
        }, DispatcherPriority.Render);
    }

    /// <summary>
    /// For a large viewport increase (e.g. switching to full screen), realize all new items instantly as
    /// lightweight placeholders, then progressively restore real content at Background priority.
    /// </summary>
    private void TrackPlaceholders(int start, int end, int count)
    {
        // Reset tracking when the items collection changes (e.g. navigation to a new folder)
        if (count != _prevItemsCount)
        {
            _placeholderCts?.Cancel();
            _earliestPlaceholderIndex = -1;
            _prevItemsCount = count;
            _prevEndIndex = end;
            return;
        }

        // The end didn't grow (scroll up, jump to selection, first call)
        if (_prevEndIndex < 0 || end <= _prevEndIndex)
        {
            _prevEndIndex = end;
            return;
        }

        var newItems = end - _prevEndIndex;
        var threshold = 3 * Math.Max(_perRow, 1);
        if (newItems > threshold)
            BeginPlaceholderTransition(Math.Max(_prevEndIndex + 1, start), end);

        _prevEndIndex = end;
    }

    private void BeginPlaceholderTransition(int fromIndex, int toIndex)
    {
        _placeholderCts?.Cancel();
        _placeholderCts = new CancellationTokenSource();
        var token = _placeholderCts.Token;

        // A restore cancelled mid-way starts again from the earliest item it never restored
        var restoreFrom = fromIndex;
        if (_earliestPlaceholderIndex >= 0)
            restoreFrom = Math.Min(_earliestPlaceholderIndex, fromIndex);

        _earliestPlaceholderIndex = restoreFrom;

        for (var i = fromIndex; i <= toIndex && i < Items.Count; i++)
            SetPlaceholder(i, true);

        // Items up to inViewEnd are in the viewport and come back first, in larger batches
        var inViewEnd = Math.Min(restoreFrom + ItemsInView - 1, toIndex);
        Dispatcher.UIThread.Post(() => ProgressivelyRestore(restoreFrom, inViewEnd, toIndex, token), DispatcherPriority.Background);
    }

    private void ProgressivelyRestore(int index, int inViewEnd, int toIndex, CancellationToken token)
    {
        if (token.IsCancellationRequested || index > toIndex || index >= Items.Count)
        {
            if (!token.IsCancellationRequested)
                _earliestPlaceholderIndex = -1;

            return;
        }

        var batchSize = index <= inViewEnd ? 5 : 2;
        var end = Math.Min(index + batchSize - 1, Math.Min(toIndex, Items.Count - 1));

        for (var i = index; i <= end; i++)
            SetPlaceholder(i, false);

        if (end < toIndex && end < Items.Count - 1)
            Dispatcher.UIThread.Post(() => ProgressivelyRestore(end + 1, inViewEnd, toIndex, token), DispatcherPriority.Background);
        else
            _earliestPlaceholderIndex = -1;
    }

    private bool IsPlaceholder(int index) => Items[index] is FileItem { File.IsIconPlaceholder: true };

    private void SetPlaceholder(int index, bool value)
    {
        if (Items[index] is FileItem { File: { } file })
            file.IsIconPlaceholder = value;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var inner = ShrinkWidthForScrollbar(finalSize);
        CalculateSpacing(inner.Width, out var innerSpacing, out var outerSpacing);

        foreach (var (index, container) in _realized)
            container.Arrange(CellRect(index, innerSpacing, outerSpacing));

        return finalSize;
    }

    /// <summary>Spreads the unused row width evenly around the cells, as Wpf.Ui's SpacingMode.Uniform.</summary>
    private void CalculateSpacing(double width, out double innerSpacing, out double outerSpacing)
    {
        if (double.IsInfinity(width))
        {
            innerSpacing = outerSpacing = 0;
            return;
        }

        var totalItemsWidth = Math.Min(_childSize.Width * _perRow, width);
        innerSpacing = outerSpacing = (width - totalItemsWidth) / (_perRow + 1);
    }

    private Rect CellRect(int index, double innerSpacing, double outerSpacing) => new(
        outerSpacing + (index % _perRow * (_childSize.Width + innerSpacing)),
        index / _perRow * _childSize.Height,
        _childSize.Width,
        _childSize.Height);

    /// <summary>Where the item at <paramref name="index"/> is laid out, realized or not.</summary>
    public Rect CellRect(int index)
    {
        CalculateSpacing(ShrinkWidthForScrollbar(Bounds.Size).Width, out var innerSpacing, out var outerSpacing);
        return CellRect(index, innerSpacing, outerSpacing);
    }

    private Control Realize(int index)
    {
        if (_realized.TryGetValue(index, out var existing))
            return existing;

        var generator = ItemContainerGenerator!;
        var item = Items[index];

        Control container;
        if (!generator.NeedsContainer(item, index, out var recycleKey))
        {
            container = (Control)item!;
        }
        else if (_recyclePool.Count > 0)
        {
            container = _recyclePool.Pop();
            container.IsVisible = true;
        }
        else
        {
            container = generator.CreateContainer(item, index, recycleKey);
        }

        if (container.Parent is null)
            AddInternalChild(container);

        generator.PrepareItemContainer(container, item, index);
        _realized[index] = container;
        generator.ItemContainerPrepared(container, item, index);

        return container;
    }

    /// <summary>
    /// Recycles every container outside <paramref name="start"/>..<paramref name="end"/>, except a focused one:
    /// hiding it would drop keyboard focus, so paging keys would stop working.
    /// </summary>
    private void RecycleOutside(int start, int end)
    {
        foreach (var (index, container) in _realized.Where(kv => kv.Key < start || kv.Key > end).ToList())
        {
            if (index != _scrollToIndex && !container.IsKeyboardFocusWithin)
                Recycle(index);
        }
    }

    private void Recycle(int index)
    {
        if (!_realized.Remove(index, out var container))
            return;

        // An item that's its own container belongs to the item, not to the pool
        if (Items.Count > index && ReferenceEquals(Items[index], container))
        {
            RemoveInternalChild(container);
            return;
        }

        ItemContainerGenerator!.ClearItemContainer(container);
        container.IsVisible = false;
        _recyclePool.Push(container);
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(items, e);

        if (e.Action is NotifyCollectionChangedAction.Reset)
            _itemsReset = true;

        // A replaced item leaves the others in place: apps get their names one by one while the view scrolls
        if (e is { Action: NotifyCollectionChangedAction.Replace, OldItems.Count: var replaced } && replaced == e.NewItems?.Count)
        {
            for (var i = 0; i < replaced; i++)
                Recycle(e.NewStartingIndex + i);

            InvalidateMeasure();
            return;
        }

        // Indexes shift on any other change, so start over; the pool keeps the containers for reuse
        _scrollToIndex = -1;
        foreach (var index in _realized.Keys.ToList())
            Recycle(index);

        // Another folder's names may all fit on one line
        if (items.Count == 0 || e.Action is NotifyCollectionChangedAction.Reset)
            _childSize = default;

        InvalidateMeasure();
    }

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Items.Count)
            return null;

        var container = Realize(index);
        container.Measure(Size.Infinity);

        // Kept until the view reaches it, or a measure before that would hand its container to another row
        _scrollToIndex = index;

        var rect = CellRect(index);        container.Arrange(rect);
        this.BringIntoView(rect);

        return container;
    }

    protected override Control? ContainerFromIndex(int index) => _realized.GetValueOrDefault(index);

    protected override int IndexFromContainer(Control container)
    {
        foreach (var (index, realized) in _realized)
        {
            if (ReferenceEquals(realized, container))
                return index;
        }

        return -1;
    }

    protected override IEnumerable<Control>? GetRealizedContainers() => _realized.Values;

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var count = Items.Count;
        if (count == 0)
            return null;

        var current = from is Control control ? IndexFromContainer(control) : -1;
        var pageItems = _perRow * VisibleRows();
        var target = direction switch
        {
            NavigationDirection.Left or NavigationDirection.Previous => current - 1,
            NavigationDirection.Right or NavigationDirection.Next => current + 1,
            NavigationDirection.Up => current - _perRow,
            NavigationDirection.Down => current + _perRow,
            NavigationDirection.First => 0,
            NavigationDirection.Last => count - 1,
            NavigationDirection.PageUp => current - pageItems,
            NavigationDirection.PageDown => current + pageItems,
            _ => -1,
        };

        if (current < 0)
            target = 0;

        return ScrollIntoView(Math.Clamp(target, 0, count - 1));
    }

    private int VisibleRows() => _childSize.Height > 0
        ? Math.Max(1, (int)(_viewport.Height / _childSize.Height))
        : 1;
}

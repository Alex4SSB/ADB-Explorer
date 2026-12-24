using Avalonia.Threading;
using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Helpers;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using ADB_Explorer.Models;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// The list's drag and drop, as in the Windows app: the selection drags onto a folder row or the open folder
/// of a pane on the same device (a move, Ctrl copies), and files from the desktop's file manager are pushed.
/// </summary>
public partial class ExplorerPaneView
{
    // Marks a drag of this app's items; the items stay in the view model of the pane they came from
    internal static readonly DataFormat<string> ItemsFormat = DataFormat.CreateInProcessFormat<string>("adb-explorer-items");

    private PointerPressedEventArgs? _pressArgs;

    /// <summary>How far the last drag got, for the debug pipe.</summary>
    internal static string DragTrace { get; private set; } = "";
    private ListBoxItem? _dropRow;

    private void InitializeDragDrop()
    {
        DragDrop.SetAllowDrop(FileList, true);
        // Entering another element raises DragEnter instead of DragOver
        FileList.AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        FileList.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        FileList.AddHandler(DragDrop.DragLeaveEvent, (_, _) => SetDropHighlight(null));
        FileList.AddHandler(DragDrop.DropEvent, OnDrop);

        // A tab splits the pane from anywhere on it, the drive view and empty space too
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, (_, e) => OnTabDragOver(e, drop: false));
        AddHandler(DragDrop.DragOverEvent, (_, e) => OnTabDragOver(e, drop: false));
        AddHandler(DragDrop.DropEvent, (_, e) => OnTabDragOver(e, drop: true));
        AddHandler(DragDrop.DragLeaveEvent, (_, e) =>
        {
            if (!new Rect(Bounds.Size).Contains(e.GetPosition(this)))
                TabDropHints.HideSplit();
        }, handledEventsToo: true);

        // A drive drags onto the tab strip, which opens it in a new tab
        AppDrag.Attach(DriveList, source => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { DataContext: DriveViewModel } card ? card : null, async (press, card) =>
        {
            if (Pane is { } pane && card.DataContext is DriveViewModel drive)
                await AppDrag.DragLocationAsync(DriveList, press, new(pane.SelectedDevice, new(drive.Path)), DragGhost.BeginDrive(card, drive));
        });
    }

    private async void BeginFileDrag()
    {
        DragTrace = "begin";
        if (_pressArgs is not { } press || Pane is not { } pane)
            return;

        _downPoint = press.GetPosition(FileList);
        _drag = DragState.Active;
        pane.BeginDrag([.. pane.SelectedItems]);
        AppDrag.Ghost = DragGhost.Begin(this, pane.DraggedItems);

        DataTransfer data = new();
        data.Add(DataTransferItem.Create(ItemsFormat, "items"));

        try
        {
            DragTrace = "dragging";
            // Out of the window, a file manager that takes XDS names the folder, and the items are pulled there
            var dragged = pane.DraggedItems;
            var external = XdsDragSource.TryStart(dragged.FirstOrDefault()?.Name ?? "", folder =>
                Dispatcher.UIThread.Post(() => _ = pane.PullDropped(dragged, folder)));

            var result = await InAppDrag.RunAsync(FileList, press, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link, external);
            DragTrace += $" result={result}";
        }
        finally
        {
            AppDrag.Ghost?.End();
            AppDrag.Ghost = null;
            pane.EndDrag();
            SetDropHighlight(null);
            EndGesture();
        }
    }

    /// <summary>The files of this computer a drag brings; null for the app's own items.</summary>
    internal static IReadOnlyList<string>? LocalPathsOf(DragEventArgs e)
    {
        if (e.DataTransfer.Contains(ItemsFormat))
            return null;

        return e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];
    }

    private ClipboardEffect EffectOf(DragEventArgs e, out DropTarget? target, out ListBoxItem? row)
    {
        row = null;
        target = null;
        if (Pane is not { } pane)
            return ClipboardEffect.None;

        var container = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        var item = container?.DataContext as FileItem;
        target = pane.DropTargetOf(item);
        if (target is not null && item is not null && target.Folder == item.FullPath)
            row = container;

        var localPaths = LocalPathsOf(e);
        var fromApp = localPaths is null;
        if (localPaths is { Count: 0 })
            target = null;

        // The dragged items belong to the pane they came from, this one or the other side of the split
        var source = pane.Host.DragSource ?? pane;

        // The items' own folder, with no key held: no drop, but the plain arrow rather than the no-entry sign
        InAppDrag.PlainCursor = fromApp && target is not null && e.KeyModifiers is KeyModifiers.None && source.IsDraggedItemsFolder(target);

        return source.DropEffect(target, localPaths, e.KeyModifiers);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (OnTabDragOver(e, drop: false))
            return;

        var effect = EffectOf(e, out var target, out var row);
        e.DragEffects = (DragDropEffects)effect;
        AppDrag.Ghost?.SetTarget(e.DragEffects, target);

        SetDropHighlight(effect is ClipboardEffect.None ? null : row);
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (OnTabDragOver(e, drop: true))
            return;

        var effect = EffectOf(e, out var target, out _);
        DragTrace += $" drop={effect} target={target?.Folder is not null}";
        SetDropHighlight(null);
        e.Handled = true;

        if (target is null || effect is ClipboardEffect.None || Pane is not { } pane)
            return;

        if (e.DataTransfer.Contains(ItemsFormat))
        {
            await (pane.Host.DragSource ?? pane).DropItems(target, effect);
            return;
        }

        await pane.DropLocalPaths(target, LocalPathsOf(e) ?? []);
    }

    /// <summary>A tab dropped on a pane splits that pane's tab with it, on the edge of the pane it lands nearest.</summary>
    /// <returns>Whether the drag is a tab's, handled here.</returns>
    private bool OnTabDragOver(DragEventArgs e, bool drop)
    {
        if (!e.DataTransfer.Contains(AppDrag.TabFormat))
            return false;

        e.Handled = true;
        e.DragEffects = DragDropEffects.None;
        TabDropHints.HidePill();
        if (AppDrag.Tab is not { } dragged || Pane is not { } pane)
            return true;

        var target = pane.SplitOwner ?? pane;
        var tabs = pane.Host.Tabs;
        if (!tabs.CanMerge(target, dragged) || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            TabDropHints.HideSplit();
            AppDrag.Ghost?.SetLabel(null);
            return true;
        }

        e.DragEffects = DragDropEffects.Move;

        // As the Windows app: the nearest edge, the four zones being the triangles cut by the diagonals
        var point = e.GetPosition(this);
        var side = new (SplitSide Side, double Distance)[]
        {
            (SplitSide.Left, point.X / Bounds.Width),
            (SplitSide.Right, 1 - point.X / Bounds.Width),
            (SplitSide.Top, point.Y / Bounds.Height),
            (SplitSide.Bottom, 1 - point.Y / Bounds.Height),
        }.MinBy(d => d.Distance).Side;

        if (!drop)
        {
            // The half the tab would take, and the split it makes, as the Windows app's drop hint and tooltip
            TabDropHints.ShowSplit(this, side);
            AppDrag.Ghost?.SetLabel(side.IsStacked() ? Strings.Resources.S_SPLIT_VERTICALLY : Strings.Resources.S_SPLIT_HORIZONTALLY);
            return true;
        }

        TabDropHints.HideSplit();

        // Dropped onto its own tab, it splits that tab instead
        if (ReferenceEquals(target, dragged))
            tabs.OpenSplit(target, side);
        else
            tabs.MergeTab(target, dragged, side);

        return true;
    }

    private void SetDropHighlight(ListBoxItem? row)
    {
        if (_dropRow == row)
            return;

        _dropRow?.Classes.Remove("dropTarget");
        row?.Classes.Add("dropTarget");
        _dropRow = row;
    }
}

using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// Drag and drop, as in the Windows app: the selection drags onto a folder row, the open folder or a tree
/// node of the same device (a move, Ctrl copies), and files from the desktop's file manager are pushed.
/// </summary>
public partial class MainWindow
{
    // Marks a drag of this app's items; the items themselves stay in the view model
    private static readonly DataFormat<string> ItemsFormat = DataFormat.CreateInProcessFormat<string>("adb-explorer-items");

    private PointerPressedEventArgs? _pressArgs;
    private ListBoxItem? _dropRow;
    private NavigationTreeNode? _dropNode;

    private void InitializeDragDrop()
    {
        foreach (var target in new Control[] { FileList, NavigationTree })
        {
            DragDrop.SetAllowDrop(target, true);
            // Entering another element raises DragEnter instead of DragOver
            target.AddHandler(DragDrop.DragEnterEvent, OnDragOver);
            target.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            target.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
            target.AddHandler(DragDrop.DropEvent, OnDrop);
        }
    }

    private async void BeginFileDrag()
    {
        if (_pressArgs is not { } press || ViewModel is not { } viewModel)
            return;

        // Losing the capture ends the gesture, so the drag claims it after
        press.Pointer.Capture(null);
        _downPoint = press.GetPosition(FileList);
        _drag = DragState.Active;
        viewModel.BeginDrag([.. viewModel.SelectedItems]);

        DataTransfer data = new();
        data.Add(DataTransferItem.Create(ItemsFormat, "items"));

        try
        {
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        finally
        {
            viewModel.EndDrag();
            SetDropHighlight(null, null);
            EndGesture();
        }
    }

    private DropTarget? DropTargetAt(object? sender, DragEventArgs e, out ListBoxItem? row, out NavigationTreeNode? node)
    {
        row = null;
        node = null;
        if (ViewModel is not { } viewModel)
            return null;

        if (sender == NavigationTree)
        {
            if (NodeUnder(e.Source) is not { } treeNode || viewModel.DropTargetOf(treeNode) is not { } nodeTarget)
                return null;

            node = treeNode;

            return nodeTarget;
        }

        var container = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        var item = container?.DataContext as FileItem;
        var target = viewModel.DropTargetOf(item);
        if (target is not null && item is not null && target.Folder == item.FullPath)
            row = container;

        return target;
    }

    private ClipboardEffect EffectOf(object? sender, DragEventArgs e, out DropTarget? target, out ListBoxItem? row, out NavigationTreeNode? node)
    {
        target = DropTargetAt(sender, e, out row, out node);
        var fromApp = e.DataTransfer.Contains(ItemsFormat);
        if (!fromApp && !e.DataTransfer.Contains(DataFormat.File))
            target = null;

        return ViewModel?.DropEffect(target, fromApp, e.KeyModifiers.HasFlag(KeyModifiers.Control)) ?? ClipboardEffect.None;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var effect = EffectOf(sender, e, out _, out var row, out var node);
        e.DragEffects = effect switch
        {
            ClipboardEffect.Copy => DragDropEffects.Copy,
            ClipboardEffect.Move => DragDropEffects.Move,
            _ => DragDropEffects.None,
        };

        if (effect is ClipboardEffect.None)
            SetDropHighlight(null, null);
        else
            SetDropHighlight(row, node);

        e.Handled = true;
    }

    // Leaving the list can arrive after the tree's first DragOver, so each control clears only its own mark
    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (sender == NavigationTree)
            SetDropHighlight(_dropRow, null);
        else
            SetDropHighlight(null, _dropNode);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var effect = EffectOf(sender, e, out var target, out _, out _);
        SetDropHighlight(null, null);
        e.Handled = true;

        if (target is null || effect is ClipboardEffect.None || ViewModel is not { } viewModel)
            return;

        if (e.DataTransfer.Contains(ItemsFormat))
        {
            await viewModel.DropItems(target, effect);
            return;
        }

        var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];
        await viewModel.DropLocalPaths(target, paths);
    }

    private void SetDropHighlight(ListBoxItem? row, NavigationTreeNode? node)
    {
        if (_dropRow != row)
        {
            _dropRow?.Classes.Remove("dropTarget");
            row?.Classes.Add("dropTarget");
            _dropRow = row;
        }

        if (_dropNode != node)
        {
            _dropNode?.IsDragOver = false;
            node?.IsDragOver = true;
            _dropNode = node;
        }
    }
}

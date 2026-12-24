using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>Drops on the navigation tree: a folder or drive node of the same device takes dragged items or local files.</summary>
public partial class MainWindow
{
    private NavigationTreeNode? _dropNode;

    private void InitializeDragDrop()
    {
        DragDrop.SetAllowDrop(NavigationTree, true);
        NavigationTree.AddHandler(DragDrop.DragEnterEvent, OnTreeDragOver);
        NavigationTree.AddHandler(DragDrop.DragOverEvent, OnTreeDragOver);
        NavigationTree.AddHandler(DragDrop.DragLeaveEvent, (_, _) => SetDropHighlight(null));
        NavigationTree.AddHandler(DragDrop.DropEvent, OnTreeDrop);
    }

    /// <summary>The pane the dragged items came from, else the focused one (for local files).</summary>
    private ExplorerPaneViewModel? DropPane => ViewModel is { } viewModel ? viewModel.DragSource ?? viewModel.Pane : null;

    private ClipboardEffect EffectOf(DragEventArgs e, out DropTarget? target, out NavigationTreeNode? node)
    {
        target = null;
        node = null;
        if (DropPane is not { } pane || NodeUnder(e.Source) is not { } treeNode || pane.DropTargetOf(treeNode) is not { } nodeTarget)
            return ClipboardEffect.None;

        var localPaths = ExplorerPaneView.LocalPathsOf(e);
        if (localPaths is { Count: 0 })
            return ClipboardEffect.None;

        node = treeNode;
        target = nodeTarget;

        return pane.DropEffect(target, localPaths, e.KeyModifiers);
    }

    private void OnTreeDragOver(object? sender, DragEventArgs e)
    {
        var effect = EffectOf(e, out var target, out var node);
        e.DragEffects = (DragDropEffects)effect;
        AppDrag.Ghost?.SetTarget(e.DragEffects, target);

        SetDropHighlight(effect is ClipboardEffect.None ? null : node);
        e.Handled = true;
    }

    private async void OnTreeDrop(object? sender, DragEventArgs e)
    {
        var effect = EffectOf(e, out var target, out _);
        SetDropHighlight(null);
        e.Handled = true;

        if (target is null || effect is ClipboardEffect.None || DropPane is not { } pane)
            return;

        if (e.DataTransfer.Contains(ExplorerPaneView.ItemsFormat))
        {
            await pane.DropItems(target, effect);
            return;
        }

        await pane.DropLocalPaths(target, ExplorerPaneView.LocalPathsOf(e) ?? []);
    }

    private void SetDropHighlight(NavigationTreeNode? node)
    {
        if (_dropNode == node)
            return;

        _dropNode?.IsDragOver = false;
        node?.IsDragOver = true;
        _dropNode = node;
    }
}

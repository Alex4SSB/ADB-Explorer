using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.Helpers;
using ADB_Explorer.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// Renaming a folder, and naming a new one, in the navigation tree, as the Windows app's NavigationPane.Rename:
/// Enter or leaving the box commits, Esc and F2 end the edit without changes.
/// </summary>
public partial class MainWindow
{
    private const int TreeRenameAttempts = 8;

    private NavigationTreeViewModel? _renameTree;

    private readonly NameChecklist _treeNameChecklist = new();

    private void InitializeTreeRename()
    {
        NavigationTree.AddHandler(KeyDownEvent, OnTreeRenameKeyDown, RoutingStrategies.Tunnel);
        NavigationTree.AddHandler(LostFocusEvent, OnTreeRenameLostFocus, RoutingStrategies.Bubble);
        NavigationTree.AddHandler(TextBox.TextChangedEvent, OnTreeRenameTextChanged, RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (_renameTree is not null)
                _renameTree.NodeEditStarted -= OnTreeEditStarted;

            _renameTree = ViewModel?.Tree;
            if (_renameTree is not null)
                _renameTree.NodeEditStarted += OnTreeEditStarted;
        };
    }

    private void OnTreeEditStarted(object? sender, NavigationTreeNode node) => ShowTreeRename(node, attempt: 0);

    /// <summary>A new folder's row, or its parent's, may take a few layouts to appear.</summary>
    private void ShowTreeRename(NavigationTreeNode node, int attempt) => Dispatcher.UIThread.Post(() =>
    {
        if (!node.IsInEditMode)
            return;

        var box = NavigationTree.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => NodeOf(b) == node && b.IsEffectivelyVisible);
        if (box is null)
        {
            if (attempt < TreeRenameAttempts)
                ShowTreeRename(node, attempt + 1);

            return;
        }

        box.Text = node.DisplayName;
        box.BringIntoView();
        box.Focus();
        box.SelectAll();

        CheckTreeName(node, box);
        _treeNameChecklist.Show(box, isCentered: false);
    }, DispatcherPriority.Background);

    private static NavigationTreeNode? NodeOf(object? source)
        => source is TextBox box && box.Classes.Contains("treeRename") ? box.DataContext as NavigationTreeNode : null;

    private static TextBox? TreeRenameBox(object? source)
    {
        var box = (source as Avalonia.Visual)?.FindAncestorOfType<TextBox>(includeSelf: true);

        return NodeOf(box) is null ? null : box;
    }

    private void OnTreeRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (_renameTree is not { EditingNode: not null } tree || TreeRenameBox(e.Source) is not { } box)
            return;

        switch (e.Key)
        {
            case Key.Enter:
                tree.CommitEdit(box.Text ?? "", restorePreviousSelection: true);
                break;
            case Key.Escape or Key.F2:
                tree.EscapeEdit();
                break;
            // The box has no use for these, and the tree would move the selection
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown:
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnTreeRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_renameTree is not { } tree || TreeRenameBox(e.Source) is not { } box || NodeOf(box) is not { IsInEditMode: true })
            return;

        tree.CommitEdit(box.Text ?? "", restorePreviousSelection: !NavigationTree.IsKeyboardFocusWithin);
    }

    private void OnTreeRenameTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_renameTree is null
            || TreeRenameBox(e.Source) is not { } box
            || NodeOf(box) is not { IsInEditMode: true } node)
        {
            return;
        }

        if (NavigationTreeViewModel.GetRenameRestrictions(node) is { } restrictions)
            FilterName(box, restrictions.InvalidNameChars);

        CheckTreeName(node, box);
    }

    private void CheckTreeName(NavigationTreeNode node, TextBox box)
    {
        if (_renameTree is not { } tree || NavigationTreeViewModel.GetRenameRestrictions(node) is not { } restrictions)
            return;

        tree.UpdateRenameLegality(node, box.Text ?? "", restrictions);
        _treeNameChecklist.Update(new(node.IsRenameUnixLegal, node.IsRenameNamingLegal, node.IsRenameWindowsLegal, node.IsRenameDriveRootLegal, node.IsRenameUnique));
    }

    /// <summary>Drops the characters a drive refuses as they're typed.</summary>
    internal static void FilterName(TextBox box, IEnumerable<char> invalid)
    {
        if (box.Text is not { } text)
            return;

        var filtered = new string([.. text.Where(c => c != '/' && !invalid.Contains(c))]);
        if (filtered.Length == text.Length)
            return;

        var caret = box.CaretIndex;
        box.Text = filtered;
        box.CaretIndex = Math.Max(0, caret - (text.Length - filtered.Length));
    }
}

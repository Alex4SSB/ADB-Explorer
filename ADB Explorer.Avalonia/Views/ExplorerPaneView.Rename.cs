using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Helpers;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// The file list's inline rename, as the Windows app's RenameBox: the whole name is selected, characters
/// the drive refuses can't be typed, Enter commits, Esc cancels, and leaving the box commits.
/// </summary>
public partial class ExplorerPaneView
{
    private readonly NameChecklist _nameChecklist = new();

    private void InitializeRename()
    {
        FileList.AddHandler(KeyDownEvent, OnRenameKeyDown, RoutingStrategies.Tunnel);
        FileList.AddHandler(LostFocusEvent, OnRenameLostFocus, RoutingStrategies.Bubble);
        FileList.AddHandler(TextBox.TextChangedEvent, OnRenameTextChanged, RoutingStrategies.Bubble);
    }

    public void SelectOnly(FileItem item)
    {
        FileList.Selection.Clear();
        FileList.SelectedItem = item;
        _anchorIndex = FileList.SelectedIndex;
    }

    /// <summary>The row may only be realized once scrolled to, so the box is found after layout.</summary>
    private void OnRenameStarted(FileItem item)
    {
        FileList.ScrollIntoView(item);
        Dispatcher.UIThread.Post(() =>
        {
            if (BoxOf(item) is not { } box)
                return;

            box.Text = item.DisplayName;
            box.Focus();
            box.SelectAll();

            Pane?.CheckName(item, item.DisplayName);
            UpdateNameChecklist();
            _nameChecklist.Show(box, isCentered: Pane?.IsIconView is true);
        }, DispatcherPriority.Loaded);
    }

    private void UpdateNameChecklist()
    {
        if (Pane is { } pane)
            _nameChecklist.Update(pane.NameCheck, pane.IsCheckingName);
    }

    private void OnRenameRequested(FileItem item, ExplorerPaneViewModel.RenameEnd end)
    {
        if (ViewModel is not { } viewModel)
            return;

        if (end is ExplorerPaneViewModel.RenameEnd.Cancel)
            Pane!.CancelRename(item);
        else
            Pane!.CommitRename(item, BoxOf(item)?.Text ?? item.DisplayName);

        FocusList();
    }

    private TextBox? BoxOf(FileItem item)
        => FileList.ContainerFromItem(item)?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Classes.Contains("renameBox"));

    private static FileItem? RenameItemOf(object? source, out TextBox? box)
    {
        box = (source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true);

        return box is { } found && found.Classes.Contains("renameBox") ? found.DataContext as FileItem : null;
    }

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        // F2 has no key binding: Avalonia runs bindings even for a handled key, which would end the rename it starts
        if (RenameItemOf(e.Source, out var box) is not { } item)
        {
            if (e.Key is Key.F2 && e.KeyModifiers is KeyModifiers.None && Pane!.RenameCommand.CanExecute(null))
            {
                Pane!.RenameCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                if (Pane!.CommitRename(item, box!.Text ?? ""))
                    FocusList();

                e.Handled = true;
                break;
            case Key.Escape:
                Pane!.CancelRename(item);
                FocusList();
                e.Handled = true;
                break;
            case Key.F2:
                Pane!.CommitRename(item, box!.Text ?? "");
                FocusList();
                e.Handled = true;
                break;
            // The box has no use for Alt+arrows, and the list would take them to move focus out of the edit
            case Key.Up or Key.Down or Key.Left or Key.Right when e.KeyModifiers.HasFlag(KeyModifiers.Alt):
                e.Handled = true;
                break;
        }
    }

    private void OnRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel || RenameItemOf(e.Source, out var box) is not { } item || !item.Rename.IsActive)
            return;

        // A name that can't be used keeps the edit open, its reason in the status bar, as in the Windows app
        Pane!.CommitRename(item, box!.Text ?? "");
    }

    private void OnRenameTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (RenameItemOf(e.Source, out var box) is not { } item || Pane is not { ActionDevice: { } device } pane)
            return;

        MainWindow.FilterName(box!, DrivePaths.GetRestrictions(item.FullPath, device).InvalidNameChars);
        if (item.Rename.IsActive)
            pane.CheckName(item, box!.Text ?? "");
    }
}

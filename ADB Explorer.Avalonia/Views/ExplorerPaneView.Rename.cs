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
public partial class MainWindow
{
    private void InitializeRename()
    {
        FileList.AddHandler(KeyDownEvent, OnRenameKeyDown, RoutingStrategies.Tunnel);
        FileList.AddHandler(LostFocusEvent, OnRenameLostFocus, RoutingStrategies.Bubble);
        FileList.AddHandler(TextBox.TextChangedEvent, OnRenameTextChanged, RoutingStrategies.Bubble);
    }

    private void OnViewModelForRename(MainViewModel? old, MainViewModel? current)
    {
        if (old is not null)
        {
            old.RenameStarted -= OnRenameStarted;
            old.RenameRequested -= OnRenameRequested;
        }

        if (current is not null)
        {
            current.RenameStarted += OnRenameStarted;
            current.RenameRequested += OnRenameRequested;
        }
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

            box.Text = item.Name;
            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    private void OnRenameRequested(FileItem item, MainViewModel.RenameEnd end)
    {
        if (ViewModel is not { } viewModel)
            return;

        if (end is MainViewModel.RenameEnd.Cancel)
            viewModel.CancelRename(item);
        else
            viewModel.CommitRename(item, BoxOf(item)?.Text ?? item.Name);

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
            if (e.Key is Key.F2 && e.KeyModifiers is KeyModifiers.None && viewModel.RenameCommand.CanExecute(null))
            {
                viewModel.RenameCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                if (viewModel.CommitRename(item, box!.Text ?? ""))
                    FocusList();

                e.Handled = true;
                break;
            case Key.Escape:
                viewModel.CancelRename(item);
                FocusList();
                e.Handled = true;
                break;
            case Key.F2:
                viewModel.CommitRename(item, box!.Text ?? "");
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
        viewModel.CommitRename(item, box!.Text ?? "");
    }

    private void OnRenameTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (RenameItemOf(e.Source, out var box) is not { } item || box!.Text is not { } text || ViewModel?.ActionDevice is not { } device)
            return;

        var invalid = DrivePaths.GetRestrictions(item.FullPath, device).InvalidNameChars;
        if (text.IndexOfAny([.. invalid, '/']) < 0)
            return;

        var caret = box.CaretIndex;
        var filtered = new string([.. text.Where(c => c != '/' && !invalid.Contains(c))]);
        box.Text = filtered;
        box.CaretIndex = Math.Max(0, caret - (text.Length - filtered.Length));
    }
}

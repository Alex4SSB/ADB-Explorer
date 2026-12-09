using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using FluentAvalonia.UI.Controls;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class MainWindow : Window, IUserPrompts
{
    public MainWindow()
    {
        InitializeComponent();
        InitializeSidebar();
        InitializeHeaderBar();
        InitializeTreeMenu();
        InitializeFileListMouse();
        InitializeRename();
        InitializeDragDrop();
        InitializeSearch();
        InitializeKeyGuard();

        // List items mark the right-button release handled while selecting, so the menu never opens on its own
        FileList.AddHandler(PointerPressedEvent, OnFileListPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        FileList.AddHandler(PointerReleasedEvent, OnFileListPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>The item's own handler has selected it by now, so the menu is built for the new selection.</summary>
    private void OnFileListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(FileList).Properties.IsRightButtonPressed && FileList.ContextFlyout is MenuFlyout menu && ViewModel is { } viewModel)
            FileContextMenu.Fill(menu, viewModel);
    }

    /// <summary>Opens the menu when Avalonia's own right-click path didn't (an item marked the release handled).</summary>
    private void OnFileListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton is not MouseButton.Right || FileList.ContextFlyout is not MenuFlyout { IsOpen: false } menu
            || ViewModel is not { } viewModel)
            return;

        FileContextMenu.Fill(menu, viewModel);
        menu.ShowAt(FileList, showAtPointer: true);
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private MainViewModel? _renameViewModel;



    private void OnTreeChevronClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NavigationTreeNode node })
            node.IsExpanded = !node.IsExpanded;

        e.Handled = true;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        AttachSidebar(ViewModel);
        AttachViews(ViewModel);
        OnViewModelForRename(_renameViewModel, ViewModel);
        _renameViewModel = ViewModel;

        if (ViewModel is { } viewModel)
            viewModel.Prompts = this;
    }

    public async Task<string?> AskTextAsync(string title, string initialText, string confirmText)
    {
        var box = new TextBox { Text = initialText, MinWidth = 320 };
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = box,
            PrimaryButtonText = confirmText,
            CloseButtonText = Strings.Resources.S_CANCEL,
            DefaultButton = FAContentDialogButton.Primary,
        };

        // Select the name without a file's extension, as file managers do
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            var dot = initialText.LastIndexOf('.');
            box.SelectionStart = 0;
            box.SelectionEnd = dot > 0 ? dot : initialText.Length;
        };

        var result = await dialog.ShowAsync(this);
        if (result is not FAContentDialogResult.Primary)
            return null;

        return box.Text;
    }

    public async Task CopyTextAsync(string text)
    {
        if (Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    public void ChangeSelection(SelectionChange change)
    {
        switch (change)
        {
            case SelectionChange.All:
                FileList.SelectAll();
                break;
            case SelectionChange.None:
                FileList.UnselectAll();
                break;
            case SelectionChange.Invert:
                var selected = FileList.SelectedItems?.Cast<object>().ToHashSet() ?? [];
                FileList.SelectedItems?.Clear();
                foreach (var item in FileList.Items.Cast<object>().Where(i => !selected.Contains(i)))
                {
                    FileList.SelectedItems?.Add(item);
                }

                break;
        }
    }

    public async Task<string?> PickPathAsync(string title, bool file)
    {
        if (file)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = title, AllowMultiple = false });

            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = title, AllowMultiple = false });

        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<IReadOnlyList<string>> PickPathsAsync(string title, bool files)
    {
        IEnumerable<Avalonia.Platform.Storage.IStorageItem> picked;
        if (files)
            picked = await StorageProvider.OpenFilePickerAsync(new() { Title = title, AllowMultiple = true });
        else
            picked = await StorageProvider.OpenFolderPickerAsync(new() { Title = title, AllowMultiple = true });

        return [.. picked.Select(item => item.TryGetLocalPath()).OfType<string>()];
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 400 },
            PrimaryButtonText = confirmText,
            CloseButtonText = Strings.Resources.S_CANCEL,
            DefaultButton = FAContentDialogButton.Close,
        };

        return await dialog.ShowAsync(this) is FAContentDialogResult.Primary;
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 400 },
            CloseButtonText = Strings.Resources.S_BUTTON_OK,
            DefaultButton = FAContentDialogButton.Close,
        };

        await dialog.ShowAsync(this);
    }

    private void OnColumnThumbDragDelta(object? sender, VectorEventArgs e)
    {
        SortColumn? column = null;
        if (sender == NameColumnThumb)
            column = SortColumn.Name;
        else if (sender == ModifiedColumnThumb)
            column = SortColumn.Modified;
        else if (sender == TypeColumnThumb)
            column = SortColumn.Type;
        else if (sender == SizeColumnThumb)
            column = SortColumn.Size;

        if (column is { } resized)
            ViewModel?.Columns.Resize(resized, e.Vector.X);
    }

    private void OnHistoryOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout flyout || ViewModel is not { } viewModel)
            return;

        flyout.Items.Clear();
        foreach (var (name, path, isCurrent) in viewModel.HistoryEntries())
        {
            var item = new MenuItem { Header = name, FontWeight = isCurrent ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal };
            ToolTip.SetTip(item, path == MainViewModel.DrivesLocation ? null : path);
            item.Click += (_, _) => viewModel.NavigateToPath(path);
            flyout.Items.Add(item);
        }
    }

    private void OnDriveListDoubleTapped(object? sender, TappedEventArgs e) => ViewModel?.OpenDrive(DriveList.SelectedItem as DriveViewModel);

    private void OnFileListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        foreach (var item in e.RemovedItems.OfType<FileItem>())
        {
            viewModel.SelectedItems.Remove(item);
        }

        foreach (var item in e.AddedItems.OfType<FileItem>())
        {
            viewModel.SelectedItems.Add(item);
        }
    }

    private void OnFileListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        if (e.Key == Key.Enter)
        {
            viewModel.Open(FileList.SelectedItem as FileItem);
            e.Handled = true;
        }
        else
            e.Handled = TryGoUp(e, viewModel);
    }

    private void OnDriveListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel || e.Key != Key.Enter)
            return;

        viewModel.OpenDrive(DriveList.SelectedItem as DriveViewModel);
        e.Handled = true;
    }

    private static bool TryGoUp(KeyEventArgs e, MainViewModel viewModel)
    {
        if (e.Key != Key.Back || !viewModel.GoUpCommand.CanExecute(null))
            return false;

        viewModel.GoUpCommand.Execute(null);

        return true;
    }
}

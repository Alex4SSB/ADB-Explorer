using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System.Windows.Input;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// One explorer pane: a tab's drives view or file list, or one side of its split. Pressing or focusing it
/// makes its pane the focused one, which the navigation row, file actions and details pane follow.
/// </summary>
public partial class ExplorerPaneView : UserControl
{
    private ExplorerPaneViewModel? _pane;

    /// <summary>Set while the list takes another pane's items and selection.</summary>
    private bool _switchingPane;

    public ExplorerPaneView()
    {
        InitializeComponent();

        // Tunnelled: the list's own arrow keys don't reach the wrapped cards' rows
        DriveList.AddHandler(KeyDownEvent, OnDriveListKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        InitializeFileListMouse();
        InitializeRename();
        InitializeDragDrop();

        // List items mark the right-button release handled while selecting, so the menu never opens on its own
        // Tunneled, as the list and its items take Enter before a bubbling handler sees it
        FileList.AddHandler(KeyDownEvent, OnFileListKeyDown, RoutingStrategies.Tunnel);
        FileList.AddHandler(PointerPressedEvent, OnFileListPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        FileList.AddHandler(PointerReleasedEvent, OnFileListPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => FocusThisPane(), RoutingStrategies.Tunnel, handledEventsToo: true);
        InitializeMiddleClick();
        AddHandler(GotFocusEvent, (_, _) => FocusThisPane(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>The pane shown, or null while this side of the split is unused.</summary>
    public ExplorerPaneViewModel? Pane => DataContext as ExplorerPaneViewModel;

    private MainViewModel? ViewModel => Pane?.Host;

    private void FocusThisPane()
    {
        if (Pane is { } pane && !ReferenceEquals(pane.Host.Pane, pane))
            pane.Host.Tabs.FocusPane(pane);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_pane is not null)
        {
            _pane.PropertyChanged -= OnPanePropertyChangedForViews;
            _pane.RenameStarted -= OnRenameStarted;
            _pane.RenameRequested -= OnRenameRequested;
        }

        _pane = Pane;
        if (_pane is null)
            return;

        _pane.PropertyChanged += OnPanePropertyChangedForViews;
        _pane.RenameStarted += OnRenameStarted;
        _pane.RenameRequested += OnRenameRequested;
        ApplyView();
        BindListKeys(_pane);

        // The list's items change with the pane; its old selection must not leave the new pane's
        var pane = _pane;
        _switchingPane = true;
        Dispatcher.UIThread.Post(() =>
        {
            FileList.UnselectAll();
            foreach (var item in pane.SelectedItems)
            {
                FileList.SelectedItems?.Add(item);
            }

            _switchingPane = false;
        });
    }

    /// <summary>The list's shortcuts act on this pane, and stay out of text boxes and dialogs.</summary>
    private void BindListKeys(ExplorerPaneViewModel pane)
    {
        (string Gesture, ICommand Command)[] keys =
        [
            ("Delete", pane.DeleteCommand),
            ("Ctrl+C", pane.CopyCommand),
            ("Ctrl+X", pane.CutCommand),
            ("Ctrl+V", pane.PasteCommand),
            ("Ctrl+Shift+C", pane.CopyItemPathCommand),
            ("Ctrl+Shift+L", pane.CopyLinkCommand),
            ("Ctrl+L", pane.PasteLinkCommand),
            ("Shift+Enter", pane.FollowLinkCommand),
            ("Shift+F10", pane.InstallPackagesCommand),
            ("Ctrl+O", pane.SearchApkOnWebCommand),
        ];

        FileList.KeyBindings.Clear();
        foreach (var (gesture, command) in keys)
        {
            FileList.KeyBindings.Add(new KeyBinding { Gesture = KeyGesture.Parse(gesture), Command = new MainWindow.WindowKeyCommand(command) });
        }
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

    /// <summary>Keyboard focus to the list, as the debug pipe's focus command and Ctrl+F's Escape need.</summary>
    public void FocusFileList() => FileList.Focus();

    public bool IsFileListFocused => FileList.IsKeyboardFocusWithin;

    public IEnumerable<object> ListedItems => FileList.Items.Cast<object>();

    public Control ListControl => FileList;

    private void OnColumnThumbDragDelta(object? sender, Avalonia.Input.VectorEventArgs e)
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

    private void OnDriveListDoubleTapped(object? sender, TappedEventArgs e) => Pane?.OpenDrive(DriveList.SelectedItem as DriveViewModel);

    private void OnFileListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_switchingPane || Pane is not { } pane)
            return;

        foreach (var item in e.RemovedItems.OfType<FileItem>())
        {
            pane.SelectedItems.Remove(item);
        }

        foreach (var item in e.AddedItems.OfType<FileItem>())
        {
            pane.SelectedItems.Add(item);
        }
    }

    private void OnFileListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Pane is not { } pane || e.Source is TextBox || e.KeyModifiers != KeyModifiers.None)
            return;

        // Backspace goes back from the window's keys, as the Windows app's, with or without a selection
        if (e.Key == Key.Enter)
        {
            pane.Open(FileList.SelectedItem as FileItem);
            e.Handled = true;
        }
    }

    private void OnDriveListKeyDown(object? sender, KeyEventArgs e)
    {
        if (Pane is not { } pane || e.KeyModifiers != KeyModifiers.None)
            return;

        if (e.Key == Key.Enter)
        {
            if (DriveList.SelectedItem is DriveViewModel drive)
                pane.OpenDrive(drive);

            e.Handled = true;
            return;
        }

        if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
            e.Handled = MoveDriveSelection(e.Key);
    }

    /// <summary>Arrows move to the nearest card that way, as the icon view's do.</summary>
    private bool MoveDriveSelection(Key key)
    {
        var cards = DriveList.GetRealizedContainers().OfType<ListBoxItem>().ToList();
        if (cards.Count == 0)
            return false;

        if (DriveList.ContainerFromIndex(DriveList.SelectedIndex) is not ListBoxItem current)
        {
            DriveList.SelectedIndex = 0;
            cards[0].Focus();
            return true;
        }

        var from = current.Bounds.Center;
        ListBoxItem? best = null;
        var bestScore = double.MaxValue;

        foreach (var card in cards)
        {
            var d = card.Bounds.Center - from;
            var ahead = key switch
            {
                Key.Up => d.Y < -1,
                Key.Down => d.Y > 1,
                Key.Left => d.X < -1 && Math.Abs(d.Y) < 1,
                _ => d.X > 1 && Math.Abs(d.Y) < 1,
            };

            if (!ahead)
                continue;

            // Rows first for Up and Down, then the closest column
            var score = Math.Abs(d.Y) * 10000 + Math.Abs(d.X);
            if (score < bestScore)
            {
                bestScore = score;
                best = card;
            }
        }

        if (best is null)
            return true;

        DriveList.SelectedIndex = DriveList.IndexFromContainer(best);
        best.Focus();

        return true;
    }

}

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
        FileList.AddHandler(TextInputEvent, OnFileListTextInput, RoutingStrategies.Bubble);
        FileListHost.SizeChanged += (_, e) => ApplyContentLayout(e.NewSize.Width);

        // As the Windows app: a press beside the drive cards drops their selection
        DriveScroll.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (ItemUnder(e.Source) is null)
                DriveList.SelectedItem = null;
        }, RoutingStrategies.Tunnel);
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
            _pane.SelectionSet -= OnSelectionSet;
            _pane.RenameStarted -= OnRenameStarted;
            _pane.RenameRequested -= OnRenameRequested;
        }

        _pane = Pane;
        if (_pane is null)
            return;

        _pane.PropertyChanged += OnPanePropertyChangedForViews;
        _pane.SelectionSet += OnSelectionSet;
        _pane.RenameStarted += OnRenameStarted;
        _pane.RenameRequested += OnRenameRequested;
        ApplyView();
        BindListKeys(_pane);

        // The list's items change with the pane; its old selection must not leave the new pane's
        _switchingPane = true;
        Dispatcher.UIThread.Post(() => ShowSelection(scrollTo: false));
    }

    private void OnSelectionSet(bool scrollTo) => ShowSelection(scrollTo);

    /// <summary>Selects in the list what the pane has selected.</summary>
    private void ShowSelection(bool scrollTo)
    {
        _switchingPane = true;

        try
        {
            FileList.UnselectAll();
            foreach (var item in Pane?.SelectedItems.ToList() ?? [])
            {
                FileList.SelectedItems?.Add(item);
            }
        }
        finally
        {
            _switchingPane = false;
        }

        _anchorIndex = FileList.SelectedIndex;
        if (scrollTo)
            ScrollToSelection();
    }

    private void ScrollToSelection() => Dispatcher.UIThread.Post(() =>
    {
        if (FileList.SelectedItem is { } item)
            FileList.ScrollIntoView(item);
    }, DispatcherPriority.Loaded);

    /// <summary>The list's own shortcuts, which act on this pane and stay out of text boxes and dialogs; the rest are the window's.</summary>
    private void BindListKeys(ExplorerPaneViewModel pane)
    {
        (string Gesture, ICommand Command)[] keys =
        [
            ("Delete", pane.DeleteCommand),
            ("Shift+Delete", pane.DeletePermanentlyCommand),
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
        if (sender == OriginalLocationColumnThumb)
            ViewModel?.Columns.ResizeOriginalLocation(e.Vector.X);
        else if (sender == DateDeletedColumnThumb)
            ViewModel?.Columns.ResizeDateDeleted(e.Vector.X);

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
        if (e.Handled || e.Source is TextBox)
            return;

        // Backspace goes back from the window's keys, as the Windows app's, with or without a selection
        e.Handled = HandleListKey(e.Key, e.KeyModifiers);
    }

    /// <summary>As the Windows app's list keys: Enter opens the only selected item, Escape selects none, Ctrl+A all or none.</summary>
    private bool HandleListKey(Key key, KeyModifiers modifiers)
    {
        if (Pane is not { IsDrivesView: false } pane)
            return false;

        switch (key)
        {
            case Key.A when modifiers is KeyModifiers.Control:
                ChangeSelection(FileList.Selection.Count > 0 && FileList.Selection.Count == pane.Items.Count ? SelectionChange.None : SelectionChange.All);
                return true;

            case Key.Escape when modifiers is KeyModifiers.None && pane.Items.Count > 0:
                if (!_bandActive)
                    FileList.UnselectAll();

                return true;

            case Key.Enter when modifiers is KeyModifiers.None && FileList.Selection.Count > 0:
                if (FileList.Selection.Count == 1)
                    pane.Open(FileList.SelectedItem as FileItem);

                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// A key pressed while nothing that uses it has focus, e.g. right after a folder opened or a toolbar button was
    /// clicked: the Windows app's list takes it anyway.
    /// </summary>
    internal bool HandleUnfocusedKey(Key key, KeyModifiers modifiers)
    {
        if (Pane is not { } pane)
            return false;

        if (key is Key.Delete && modifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            var command = modifiers is KeyModifiers.Shift ? pane.DeletePermanentlyCommand : pane.DeleteCommand;
            if (command.CanExecute(null))
                command.Execute(null);

            return true;
        }

        if (HandleListKey(key, modifiers))
            return true;

        if (key is Key.F2 && modifiers is KeyModifiers.None && pane.RenameCommand.CanExecute(null))
        {
            pane.RenameCommand.Execute(null);
            return true;
        }

        if (modifiers is not KeyModifiers.None || key is not (Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.Enter))
            return false;

        if (pane.IsDrivesView)
            return HandleDriveKey(key);

        if (key is Key.Enter || pane.Items.Count == 0)
            return false;

        if (key is Key.End)
            SelectOnly(pane.Items.Count - 1);
        else if (key is Key.Home || FileList.SelectedIndex < 0)
            SelectOnly(0);

        FileList.ScrollIntoView(FileList.SelectedIndex);
        FocusList();

        return true;
    }

    /// <summary>Typing the start of a name selects the next item it fits.</summary>
    private void OnFileListTextInput(object? sender, TextInputEventArgs e)
    {
        if (!e.Handled && e.Source is not TextBox)
            e.Handled = SelectByText(e.Text);
    }

    internal bool SelectByText(string? text)
    {
        if (Pane is not { IsDrivesView: false } pane)
            return false;

        var index = Helpers.TypeToSelect.Find([.. pane.Items.Select(item => item.DisplayName)], text, FileList.Selection.Count, FileList.SelectedIndex);
        if (index < 0)
            return false;

        SelectOnly(index);
        FileList.ScrollIntoView(index);
        Dispatcher.UIThread.Post(FocusList, DispatcherPriority.Loaded);

        return true;
    }

    private void OnDriveListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers is KeyModifiers.None)
            e.Handled = HandleDriveKey(e.Key);
    }

    private bool HandleDriveKey(Key key)
    {
        if (key is Key.Enter)
        {
            Pane?.OpenDrive(DriveList.SelectedItem as DriveViewModel);
            return true;
        }

        // Escape keeps the selection, as in the Windows app
        if (key is Key.Escape)
            return true;

        return key is Key.Up or Key.Down or Key.Left or Key.Right && MoveDriveSelection(key);
    }

    /// <summary>Arrows move to the nearest card that way, as the icon view's do.</summary>
    private bool MoveDriveSelection(Key key)
    {
        var cards = DriveList.GetRealizedContainers().OfType<ListBoxItem>().ToList();
        if (cards.Count == 0)
            return false;

        if (DriveList.ContainerFromIndex(DriveList.SelectedIndex) is not ListBoxItem current)
        {
            // The first card, or the last going backwards
            DriveList.SelectedIndex = key is Key.Left or Key.Up ? DriveList.ItemCount - 1 : 0;
            DriveList.ContainerFromIndex(DriveList.SelectedIndex)?.Focus();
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

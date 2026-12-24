using System.Collections.Specialized;
using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// The explorer's location box, as in the Windows app: breadcrumbs with subfolder dropdowns, middle crumbs
/// folded into an overflow button when space runs out, and the path as text while editing.
/// </summary>
public partial class NavigationBox : UserControl
{
    private const double MenuIconSize = 16;

    private MenuFlyout SavedMenu => (MenuFlyout)SavedButton.Flyout!;

    private MainViewModel? _viewModel;
    private LogicalDeviceViewModel? _trackedDevice;
    private bool _rebuildQueued;
    private bool _mountsLoading;

    public NavigationBox()
    {
        InitializeComponent();
        CrumbHost.SizeChanged += (_, _) => ApplyOverflow();
        _crumbMenu = CreateCrumbMenu();

        // Opened by hand at the pointer, as the list's menu: the crumbs are buttons that take the release
        CrumbHost.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton is not MouseButton.Right)
                return;

            e.Handled = true;
            _crumbMenuOpening?.Invoke();
            _crumbMenu.ShowAt(CrumbHost, showAtPointer: true);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        CoreData.Settings.SavedLocations.CollectionChanged += (_, _) => UpdateSavedLocations();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            OnPaneChanged(_viewModel.Pane, null);
            _viewModel.PaneChanged -= OnPaneChanged;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as MainViewModel;

        if (_viewModel is not null)
        {
            OnPaneChanged(null, _viewModel.Pane);
            _viewModel.PaneChanged += OnPaneChanged;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        QueueRebuild();
    }

    /// <summary>The box shows the focused pane's location.</summary>
    private void OnPaneChanged(ExplorerPaneViewModel? old, ExplorerPaneViewModel? current)
    {
        if (old is not null)
        {
            old.Crumbs.CollectionChanged -= OnCrumbsChanged;
            old.Items.CollectionChanged -= OnCrumbsChanged;
        }

        if (current is not null)
        {
            current.Crumbs.CollectionChanged += OnCrumbsChanged;
            current.Items.CollectionChanged += OnCrumbsChanged;
        }

        QueueRebuild();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.SelectedDevice))
            QueueRebuild();
    }

    /// <summary>Mounts and the root shell change a drive's restrictions; the name changes the first crumb.</summary>
    private void TrackDevice(LogicalDeviceViewModel? device)
    {
        if (ReferenceEquals(device, _trackedDevice))
            return;

        if (_trackedDevice is not null)
            _trackedDevice.PropertyChanged -= OnTrackedDevicePropertyChanged;

        _trackedDevice = device;

        if (_trackedDevice is not null)
            _trackedDevice.PropertyChanged += OnTrackedDevicePropertyChanged;
    }

    /// <summary>Like the Windows box, loads the device's mount table when it's missing, once at a time.</summary>
    private void LoadMountsIfNeeded()
    {
        if (_mountsLoading || _trackedDevice is not { } device || !DriveMounts.NeedsMountInfo(device))
            return;

        _mountsLoading = true;
        _ = Task.Run(() =>
        {
            try
            {
                DriveMounts.Apply(device, CancellationToken.None, UpdateRestrictions);
            }
            finally
            {
                Dispatcher.UIThread.Post(() => _mountsLoading = false);
            }
        });
    }

    private void OnTrackedDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LogicalDeviceViewModel.Mounts) or nameof(LogicalDeviceViewModel.HasRootShell))
            Dispatcher.UIThread.Post(UpdateRestrictions);
    }

    // The listing decides whether the last crumb has a chevron, so its changes rebuild too
    private void OnCrumbsChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRebuild();

    /// <summary>Crumbs and listings change in bursts; one rebuild after the burst is enough.</summary>
    private void QueueRebuild()
    {
        if (_rebuildQueued)
            return;

        _rebuildQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _rebuildQueued = false;
            Rebuild();
        }, DispatcherPriority.Background);
    }

    private void Rebuild()
    {
        CrumbPanel.Children.Clear();
        TrackDevice(_viewModel?.SelectedDevice);
        LoadMountsIfNeeded();
        UpdateRestrictions();
        UpdateSavedLocations();

        if (_viewModel is not { } viewModel)
            return;

        var crumbs = viewModel.Pane.Crumbs.ToList();
        for (var i = 0; i < crumbs.Count; i++)
        {
            CrumbPanel.Children.Add(CreateCrumb(viewModel, crumbs, i));
        }

        Dispatcher.UIThread.Post(ApplyOverflow, DispatcherPriority.Loaded);
    }

    private StackPanel CreateCrumb(MainViewModel viewModel, List<Crumb> crumbs, int index)
    {
        var crumb = crumbs[index];
        var isLast = index == crumbs.Count - 1;
        var hasDropDown = HasDropDown(viewModel, crumb, isLast);

        var button = new Button { Content = CrumbContent(viewModel, crumb, index) };
        button.Classes.Add("crumb");
        button.Classes.Set("joined", hasDropDown);
        if (!crumb.IsPage)
            button.Click += (_, _) => viewModel.Pane.NavigateToPath(crumb.Path);

        // The device's crumb warns while root is on, as in the Windows app
        if (index == 0 && !crumb.IsPage && viewModel.SelectedDevice?.Root is RootStatus.Enabled)
        {
            button.Classes.Add("caution");
            ToolTip.SetTip(button, Strings.Resources.S_ROOT_ENABLED);
        }

        // Background so the margins around the split button keep the crumb hovered
        var panel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Background = Brushes.Transparent };
        panel.Classes.Add("crumbPanel");
        panel.Children.Add(button);

        if (hasDropDown)
        {
            var nextPath = isLast ? null : crumbs[index + 1].Path;
            panel.Children.Add(CreateChevron(viewModel, crumb, isLast, nextPath, panel));
        }

        return panel;
    }

    private static object CrumbContent(MainViewModel viewModel, Crumb crumb, int index)
    {
        // A TextBlock, not the bare string: a string becomes access text, which hides a name's first underscore
        if (index != 0 || crumb.IsPage || viewModel.SelectedDevice?.Root is not RootStatus.Enabled)
            return new TextBlock { Text = crumb.Name, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };

        var content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new AppIconView { Icon = AppIcon.Admin, Size = 14 });
        content.Children.Add(new TextBlock { Text = crumb.Name, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });

        return content;
    }

    /// <summary>The drives view and folders have something under them; the current folder only when its listing shows a folder.</summary>
    private static bool HasDropDown(MainViewModel viewModel, Crumb crumb, bool isLast)
    {
        if (crumb.IsPage)
            return false;

        if (crumb.Path == MainViewModel.DrivesLocation)
            return true;

        return !isLast || viewModel.Pane.Items.Any(item => item.IsDirectory);
    }

    private Button CreateChevron(MainViewModel viewModel, Crumb crumb, bool isLast, string? nextPath, StackPanel panel)
    {
        var icon = new AppIconView { Icon = AppIcon.ChevronRight, Size = 12 };
        icon.Classes.Add("chevron");
        var chevron = new Button { Content = icon };
        chevron.Classes.Add("chevron");

        var flyout = CreateDropDown();
        flyout.Opened += (_, _) =>
        {
            icon.Classes.Add("open");
            chevron.Classes.Add("open");
            panel.Classes.Add("open");
        };
        flyout.Closed += (_, _) =>
        {
            icon.Classes.Remove("open");
            chevron.Classes.Remove("open");
            panel.Classes.Remove("open");
            _closedDropDown = (flyout, DateTime.UtcNow);
        };

        // Filled before it opens: a menu with no items yet doesn't open at all
        chevron.Click += async (_, _) =>
        {
            // A click on an open dropdown's chevron closes it, as in the Windows app, also when the press already did
            if (flyout.IsOpen)
            {
                flyout.Hide();
                return;
            }

            if (ReferenceEquals(_closedDropDown.Flyout, flyout) && DateTime.UtcNow - _closedDropDown.At < ReopenGuard)
                return;

            CloseDropDowns();

            var entries = await LoadDropDownEntries(viewModel, crumb, isLast);
            flyout.Items.Clear();
            foreach (var entry in entries)
            {
                flyout.Items.Add(CreateMenuItem(viewModel, entry, nextPath));
            }

            if (flyout.Items.Count > 0 && chevron.IsAttachedToVisualTree())
                flyout.ShowAt(chevron);
        };

        return chevron;
    }

    private sealed record DropDownEntry(string Name, string Path, Control? Icon);

    /// <summary>The dropdown last closed, and when: a click on its chevron right after only closed it.</summary>
    private (MenuFlyout? Flyout, DateTime At) _closedDropDown;

    private readonly List<MenuFlyout> _openDropDowns = [];

    /// <summary>Only one dropdown is open at a time: opening one closes the others.</summary>
    private void CloseDropDowns()
    {
        foreach (var open in _openDropDowns.ToList())
        {
            open.Hide();
        }
    }

    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// A crumb dropdown, as the Windows app's: as tall as 480 at most, scrolling past it, and leaving the box's
    /// chevrons clickable while open, so another one opens straight away.
    /// </summary>
    private MenuFlyout CreateDropDown()
    {
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft, OverlayInputPassThroughElement = this };
        flyout.FlyoutPresenterClasses.Add("dropDown");
        flyout.Opened += (_, _) =>
        {
            CloseDropDowns();
            _openDropDowns.Add(flyout);
        };
        flyout.Closed += (_, _) => _openDropDowns.Remove(flyout);

        return flyout;
    }

    private static async Task<List<DropDownEntry>> LoadDropDownEntries(MainViewModel viewModel, Crumb crumb, bool isLast)
    {
        if (viewModel.SelectedDevice is not { } device)
            return [];

        if (crumb.Path == MainViewModel.DrivesLocation)
        {
            return [.. NavigationTreeViewModel.VisibleDrives(device)
                .OrderBy(drive => drive.Type)
                .Select(drive => new DropDownEntry(drive.DisplayName, drive.Path, DriveVisuals.CreateIcon(drive.Type, drive.IsTrashEmpty, MenuIconSize)))];
        }

        List<DropDownEntry> folders;
        if (isLast)
        {
            folders = [.. viewModel.Pane.Items
                .Where(item => item.IsDirectory)
                .Select(item => new DropDownEntry(item.Name, item.FullPath, FolderIcon(item.Name, item.FullPath, device)))];
        }
        else if (viewModel.Tree.LoadedSubfolders(device.ID, crumb.Path) is { } nodes)
        {
            // The tree already listed this folder; listing it again can take seconds
            folders = [.. nodes.Select(node => new DropDownEntry(node.DisplayName, node.Path, TreeIcons.For(node)))];
        }
        else
        {
            try
            {
                var listed = await Task.Run(() => NavigationTreeViewModel.ListTreeSubfolders(device.ID, crumb.Path, CancellationToken.None));
                folders = [.. listed.Select(folder =>
                {
                    var path = NavigationTreeViewModel.TreeItemPath(folder, device.ID);

                    return new DropDownEntry(folder.FullName, path, FolderIcon(folder.FullName, path, device));
                })];
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return [];
            }
        }

        return [.. folders.OrderBy(folder => folder.Name, Comparer<string>.Create(FileNameSort.Compare))];
    }

    private static Control? FolderIcon(string name, string path, LogicalDeviceViewModel device)
        => DriveVisuals.CreateThemeImage(MenuIconSize, 48, TreeIcons.FolderIconNames(name, path, device));

    /// <summary>The entry on the way to the current location is bold, as in the Windows app.</summary>
    private static MenuItem CreateMenuItem(MainViewModel viewModel, DropDownEntry entry, string? nextPath)
    {
        // A TextBlock keeps underscores in folder names, which a string header takes as an access key
        var item = new MenuItem { Header = new TextBlock { Text = entry.Name }, Icon = entry.Icon };
        if (nextPath is not null && PathsEqual(entry.Path, nextPath))
            item.FontWeight = FontWeight.SemiBold;

        item.Click += (_, _) => viewModel.Pane.NavigateToPath(entry.Path);

        return item;
    }

    private static bool PathsEqual(string a, string b) => a.TrimEnd('/') == b.TrimEnd('/');

    /// <summary>
    /// Folds the crumbs after the first into an overflow button, from the left, until the rest fit;
    /// the first crumb and the current folder always show, as in the Windows app.
    /// </summary>
    private void ApplyOverflow()
    {
        if (_viewModel is not { } viewModel)
            return;

        // Drop a previous overflow button and show every crumb to measure them
        if (CrumbPanel.Children.FirstOrDefault(c => c is Button { Classes: var classes } && classes.Contains("excess")) is { } oldExcess)
            CrumbPanel.Children.Remove(oldExcess);

        var crumbControls = CrumbPanel.Children.ToList();
        foreach (var control in crumbControls)
        {
            control.IsVisible = true;
        }

        // Crumbs that changed since the row was built (another tab's) wait for the queued rebuild, which applies this again
        var crumbs = viewModel.Pane.Crumbs.ToList();
        if (crumbControls.Count < 2 || crumbs.Count != crumbControls.Count)
            return;

        var available = CrumbHost.Bounds.Width - CrumbPanel.Margin.Left - CrumbPanel.Margin.Right;
        var widths = crumbControls.Select(control =>
        {
            control.Measure(Size.Infinity);

            return control.DesiredSize.Width;
        }).ToList();

        if (widths.Sum() <= available)
            return;

        var excess = new Button { Content = new AppIconView { Icon = AppIcon.More, Size = 16 } };
        excess.Classes.Add("excess");

        // Measured once in the tree, so its style (flat, like the crumbs) is applied first
        CrumbPanel.Children.Insert(1, excess);
        excess.Measure(Size.Infinity);
        var excessWidth = excess.DesiredSize.Width;

        // Hide from index 1 until the first crumb, the overflow button and the rest fit
        var lastHidden = 0;
        for (var i = 1; i < crumbControls.Count - 1; i++)
        {
            if (widths[0] + excessWidth + widths.Skip(i).Sum() <= available)
                break;

            lastHidden = i;
        }

        if (widths[0] + excessWidth + widths.Skip(lastHidden + 1).Sum() > available)
            lastHidden = crumbControls.Count - 2;

        var flyout = CreateDropDown();
        for (var i = 1; i <= lastHidden; i++)
        {
            crumbControls[i].IsVisible = false;

            var crumb = crumbs[i];
            flyout.Items.Add(CreateMenuItem(viewModel, new(crumb.Name, crumb.Path, null), null));
        }

        excess.Flyout = flyout;
    }

    /// <summary>Shows the current drive's restrictions with their explanation, as the Windows app's box does.</summary>
    private void UpdateRestrictions()
    {
        var restrictions = DriveRestrictions.None;
        if (_viewModel is { Pane.IsDrivesView: false, Pane.IsSearchMode: false, IsExplorerPage: true, SelectedDevice: { } device } viewModel)
            restrictions = DrivePaths.GetRestrictions(viewModel.Pane.CurrentPath, device);

        RestrictionsButton.IsVisible = restrictions.HasAny;
        RestrictionsIcon.Icon = restrictions.Icon;

        var tooltip = restrictions.GetTooltipText();
        if (_viewModel is { Pane: { IsDrivesView: false, IsSearchMode: false } pane, IsExplorerPage: true, SelectedDevice: { } owner }
            && ArchivePath.TryParse(pane.CurrentPath, out var archive, out _, owner.ID))
        {
            RestrictionsButton.IsVisible = true;
            RestrictionsIcon.Icon = AppIcon.FolderZip;
            tooltip = ArchiveDetails.ModificationTooltip(PathHelper.GetFullName(archive), owner.ID);
        }

        ToolTip.SetTip(RestrictionsButton, string.IsNullOrEmpty(tooltip) ? null : new TextBlock { Text = tooltip, MaxWidth = 300, TextWrapping = TextWrapping.Wrap });
    }

    /// <summary>
    /// The star menu: the device's saved folders, each with a remove button, and "add current location"
    /// while the current folder isn't saved; the star fills in the accent color while it is.
    /// </summary>
    private void UpdateSavedLocations()
    {
        SavedMenu.Items.Clear();
        // Search results have no star, as in the Windows app
        if (_viewModel is not { SelectedDevice: { } device, Pane.IsSearchMode: false } viewModel)
        {
            SavedButton.IsVisible = false;
            return;
        }

        var deviceKey = device.SavedLocationsKey;
        var saved = CoreData.Settings.SavedLocations.Where(entry => entry.DeviceId == deviceKey).ToList();
        var isFolder = viewModel is { Pane.IsDrivesView: false, IsExplorerPage: true };
        var isCurrentSaved = isFolder && saved.Any(entry => PathsEqual(entry.Path, viewModel.Pane.CurrentPath));

        if (isFolder && !isCurrentSaved)
        {
            var add = new MenuItem
            {
                Header = Strings.Resources.S_ADD_CURRENT_LOC,
                Icon = new AppIconView { Icon = AppIcon.Add, Size = MenuIconSize },
            };
            add.Click += (_, _) => CoreData.Settings.SavedLocations.Add(new(deviceKey, viewModel.Pane.CurrentPath));
            SavedMenu.Items.Add(add);
        }

        foreach (var entry in saved)
        {
            SavedMenu.Items.Add(CreateSavedItem(viewModel, new SavedLocation(entry.Path, deviceKey)));
        }

        SavedButton.IsVisible = SavedMenu.Items.Count > 0;
        SavedIcon.Icon = isCurrentSaved ? AppIcon.StarFilled : AppIcon.Star;
        if (isCurrentSaved)
            SavedIcon.Bind(AppIconView.ForegroundProperty, SavedIcon.GetResourceObservable("AccentFillColorDefaultBrush"));
        else
            SavedIcon.ClearValue(AppIconView.ForegroundProperty);
    }

    private MenuItem CreateSavedItem(MainViewModel viewModel, SavedLocation location)
    {
        var remove = new Button
        {
            Content = new AppIconView { Icon = AppIcon.Dismiss, Size = 12 },
            Padding = new Thickness(6),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
        };
        ToolTip.SetTip(remove, Strings.Resources.S_REMOVE);
        remove.Click += (_, e) =>
        {
            e.Handled = true;
            location.DeleteAction.Command.Execute(null);
        };

        var row = new Grid { ColumnDefinitions = new("*,Auto"), Width = 240 };
        row.Children.Add(new TextBlock
        {
            Text = location.Path,
            FlowDirection = FlowDirection.LeftToRight,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        });
        Grid.SetColumn(remove, 1);
        row.Children.Add(remove);

        var item = new MenuItem { Header = row };
        item.Click += (_, _) => viewModel.Pane.NavigateToPath(location.Path);

        return item;
    }

    /// <summary>As the Windows app's path menu on the crumbs: edit, copy, refresh.</summary>
    private readonly MenuFlyout _crumbMenu;

    private Action? _crumbMenuOpening;

    private MenuFlyout CreateCrumbMenu()
    {
        var edit = new MenuItem { Header = Strings.Resources.S_MENU_EDIT, Icon = new AppIconView { Icon = AppIcon.Edit, Size = 16 } };
        edit.Click += (_, _) => BeginPathEdit();

        var copy = new MenuItem { Header = Strings.Resources.S_MENU_COPY, Icon = new AppIconView { Icon = AppIcon.Copy, Size = 16 } };
        copy.Click += async (_, _) =>
        {
            if (_viewModel is { Pane.IsDrivesView: false } viewModel && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(viewModel.Pane.CurrentPath);
        };

        var refresh = new MenuItem { Header = Strings.Resources.S_MENU_REFRESH, Icon = new AppIconView { Icon = AppIcon.Refresh, Size = 16 } };
        refresh.Click += (_, _) =>
        {
            if (_viewModel?.Pane.RefreshCommand is { } command && command.CanExecute(null))
                command.Execute(null);
        };

        var menu = new MenuFlyout { Items = { edit, copy, new Separator(), refresh } };
        _crumbMenuOpening = () =>
        {
            var explorer = _viewModel is { SelectedDevice: not null, IsExplorerPage: true };
            edit.IsEnabled = explorer;
            copy.IsEnabled = explorer && _viewModel?.Pane.IsDrivesView is false;
            refresh.IsEnabled = explorer;
        };

        return menu;
    }

    private void OnCrumbHostPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        e.Handled = BeginPathEdit();
    }

    /// <summary>F6, as the Windows app's: edits the path.</summary>
    internal bool FocusPath() => BeginPathEdit();

    /// <summary>Alt+F6, as the Windows app's: copies the current path.</summary>
    internal async void CopyPath()
    {
        if (_viewModel is { Pane.IsDrivesView: false, IsExplorerPage: true } viewModel && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(viewModel.Pane.CurrentPath);
    }

    private bool BeginPathEdit()
    {
        if (_viewModel is not { SelectedDevice: not null } viewModel)
            return false;

        // A page has no path to edit, as in the Windows app
        PathBox.Text = viewModel is { Pane.IsDrivesView: false, IsExplorerPage: true } ? viewModel.Pane.CurrentPath : "";
        PathBox.IsVisible = true;
        CrumbRow.IsVisible = false;
        PathBox.Focus();
        PathBox.SelectAll();

        return true;
    }

    private void OnPathBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || (e.Key == Key.Enter && string.IsNullOrEmpty(PathBox.Text)))
        {
            e.Handled = true;
            EndPathEdit();
        }
        else if (e.Key == Key.F6)
        {
            // F6 again leaves the box, as it entered it
            e.Handled = true;
            EndPathEdit();
            TopLevel.GetTopLevel(this)?.Focus();
        }
        else if (e.Key == Key.Enter && _viewModel is { } viewModel)
        {
            var path = PathBox.Text ?? "";

            // Any of the recycle folder's spellings opens the recycle bin
            if (AdbExplorerConst.POSSIBLE_RECYCLE_PATHS.Any(p => path.StartsWith(p, StringComparison.Ordinal)))
                path = AdbExplorerConst.RECYCLE_PATH;

            e.Handled = true;
            EndPathEdit();
            viewModel.ShowExplorer();
            viewModel.Pane.NavigateToPath(path);
        }
    }

    private void OnPathBoxLostFocus(object? sender, RoutedEventArgs e) => EndPathEdit();

    /// <summary>A press anywhere but in the open path box leaves it, as in the Windows app.</summary>
    internal void EndEditOnPressOutside(Visual pressed)
    {
        if (PathBox.IsVisible && !MainWindow.IsWithin(PathBox, pressed))
            EndPathEdit();
    }

    private void EndPathEdit()
    {
        PathBox.IsVisible = false;
        CrumbRow.IsVisible = true;
    }
}

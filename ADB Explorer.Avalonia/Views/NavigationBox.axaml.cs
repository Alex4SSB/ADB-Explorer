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
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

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
        CoreData.Settings.SavedLocations.CollectionChanged += (_, _) => UpdateSavedLocations();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.Crumbs.CollectionChanged -= OnCrumbsChanged;
            _viewModel.Items.CollectionChanged -= OnCrumbsChanged;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as MainViewModel;

        if (_viewModel is not null)
        {
            _viewModel.Crumbs.CollectionChanged += OnCrumbsChanged;
            _viewModel.Items.CollectionChanged += OnCrumbsChanged;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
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

        var crumbs = viewModel.Crumbs.ToList();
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
            button.Click += (_, _) => viewModel.NavigateToPath(crumb.Path);

        // The device's crumb warns while root is on, as in the Windows app
        if (index == 0 && !crumb.IsPage && viewModel.SelectedDevice?.Root is RootStatus.Enabled)
        {
            button.Classes.Add("caution");
            ToolTip.SetTip(button, Strings.Resources.S_ROOT_ENABLED);
        }

        var panel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
        panel.Children.Add(button);

        if (hasDropDown)
        {
            var nextPath = isLast ? null : crumbs[index + 1].Path;
            panel.Children.Add(CreateChevron(viewModel, crumb, isLast, nextPath));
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

        return !isLast || viewModel.Items.Any(item => item.IsFolderLike);
    }

    private Button CreateChevron(MainViewModel viewModel, Crumb crumb, bool isLast, string? nextPath)
    {
        var icon = new AppIconView { Icon = AppIcon.ChevronRight, Size = 12, RenderTransformOrigin = RelativePoint.Center };
        var chevron = new Button { Content = icon };
        chevron.Classes.Add("chevron");

        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.Opened += (_, _) => icon.RenderTransform = new RotateTransform(90);
        flyout.Closed += (_, _) => icon.RenderTransform = null;
        chevron.Flyout = flyout;

        chevron.Click += async (_, _) =>
        {
            var entries = await LoadDropDownEntries(viewModel, crumb, isLast);
            flyout.Items.Clear();
            foreach (var entry in entries)
            {
                flyout.Items.Add(CreateMenuItem(viewModel, entry, nextPath));
            }
        };

        return chevron;
    }

    private sealed record DropDownEntry(string Name, string Path, Control? Icon);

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
            folders = [.. viewModel.Items
                .Where(item => item.IsFolderLike)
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

        item.Click += (_, _) => viewModel.NavigateToPath(entry.Path);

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

        if (crumbControls.Count < 2)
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

        var crumbs = viewModel.Crumbs.ToList();
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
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
        if (_viewModel is { IsDrivesView: false, IsExplorerPage: true, SelectedDevice: { } device } viewModel)
            restrictions = DrivePaths.GetRestrictions(viewModel.CurrentPath, device);

        RestrictionsButton.IsVisible = restrictions.HasAny;
        RestrictionsIcon.Icon = restrictions.Icon;

        var tooltip = restrictions.GetTooltipText();
        ToolTip.SetTip(RestrictionsButton, string.IsNullOrEmpty(tooltip) ? null : new TextBlock { Text = tooltip, MaxWidth = 300, TextWrapping = TextWrapping.Wrap });
    }

    /// <summary>
    /// The star menu: the device's saved folders, each with a remove button, and "add current location"
    /// while the current folder isn't saved; the star fills in the accent color while it is.
    /// </summary>
    private void UpdateSavedLocations()
    {
        SavedMenu.Items.Clear();
        if (_viewModel is not { SelectedDevice: { } device } viewModel)
        {
            SavedButton.IsVisible = false;
            return;
        }

        var deviceKey = device.SavedLocationsKey;
        var saved = CoreData.Settings.SavedLocations.Where(entry => entry.DeviceId == deviceKey).ToList();
        var isFolder = viewModel is { IsDrivesView: false, IsExplorerPage: true };
        var isCurrentSaved = isFolder && saved.Any(entry => PathsEqual(entry.Path, viewModel.CurrentPath));

        if (isFolder && !isCurrentSaved)
        {
            var add = new MenuItem
            {
                Header = Strings.Resources.S_ADD_CURRENT_LOC,
                Icon = new AppIconView { Icon = AppIcon.Add, Size = MenuIconSize },
            };
            add.Click += (_, _) => CoreData.Settings.SavedLocations.Add(new(deviceKey, viewModel.CurrentPath));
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
        item.Click += (_, _) => viewModel.NavigateToPath(location.Path);

        return item;
    }

    private void OnCrumbHostPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel is not { SelectedDevice: not null } viewModel || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        // A page has no path to edit, as in the Windows app
        PathBox.Text = viewModel is { IsDrivesView: false, IsExplorerPage: true } ? viewModel.CurrentPath : "";
        PathBox.IsVisible = true;
        CrumbRow.IsVisible = false;
        PathBox.Focus();
        PathBox.SelectAll();
        e.Handled = true;
    }

    private void OnPathBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || (e.Key == Key.Enter && string.IsNullOrEmpty(PathBox.Text)))
        {
            e.Handled = true;
            EndPathEdit();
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
            viewModel.NavigateToPath(path);
        }
    }

    private void OnPathBoxLostFocus(object? sender, RoutedEventArgs e) => EndPathEdit();

    private void EndPathEdit()
    {
        PathBox.IsVisible = false;
        CrumbRow.IsVisible = true;
    }
}

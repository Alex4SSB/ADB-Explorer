using System.ComponentModel;
using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Layout;
using R = ADB_Explorer.Strings.Resources;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The explorer's file actions, as the Windows app's main toolbar (MainToolBar) with its sort, view and search menus.</summary>
public partial class FileActionsBar : UserControl
{
    private MainViewModel? _vm;
    private ExplorerPaneViewModel? _pane;

    /// <summary>The items' width with their labels, kept while the labels are hidden.</summary>
    private double _labeledWidth;

    public FileActionsBar()
    {
        InitializeComponent();
        AddGesturesToTips();
        ToolTip.AddToolTipOpeningHandler(DeleteButton, (_, _) => ToolTip.SetTip(DeleteButton, DeleteTip()));
        ToolTip.AddToolTipOpeningHandler(RestoreButton, (_, _) => ToolTip.SetTip(RestoreButton, _pane?.Actions.RestoreDescription.Value ?? R.S_RESTORE_ACTION));
        ToolTip.AddToolTipOpeningHandler(PasteButton, (_, _) => ToolTip.SetTip(PasteButton, $"{_pane?.Actions.PasteDescription.Value ?? R.S_STRING_PASTE} ({Gestures[R.S_STRING_PASTE]})"));
        ToolTip.AddToolTipOpeningHandler(PullButton, (_, _) => ToolTip.SetTip(PullButton, TransferTip(pull: true)));
        ToolTip.AddToolTipOpeningHandler(PushButton, (_, _) => ToolTip.SetTip(PushButton, TransferTip(pull: false)));
        ClipToBounds = true;
    }

    /// <summary>As the Windows app's LabelCompactingPanel: the labels go when the items don't fit with them.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var desired = base.MeasureOverride(availableSize.WithWidth(double.PositiveInfinity));
        var labels = ToolbarItems.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("toolLabel")).ToList();
        var shown = labels.Any(l => l.IsVisible);

        if (shown && desired.Width > availableSize.Width)
        {
            _labeledWidth = desired.Width;
            labels.ForEach(l => l.IsVisible = false);
        }
        else if (!shown && availableSize.Width >= _labeledWidth)
        {
            labels.ForEach(l => l.IsVisible = true);
        }

        return base.MeasureOverride(availableSize);
    }

    private MenuFlyout SortMenu => (MenuFlyout)SortButton.Flyout!;

    private MenuFlyout ViewMenu => (MenuFlyout)ViewButton.Flyout!;

    private MenuFlyout SearchMenu => (MenuFlyout)SearchButton.Flyout!;

    private static readonly (string Name, ThumbnailSize Size)[] ViewSizes =
    [
        (R.S_THUMBSIZE_XL, ThumbnailSize.ExtraLarge),
        (R.S_THUMBSIZE_LARGE, ThumbnailSize.Large),
        (R.S_THUMBSIZE_MEDIUM, ThumbnailSize.Medium),
        (R.S_THUMBSIZE_DETAILS, ThumbnailSize.Disabled),
        (R.S_THUMBSIZE_TILES, ThumbnailSize.Tiles),
        (R.S_THUMBSIZE_CONTENT, ThumbnailSize.Content),
    ];

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_vm is not null)
            _vm.PropertyChanged -= OnViewModelChanged;

        _vm = DataContext as MainViewModel;
        if (_vm is not null)
            _vm.PropertyChanged += OnViewModelChanged;

        WatchPane();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Pane))
            WatchPane();
    }

    private void WatchPane()
    {
        if (_pane is not null)
            _pane.PropertyChanged -= OnPaneChanged;

        _pane = _vm?.Pane;
        if (_pane is not null)
            _pane.PropertyChanged += OnPaneChanged;

        UpdateHeaders();

        // A flyout with no items doesn't open, so each has its items before its first opening
        Fill();
    }

    private void OnPaneChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExplorerPaneViewModel.ThumbsSize) or nameof(ExplorerPaneViewModel.SortDescending))
            UpdateHeaders();
    }

    private void UpdateHeaders()
    {
        if (_pane is null)
            return;

        SortIcon.Content = ExplorerIcons.SortDirection(_pane.SortDescending);
        ViewIcon.Content = ExplorerIcons.ThumbSize(_pane.ThumbsSize, 18);
    }

    private void Fill()
    {
        if (_vm is null)
            return;

        FillSort(_vm.Pane);
        FillView(_vm);
        FillSearch(_vm.Pane);
    }

    private void OnSortOpening(object? sender, EventArgs e)
    {
        if (_vm is not null)
            FillSort(_vm.Pane);
    }

    private void OnViewOpening(object? sender, EventArgs e)
    {
        if (_vm is not null)
            FillView(_vm);
    }

    /// <summary>The archive submenus list only the tar formats the device's tar can write, as in the Windows app.</summary>
    private void OnArchiveMenusOpening(object? sender, EventArgs e)
    {
        if (_vm?.Pane is not { } pane)
            return;

        FillFormats(NewArchiveMenu, pane, withSelection: false);
        FillFormats(CompressToMenu, pane, withSelection: true);
        NewArchiveMenu.IsEnabled &= pane.CanCompress;
        CompressToMenu.IsEnabled &= pane.Actions.IsCompressToContextEnabled;
    }

    private static void FillFormats(MenuItem menu, ExplorerPaneViewModel pane, bool withSelection)
    {
        menu.Items.Clear();
        foreach (var extension in ExplorerPaneViewModel.TarExtensions.Where(pane.CanCreateArchive))
        {
            var item = new MenuItem { Header = extension[1..] };
            item.Click += (_, _) => pane.BeginCompress(extension, withSelection);
            menu.Items.Add(item);
        }

        menu.IsEnabled = menu.Items.Count > 0;
    }

    private void OnSearchOpening(object? sender, EventArgs e)
    {
        if (_vm is not null)
            FillSearch(_vm.Pane);
    }

    /// <summary>As the Windows app's SortingSelector: the columns, then the direction.</summary>
    private void FillSort(ExplorerPaneViewModel pane)
    {
        SortMenu.Items.Clear();

        foreach (var (name, column) in pane.SortChoices)
        {
            SortMenu.Items.Add(Choice(Header(null, name), pane.SortColumn == column, () => pane.SortByColumn(column, pane.SortDescending)));
        }

        SortMenu.Items.Add(new Separator());
        SortMenu.Items.Add(Choice(Header(null, R.S_SORT_ASCENDING), !pane.SortDescending, () => pane.SortByColumn(pane.SortColumn, false)));
        SortMenu.Items.Add(Choice(Header(null, R.S_SORT_DESCENDING), pane.SortDescending, () => pane.SortByColumn(pane.SortColumn, true)));
    }

    /// <summary>As the Windows app's ThumbsSizeSelector: the sizes, the side pane's mode, and what the list shows.</summary>
    private void FillView(MainViewModel vm)
    {
        var pane = vm.Pane;
        ViewMenu.Items.Clear();

        foreach (var (name, size) in ViewSizes)
        {
            var item = Choice(Header(ExplorerIcons.ThumbSize(size), name), pane.ThumbsSize == size, () => pane.SetViewSizeCommand.Execute(size));

            // Tiles is listed but can't be chosen, as in the Windows app
            item.IsEnabled = size is not ThumbnailSize.Tiles && pane.CanChangeViewSize;
            ViewMenu.Items.Add(item);
        }

        ViewMenu.Items.Add(new Separator());

        var allowed = vm.DetailsPane.IsPreviewAllowed;
        void Mode(string name, SidePaneMode mode, ComposedIcon icon, string info)
        {
            var isChecked = allowed ? CoreData.Settings.SidePane == mode : mode is SidePaneMode.Details;
            var item = Choice(Header(new ComposedIconView { Icon = icon, Size = 16 }, name, info), isChecked, () => CoreData.Settings.SidePane = mode);
            item.IsEnabled = allowed;
            ViewMenu.Items.Add(item);
        }

        Mode(R.S_THUMBSIZE_DETAILS, SidePaneMode.Details, SidePaneIcons.Details, R.S_DETAILS_PANE_INFO);
        Mode(R.S_SIDE_PANE_PREVIEW, SidePaneMode.Preview, SidePaneIcons.Preview, R.S_PREVIEW_PANE_INFO);
        ViewMenu.Items.Add(new Separator());

        var show = new MenuItem { Header = Header(null, R.S_MENU_SHOW) };
        show.Items.Add(Toggle(Header(new AppIconView { Icon = AppIcon.Rename, Size = 16 }, R.S_SETTINGS_SHOW_EXTENSIONS),
            CoreData.Settings.ShowExtensions, () => CoreData.Settings.ShowExtensions ^= true));
        show.Items.Add(Toggle(Header(new AppIconView { Icon = AppIcon.Preview, Size = 16 }, R.S_SETTINGS_HIDDEN_ITEMS),
            CoreData.Settings.ShowHiddenItems, () => CoreData.Settings.ShowHiddenItems ^= true));
        ViewMenu.Items.Add(show);
    }

    /// <summary>As the Windows app's SearchOptionsControl: the scope, then the settings searches go by.</summary>
    private void FillSearch(ExplorerPaneViewModel pane)
    {
        SearchMenu.Items.Clear();

        static ComposedIconView Icon(ComposedIcon icon) => new() { Icon = icon, Size = 16 };

        // The app list is flat: only its own search applies
        var notApps = !pane.IsAppDrive;

        SearchMenu.Items.Add(Choice(Header(Icon(ComposedIcons.FolderMultiple), R.S_SEARCH_ALL_SUBFOLDERS), pane.IsSearchAllSubfolders, () => pane.IsSearchAllSubfolders = true, notApps));
        SearchMenu.Items.Add(Choice(Header(Icon(ComposedIcons.FolderSearch), R.S_SEARCH_CURRENT_FOLDER), pane.IsSearchCurrentFolder, () => pane.IsSearchCurrentFolder = true));
        SearchMenu.Items.Add(new Separator());
        SearchMenu.Items.Add(Toggle(Header(Icon(ComposedIcons.TextChangeCase), R.S_SEARCH_CASE_SENSITIVE, R.S_SEARCH_CASE_SENSITIVE_INFO),
            pane.SearchCaseSensitive, () => pane.SearchCaseSensitive ^= true));
        SearchMenu.Items.Add(Toggle(Header(Icon(ComposedIcons.DocumentSearch), R.S_SEARCH_CONTENTS, R.S_SEARCH_CONTENTS_INFO),
            pane.SearchContents, () => pane.SearchContents ^= true, notApps));
        SearchMenu.Items.Add(Toggle(Header(Icon(ComposedIcons.Zip), R.S_SEARCH_ARCHIVES, R.S_SEARCH_ARCHIVES_INFO),
            pane.SearchArchives, () => pane.SearchArchives ^= true, notApps));
        SearchMenu.Items.Add(new Separator());
        SearchMenu.Items.Add(Toggle(Header(Icon(PlatformIcons.ItemPath), R.S_SEARCH_DISPLAY_PATH_RELATIVE, R.S_SEARCH_DISPLAY_PATH_RELATIVE_INFO),
            CoreData.Settings.SearchDisplayPathRelative, () => CoreData.Settings.SearchDisplayPathRelative ^= true, notApps));
    }

    /// <summary>The Windows app's selector items: the check in the menu's icon column, the item's own icon by its text.</summary>
    private static Control Header(Control? icon, string text, string? info = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (icon is not null)
            panel.Children.Add(icon);

        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        if (info is not null)
            ToolTip.SetTip(panel, info);

        return panel;
    }

    private static MenuItem Choice(Control header, bool isChecked, Action run, bool isEnabled = true) => Item(header, MenuItemToggleType.Radio, isChecked, run, isEnabled);

    private static MenuItem Toggle(Control header, bool isChecked, Action run, bool isEnabled = true) => Item(header, MenuItemToggleType.CheckBox, isChecked, run, isEnabled);

    private static MenuItem Item(Control header, MenuItemToggleType type, bool isChecked, Action run, bool isEnabled = true)
    {
        var item = new MenuItem { Header = header, ToggleType = type, IsChecked = isChecked, IsEnabled = isEnabled };
        item.Click += (_, _) => run();

        return item;
    }

    /// <summary>The Windows app's action tooltips: the description, then its shortcut in parentheses.</summary>
    private static readonly Dictionary<string, string> Gestures = new()
    {
        [R.S_PULL_ACTION] = "Alt+C",
        [R.S_BUTTON_PUSH] = "Alt+V",
        [R.S_MENU_CUT] = "Ctrl+X",
        [R.S_MENU_COPY] = "Ctrl+C",
        [R.S_STRING_PASTE] = "Ctrl+V",
        [R.S_MENU_RENAME] = "F2",
        [R.S_DELETE_ACTION] = "Delete",
        [R.S_MENU_OPEN_LOCATION] = "Enter",
        [R.S_UNINSTALL] = "Shift+F11",
        [R.S_MENU_SEARCH_WEB] = "Ctrl+O",
    };

    /// <summary>Actions that open a dialog first: their tooltips end in "…".</summary>
    private static readonly HashSet<string> OpenDialog = [R.S_PULL_ACTION, R.S_MENU_BACKUP_PACKAGE, R.S_UNINSTALL];

    private void AddGesturesToTips()
    {
        foreach (var button in this.GetLogicalDescendants().OfType<Control>())
        {
            if (ToolTip.GetTip(button) is not string tip || button == DeleteButton || button == PullButton || button == PushButton)
                continue;

            var text = OpenDialog.Contains(tip) ? $"{tip}…" : tip;
            if (Gestures.TryGetValue(tip, out var gesture))
                text = $"{text} ({gesture})";

            ToolTip.SetTip(button, text);
        }
    }

    /// <summary>Names what is pulled, or the folder pushed into, accented.</summary>
    private AccentedText TransferTip(bool pull)
    {
        string tip;
        if (pull)
            tip = $"{_pane?.Actions.PullDescription.Value ?? R.S_PULL_ACTION}…";
        else
            tip = _pane?.Actions.PushDescription.Value ?? R.S_BUTTON_PUSH;

        var gesture = Gestures[pull ? R.S_PULL_ACTION : R.S_BUTTON_PUSH];

        return new($"{tip} ({gesture})", pull ? R.S_PULL_ITEMS + "… (" + gesture + ")" : R.S_PUSH_TO + " (" + gesture + ")");
    }

    // A click, not the command: with Shift held it skips the recycle bin
    private void OnDeleteClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_pane is { } pane)
            _ = pane.DeleteItems(pane.Host.IsShiftHeld);
    }

    /// <summary>Delete asks first only when it skips the recycle bin.</summary>
    private string DeleteTip()
    {
        var tip = _pane?.Actions.DeleteDescription.Value ?? R.S_DELETE_ACTION;
        if (_pane?.DeleteOpensDialog(tip) is true)
            tip += "…";

        return $"{tip} ({Gestures[R.S_DELETE_ACTION]})";
    }
}

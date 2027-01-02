#if DEBUG
using ADB_Explorer.Helpers;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.AvaloniaUI.Views;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using System.IO.Pipes;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// Debug builds only: a named pipe (<c>adbx-debug-&lt;pid&gt;</c>, a Unix socket on Linux) through which tests drive the app,
/// as the Windows app's DebugControl. One command per line; each gets one reply line, <c>ok</c> or <c>error: ...</c>.
/// Keys come from real input (xdotool on the test's display), not from here.
/// </summary>
public static class DebugControl
{
    private static MainWindow _window = null!;
    private static MainViewModel _viewModel = null!;
    private static string _lastKey = "none";
    private static string _lastPress = "none";

    private static readonly System.Diagnostics.Stopwatch UiBeat = new();
    private static long _longestUiGap;

    private static string TakeLongestUiGap()
    {
        if (!UiBeat.IsRunning)
        {
            UiBeat.Start();
            DispatcherTimer.Run(() =>
            {
                _longestUiGap = Math.Max(_longestUiGap, UiBeat.ElapsedMilliseconds);
                UiBeat.Restart();

                return true;
            }, TimeSpan.FromMilliseconds(10), DispatcherPriority.Input);
        }

        var longest = _longestUiGap;
        _longestUiGap = 0;

        return $"{longest}";
    }

    private static string DescribeHeap(bool collect)
    {
        var used = GC.GetTotalMemory(collect);

        return $"{used >> 20} {GC.GetGCMemoryInfo().TotalCommittedBytes >> 20} alloc={GC.GetTotalAllocatedBytes() >> 20} gen2={GC.CollectionCount(2)} pause={GC.GetTotalPauseDuration().TotalMilliseconds:0}ms pool={ThreadPool.ThreadCount}/{ThreadPool.PendingWorkItemCount}";
    }

    private static string DescribeAppIcons()
    {
        var packages = _viewModel.Pane.ListedPackages;
        return $"{packages.Count(p => p.IconBitmap is not null)} {packages.Count(p => p.IconLoadCompleted)} {packages.Count(p => !string.IsNullOrEmpty(p.Label))} {packages.Count}"
            + $" {packages.Count(p => p.Type is PackageBase.PackageType.User && p.IconBitmap is not null)} {packages.Count(p => p.Type is PackageBase.PackageType.User)}";
    }

    private static Task<string> ReloadAppIcon(string name)
    {
        if (_viewModel.Pane.ListedPackages.FirstOrDefault(p => p.Name == name) is not { } package)
            return Task.FromResult($"not listed: {name}");

        var done = new TaskCompletionSource<string>();
        ApkIconService.ForceReloadPackage(package, text => done.SetResult(text.ReplaceLineEndings(" ¦ ")));
        return done.Task;
    }

    private static string SetThumbsMode(string arg)
    {
        var previous = CoreData.Settings.ThumbsMode;
        if (!Enum.TryParse<AppSettingsBase.ThumbnailMode>(arg, out var mode))
            return $"unknown mode {arg}";

        CoreData.Settings.ThumbsMode = mode;
        return $"{previous}";
    }

    public static void Start(MainWindow window, MainViewModel viewModel)
    {
        _window = window;
        _viewModel = viewModel;

        // Flyouts shown with ShowAt belong to no control, so they're counted as they open and close
        Avalonia.Controls.Primitives.FlyoutBase.IsOpenProperty.Changed.Subscribe(new Avalonia.Reactive.AnonymousObserver<AvaloniaPropertyChangedEventArgs<bool>>(e =>
            _openFlyouts += e.NewValue.GetValueOrDefault() ? 1 : -1));
        window.AddHandler(InputElement.PointerPressedEvent, (_, e) => _lastPress = $"{e.GetPosition(window)} on " + string.Join("<", ((e.Source as Visual)?.GetSelfAndVisualAncestors() ?? []).Take(8).Select(v => v.GetType().Name + (v is Control { Name: { } n } ? "#" + n : ""))),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) => _lastKey = $"{e.KeyModifiers}+{e.Key} on {e.Source?.GetType().Name}",
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        _ = Task.Run(ServeAsync);
    }

    private static async Task ServeAsync()
    {
        var name = $"adbx-debug-{Environment.ProcessId}";

        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync();

                using var reader = new StreamReader(pipe);
                using var writer = new StreamWriter(pipe) { AutoFlush = true };

                while (await reader.ReadLineAsync() is { } line)
                {
                    await writer.WriteLineAsync(await RunAsync(line));
                }
            }
            catch (IOException)
            {
                // The client went away mid-reply
            }
        }
    }

    private static async Task<string> RunAsync(string line)
    {
        var split = line.IndexOf(' ');
        var command = split < 0 ? line : line[..split];
        var arg = split < 0 ? "" : line[(split + 1)..];

        try
        {
            var result = await Dispatcher.UIThread.InvokeAsync(() => command switch
            {
                // Opens a device by its shown name or ID, as its navigation tree node does
                "device" => Task.FromResult(OpenDevice(arg)),
                // Navigates, as the path box does
                "path" => Task.FromResult(Navigate(arg)),
                // The page, device, location and listed and selected item counts
                "state" => Task.FromResult(State()),
                // The history menu's entries, oldest first, |-separated
                "history" => Task.FromResult(string.Join('|', _viewModel.Pane.HistoryEntries().Select(HistoryEntry))),
                // The search box's scope, as its options set it: "all" subfolders or the current "folder"
                "searchscope" => Task.FromResult(SetSearchScope(arg)),
                // back, forward or up, as the navigation buttons
                "nav" => Task.FromResult(Step(arg)),
                // Selects listed items by name, separated by |, as clicking them would
                "select" => Task.FromResult(Select(arg)),
                // Opens the row of that name, as a double-click does
                "activate" => Task.FromResult(Activate(arg)),
                // Compress to (with "sel") or New > Archive: "<extension> sel|new"
                "compress" => Task.FromResult(Compress(arg)),
                // The tar formats the archive menus offer here, space-separated
                "tarformats" => Task.FromResult(string.Join(' ', ExplorerPaneViewModel.TarExtensions.Where(_viewModel.Pane.CanCreateArchive))),
                // Ends the inline edit with this name, as Enter in its box does
                "commitname" => Task.FromResult(CommitName(arg)),
                // The names of the file action flags that are on
                "actions" => Task.FromResult(EnabledActions()),
                // Searches all subfolders of the current folder, as typing in the search box
                "search" => Task.FromResult(Search(arg)),
                // Pulls the selection into a local folder, as Pull after picking that folder
                "pull" => PullAsync(arg),
                // Every picker answers with this local file or folder; without one, they open again
                "picked" => Task.FromResult(AnswerPickers(arg)),
                // Pushes one local file into the open folder, as Push files with it picked
                "push" => PushAsync(arg),
                // The Operations queue, newest last, as type:status:title separated by |
                "operations" => Task.FromResult(string.Join('|', _viewModel.Queue.Operations.OfType<TransferOperation>().Select(o => $"{o.OperationName}:{o.Status}:{o.Title}:{o.DeviceName}:{o.FilesSkipped}"))),
                // The log page: fill <count> adds entries, press presses its write to file button ("picked" answers the dialog); else what it shows
                "log" => Task.FromResult(LogPage(arg)),
                // What validating each operation showed, as validated:message separated by |
                "validations" => Task.FromResult(string.Join('|', _viewModel.Queue.Operations.OfType<TransferOperation>().Select(o => $"{o.IsValidated}:{o.ValidationText}"))),
                // Selects the newest operation on the Operations page and presses Validate
                "validate" => Task.FromResult(ValidateNewest()),
                // The status bar's thumbnail loading message, empty when nothing is loading
                "thumbprogress" => Task.FromResult(ThumbnailProgress.Current.Text),
                // Presses the newest operation's source or target link on the Operations page
                "opsopen" => Task.FromResult(OpenOperationFolder(arg)),
                // Each device as name=its connection types
                "devices" => Task.FromResult(DescribeDevices()),
                // Gives keyboard focus to list, search or path
                "focus" => Task.FromResult(Focus(arg)),
                // Where keyboard focus is: dialog, rename, search, path, list, or the focused element's type
                "focused" => Task.FromResult(DescribeFocus()),
                // Whether the search box is open
                "searchopen" => Task.FromResult(_window.SearchToggle.IsChecked is true ? "open" : "closed"),
                // The open content dialog's title, or none
                "dialog" => Task.FromResult(DescribeDialog()),
                // Answers the open dialog with its primary button
                "dialogaccept" => Task.FromResult(AcceptDialog()),
                // Closes the open dialog as its Cancel button does
                "dialogcancel" => Task.FromResult(CancelDialog()),
                // The open dialog's title, primary and secondary buttons as resource names, |-separated, or none
                "dialogkeys" => Task.FromResult(DialogKeys()),
                // Picks Replace, Skip or PerFile in the open conflict dialog
                "conflict" => Task.FromResult(PickConflictOption(arg)),
                // Runs the focused pane's <name>Command, as its toolbar button or menu item does
                "command" => Task.FromResult(RunCommand(arg)),
                // The breadcrumb texts as drawn, separated by |
                "crumbs" => Task.FromResult(DescribeCrumbs()),
                // The tab headers' shown text, as drawn
                "tabtext" => Task.FromResult(string.Join('|', (Named("TabList") as Visual)?.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text) ?? [])),
                // The last key the window saw, with its modifiers and the element it went to
                "lastkey" => Task.FromResult(_lastKey),
                // Where the last mouse press went, in window coordinates, and the element it hit
                "lastpress" => Task.FromResult(_lastPress),
                // Throws on the UI thread after this reply, as an unhandled crash
                "crash" => Task.FromResult(Crash(arg)),
                // Closes the window as its close button does, so the app exits normally
                "quit" => Task.FromResult(Quit()),
                // Renders the main window to a PNG
                "shot" => Task.FromResult(Shot(arg)),
                // The details pane as shown, or: open, close, details, preview, type <text>, save
                "pane" => Pane(arg),
                // The list's view size by name (ExtraLarge, Large, Medium, Content, Disabled), as the View menu
                "view" => Task.FromResult(SetView(arg)),
                // Listed apps as "<with icon> <finished> <named> <total> <user apps with icon> <user apps>", named meaning a label read from the APK
                "appicons" => Task.FromResult(arg == "missing" ? string.Join(' ', _viewModel.Pane.ListedPackages.Where(p => p.Type is PackageBase.PackageType.User && p.IconBitmap is null).Select(p => p.Name)) : DescribeAppIcons()),
                // Reloads one listed app's icon from its APK and answers the loader's timed steps
                "appicon" => ReloadAppIcon(arg),
                // Sets the thumbnail mode (Off, OnPhotoDir, Always, OnConnect) and answers the previous one
                "thumbsmode" => Task.FromResult(SetThumbsMode(arg)),
                // Scrolls the file list by <pixels>, or to its "top"; answers its offset, content height and height
                "scrolllist" => Task.FromResult(ScrollList(arg)),
                // The longest the UI thread was busy, in ms, since the last call: unlike this pipe, it needs no pool thread
                "uigap" => Task.FromResult(TakeLongestUiGap()),
                // The managed heap in MB: in use, and committed by the collector; "collect" frees what it can first
                "heap" => Task.FromResult(DescribeHeap(collect: arg == "collect")),
                // How many listed items have their thumbnail decoded
                "thumbs" => Task.FromResult($"{_viewModel.Pane.Items.Count(i => i.Thumb.Image is not null)} {ImageBudget.Thumbnails.TotalBytes >> 20}MB"),
                // The tabs as count, active index, then each tab's label and location; or: new, close, next, prev, dup, select <n>
                "tabs" => Task.FromResult(Tabs(arg)),
                "xds" => ADB_Explorer.Platform.Linux.DirectSaveSupport.Current.ContinueWith(t => $"{t.Result.Verdict} id={t.Result.DesktopId} program={t.Result.Program} marker={t.Result.MarkerFile}"),
                // A point inside pane view 0 (first) or 1 (split), as "x y" in window pixels, for a real click
                "panepoint" => Task.FromResult(PanePoint(arg)),
                // The middle of the focused pane's row for a name, as "x y" in window pixels, for a real drag
                "bincount" => Task.FromResult($"{_viewModel.Pane.SelectedDevice?.Drives.OfType<ADB_Explorer.ViewModels.VirtualDriveViewModel>().FirstOrDefault(d => d.Type is AbstractDrive.DriveType.Trash)?.ItemsCount}"),
                "recycle" => Task.FromResult(SetRecycle(arg == "on")),
                "drivemenu" => Task.FromResult(string.Join('|', _window.TreeMenuHeaders)),
                "ghost" => Task.FromResult(AppDrag.Ghost is null ? "none" : "shown"),
                "drivepoint" => Task.FromResult(DrivePoint(arg)),
                "rowpoint" => Task.FromResult(RowPoint(arg)),
                // The middle of the shown button whose tooltip is the given resource string, as "x y" in window pixels
                "buttonpoint" => Task.FromResult(ButtonPoint(arg)),
                // A drag's marks: its image and tooltip, a tab's split hint and the strip's pill
                "draghints" => Task.FromResult($"ghost={AppDrag.Ghost is not null} label={AppDrag.Ghost?.LabelText ?? "none"} {TabDropHints.State} at={AppDrag.Ghost?.ScreenPosition}"),
                // Whether the icon of the button with this tooltip (a resource name) is moving
                "iconmoving" => Task.FromResult(IconMoving(arg)),
                // Opens a page by its location name (Devices, Settings...), or the explorer for "None"
                "page" => Task.FromResult(OpenPage(arg)),
                // The preview's thumbnails-off link, as clicking it
                "thumbsettings" => Task.FromResult(OpenThumbnailSettings()),
                // The shown page, and the Settings page's selected group and whether its search list is on
                "settingsgroup" => Task.FromResult($"page={_viewModel.ActivePage} group={_viewModel.SettingsPage.SelectedGroup?.Name} searching={_viewModel.SettingsPage.IsSearching}"),
                // Searches the settings; answers with the cards found, |-separated
                "settingssearch" => Task.FromResult(SearchSettings(arg)),
                // Reads a setting by its property name, or sets it: "setting ShowExtensions False"
                "setting" => Task.FromResult(DebugSettings.Run(arg)),
                // The rules the name being typed meets, and the status bar's warnings
                "hints" => Task.FromResult($"{_viewModel.Pane.NameCheck} checking={_viewModel.Pane.IsCheckingName} notes={string.Join(';', _viewModel.Pane.ActionNotes.Select(n => n.Text))}"),
                // The menus and toolbar as shown, or runs an entry: "contextmenu New>Folder", "nodemenu /sdcard/DCIM :: Copy", "toolbar"
                "contextmenu" => Task.FromResult(DebugMenus.ContextMenu(_viewModel, arg)),
                "nodemenu" => Task.FromResult(DebugMenus.NodeMenu(_viewModel, arg)),
                "toolbar" => Task.FromResult(_window.GetVisualDescendants().OfType<Views.FileActionsBar>().FirstOrDefault() is { } bar ? DebugMenus.Toolbar(bar, arg) : "error: no toolbar"),
                // The GTK theme, default file manager, and the side pane's resolved colors (pane, selected row, selected text, pill)
                "sidebarlook" => Task.FromResult(SidebarLook()),
                // Each shown tree row as "x y selected name", |-separated, in window pixels; "top" scrolls the tree to its top
                "treerows" => arg == "top" ? TreeToTopAsync() : Task.FromResult(TreeRows()),
                // The page drawer's list: drawn height, set height, whether the footer is hovered; "point" for the middle of the footer's last row
                "footer" => Task.FromResult(arg == "point" ? FooterPoint() : FormattableString.Invariant($"height={_window.FooterList.Bounds.Height:0.##} set={_window.FooterList.Height} hovered={_viewModel.IsFooterHovered}")),
                // Selects settings group <n> when given; answers the group pill as drawn next to its row, in window pixels
                "settingspill" => Task.FromResult(SettingsPill(arg)),
                // Turns Show hidden items on or off, as the View menu's toggle
                "showhidden" => Task.FromResult(SetShowHidden(arg)),
                // How far the last drag from a list got
                "sysclip" => Task.FromResult(string.Join('|', _viewModel.SystemClipboardFiles.Select(Path.GetFileName)) + (_viewModel.HasSystemClipboardImage ? "image" : "")),
                "xdstrace" => Task.FromResult(XdsDragSource.LastTrace),
                "dragtrace" => Task.FromResult(ExplorerPaneView.DragTrace + " | " + InAppDrag.LastTrace),
                // Whether any context menu or flyout in the window is open
                "menu" => Task.FromResult(OpenMenu()),
                "menudetail" => Task.FromResult(MenuDetail()),
                // A point near the left edge of tab i, inside the tab but off its text
                "tabpoint" => Task.FromResult(TabPoint(arg)),
                // Bounds and grid cells of the split host's children, for layout checks
                "splitbounds" => Task.FromResult(string.Join(" | ", _window.SplitHost.Children.Select(c => $"{c.Name} {c.Bounds} col={Grid.GetColumn(c)} row={Grid.GetRow(c)} vis={c.IsVisible}"))
                    + $" | cols={_window.SplitHost.ColumnDefinitions.Count} rows={_window.SplitHost.RowDefinitions.Count} host={_window.SplitHost.Bounds}"),
                _ => Task.FromResult($"error: unknown command {command}"),
            });

            // One line per reply, whatever a name or message holds
            return result.ReplaceLineEndings(" ");
        }
        catch (Exception e)
        {
            return $"error: {e.Message}".ReplaceLineEndings(" ");
        }
    }

    private static async Task<string> Pane(string arg)
    {
        var settings = CoreData.Settings;
        var pane = _viewModel.DetailsPane;
        var editor = _window.GetVisualDescendants().OfType<DetailsPane>().FirstOrDefault()?.Editor;

        switch (arg)
        {
            case "open":
                settings.IsDetailsPaneOpen = true;
                return "ok";

            case "close":
                settings.IsDetailsPaneOpen = false;
                return "ok";

            case "details":
                settings.SidePane = SidePaneMode.Details;
                return "ok";

            case "preview":
                settings.SidePane = SidePaneMode.Preview;
                return "ok";

            case "viewsize":
                if (pane.Rows.FirstOrDefault(r => r.Action is not null) is not { Action: { } action } row)
                    return "error: no View size link";

                action.Execute(row.ActionParameter);
                return "ok";

            case "save":
                if (!pane.SaveCommand.CanExecute(null))
                    return "error: nothing to save";

                await pane.SaveCommand.ExecuteAsync(null);
                return "ok";
        }

        if (arg.StartsWith("type ", StringComparison.Ordinal))
        {
            if (editor is null || editor.IsReadOnly)
                return "error: the editor is read-only or hidden";

            editor.Document.Insert(editor.Document.TextLength, arg[5..]);
            return "ok";
        }

        var rows = string.Join(';', pane.Rows.Select(r => $"{r.Label}={r.Value}"));
        var permissions = string.Join(';', pane.PermissionRows.Select(r => $"{r.Label}={r.Value}"));

        return $"open={settings.IsDetailsPaneOpen} mode={settings.SidePane} header={pane.Header} note={pane.ShowSelectionNote} "
            + $"thumb={ThumbState(pane)} preview={pane.Preview} readonly={pane.IsEditorLocked} unsaved={pane.HasUnsavedChanges} "
            + $"text={editor?.Text} | rows={rows} | perms={permissions} | mounts={pane.MountOptions.Count} | viewsize={pane.Rows.Any(r => r.Action is not null)}";
    }

    private static string Tabs(string arg)
    {
        var vm = _viewModel;
        var tabs = vm.Tabs;
        var parts = arg.Split(' ', 2);

        switch (parts[0])
        {
            case "new":
                vm.NewTabCommand.Execute(null);
                break;
            case "close":
                vm.CloseTabCommand.Execute(null);
                break;
            case "next":
                vm.NextTabCommand.Execute(null);
                break;
            case "prev":
                vm.PreviousTabCommand.Execute(null);
                break;
            case "dup":
                vm.DuplicateTabCommand.Execute(null);
                break;
            case "split":
                vm.SplitTabCommand.Execute(null);
                break;
            case "stack":
                vm.SplitTabStackedCommand.Execute(null);
                break;
            case "swap":
                vm.SwapPanesCommand.Execute(null);
                break;
            case "orient":
                vm.SwitchSplitOrientationCommand.Execute(null);
                break;
            case "unsplit":
                vm.CloseSplitCommand.Execute(null);
                break;
            case "focus" when parts.Length > 1 && tabs.ActiveTab is { } tab:
                tabs.FocusPane(parts[1] == "1" && tab.SplitInstance is { } second ? second : tab);
                break;
            case "select" when parts.Length > 1 && int.TryParse(parts[1], out var index) && index >= 0 && index < tabs.Tabs.Count:
                tabs.ActiveTab = tabs.Tabs[index];
                break;
            case "":
                break;
            default:
                return $"error: no tabs command {arg}";
        }

        var active = tabs.ActiveTab is null ? -1 : tabs.Tabs.IndexOf(tabs.ActiveTab);
        var shown = _window.GetVisualDescendants().OfType<ListBoxItem>().Count(i => i.DataContext is ExplorerPaneViewModel);

        var split = "none";
        if (tabs.ActiveTab?.SplitInstance is { } splitPane)
        {
            var side = tabs.ActiveTab.IsSplitStacked ? "stacked" : "side";
            var focus = ReferenceEquals(vm.Pane, splitPane) ? "second" : "first";
            var views = _window.GetVisualDescendants().OfType<ExplorerPaneView>().Count(v => v.IsEffectivelyVisible);
            split = $"{side}/{focus}/views{views}/second:{splitPane.CurrentPath}";
        }

        return $"count={tabs.Tabs.Count} active={active} shown={shown} split={split} | "
            + string.Join(" | ", tabs.Tabs.Select(p => $"{p.TabDisplayName}=:{p.CurrentPath}"));
    }

    private static string PanePoint(string arg)
    {
        var view = arg == "1" ? _window.SecondPaneView : _window.FirstPaneView;
        if (view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height - 20), _window) is not { } point)
            return "error: pane not shown";

        // Right after a split the new layout isn't hit-testable until it renders
        if (_window.InputHitTest(point) is not Visual hit || (hit != view && !view.IsVisualAncestorOf(hit)))
            return "error: pane not hit-testable yet";

        var scale = _window.RenderScaling;

        return $"{(int)(point.X * scale)} {(int)(point.Y * scale)}";
    }

    /// <summary>A page by its location's name, a folder by its shown name.</summary>
    private static string HistoryEntry((string Name, AdbLocation Location) entry)
        => entry.Location.IsPage ? entry.Location.Location.ToString() : entry.Name;

    private static string OpenThumbnailSettings()
    {
        _viewModel.DetailsPane.OpenThumbnailSettingsCommand.Execute(null);

        return "ok";
    }

    private static string OpenPage(string name)
    {
        if (!Enum.TryParse<Navigation.SpecialLocation>(name, true, out var page))
            return "error: no page " + name;

        _viewModel.ActivePage = page;

        return "ok";
    }

    private static int _openFlyouts;

    private static string OpenMenu()
    {
        if (_openFlyouts > 0)
            return "open";

        var controls = _window.GetVisualDescendants().OfType<Control>().ToList();
        var open = controls.Any(c => c.ContextMenu is { IsOpen: true } || c.ContextFlyout is Avalonia.Controls.Primitives.FlyoutBase { IsOpen: true }
            || c is Button { Flyout.IsOpen: true });

        return open ? "open" : "none";
    }

    // Which menus are open, to tell a stale count from a real one
    private static string MenuDetail()
    {
        var owners = _window.GetVisualDescendants().OfType<Control>().Where(c => c.ContextMenu is { IsOpen: true }).Select(c => c.GetType().Name);

        return $"flyouts={_openFlyouts} contextmenus={string.Join(",", owners)}";
    }

    private static string TabPoint(string arg)
    {
        var list = _window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "TabList");
        if (!int.TryParse(arg, out var index) || list.ContainerFromIndex(index) is not { } tab
            || tab.TranslatePoint(new Point(5, tab.Bounds.Height / 2), _window) is not { } point)
            return "error: no tab " + arg;

        var scale = _window.RenderScaling;

        return $"{(int)(point.X * scale)} {(int)(point.Y * scale)}";
    }

    private static string IconMoving(string key)
    {
        var tip = Strings.Resources.ResourceManager.GetString(key, Strings.Resources.Culture) ?? key;
        var button = _window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && ToolTip.GetTip(b)?.ToString() == tip);

        return button?.Content is Control { RenderTransform: not null } ? "moving" : "still";
    }

    private static string ButtonPoint(string key)
    {
        // A string's resource name, so the tests don't depend on the UI language
        var tip = Strings.Resources.ResourceManager.GetString(key, Strings.Resources.Culture) ?? key;
        var button = _window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible && ToolTip.GetTip(b)?.ToString() is { } shown && (shown == tip || shown.StartsWith(tip + " (", StringComparison.Ordinal)));
        if (button?.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), _window) is not { } point)
            return "error: no button " + tip;

        var scale = _window.RenderScaling;

        return $"{(int)(point.X * scale)} {(int)(point.Y * scale)}";
    }

    // The tests run with the bin off, so deletes are permanent; a test of the bin's card turns it on for a while
    private static string SetRecycle(bool on)
    {
        CoreData.Settings.EnableRecycle = on;
        _viewModel.Pane.SyncDrives();
        if (_viewModel.Pane.SelectedDevice is { } device)
            ExplorerPaneViewModel.UpdateTrashCount(device);

        return "ok";
    }

    // The middle of a drive card in the focused pane, by index
    private static string DrivePoint(string arg)
    {
        var list = _window.FocusedPaneView.DriveList;

        // "trash" for the recycle bin's card
        int index;
        if (arg == "trash")
            index = list.Items.Cast<object>().ToList().FindIndex(d => d is ADB_Explorer.ViewModels.DriveViewModel { Type: AbstractDrive.DriveType.Trash });
        else if (!int.TryParse(arg, out index))
            index = -1;

        if (index < 0 || list.ContainerFromIndex(index) is not Control card || !card.IsEffectivelyVisible)
            return $"error: no drive {arg} at {index} of {string.Join(",", list.Items.OfType<ADB_Explorer.ViewModels.DriveViewModel>().Select(d => d.Type))}";

        if (card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), _window) is not { } at)
            return "error: no drive " + arg;

        var scale = _window.RenderScaling;

        return $"{(int)(at.X * scale)} {(int)(at.Y * scale)}";
    }

    private static string RowPoint(string arg)
    {
        // "name" for the focused pane, "name 0" or "name 1" for a given one
        var view = _window.FocusedPaneView;
        var name = arg;
        if (arg.Length > 2 && arg[^2] == ' ' && arg[^1] is '0' or '1')
        {
            view = arg[^1] == '1' ? _window.SecondPaneView : _window.FirstPaneView;
            name = arg[..^2];
        }

        var row = ((ItemsControl)view.ListControl).GetRealizedContainers()
            .FirstOrDefault(c => c.DataContext is FileItem item && item.Name == name);
        if (row is null)
            return "error: no row " + name;

        // On the name's text, where a press on an unselected row drags it rather than starting a rubber band
        Point? point;
        if (row.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.IsEffectivelyVisible && t.Bounds.Width > 0 && (t.Text == name || t.Inlines?.Count > 0)) is { } text)
            point = text.TranslatePoint(new Point(Math.Min(text.Bounds.Width, text.TextLayout.WidthIncludingTrailingWhitespace) / 2, text.Bounds.Height / 2), _window);
        else
            point = row.TranslatePoint(new Point(row.Bounds.Width / 4, row.Bounds.Height / 2), _window);

        if (point is not { } at)
            return "error: no row " + name;

        if (_window.InputHitTest(at) is not Visual hit || (hit != row && !row.IsVisualAncestorOf(hit)))
            return "error: row not hit-testable yet";

        var scale = _window.RenderScaling;

        return $"{(int)(at.X * scale)} {(int)(at.Y * scale)}";
    }

    private static string SetView(string size)
    {
        if (!Enum.TryParse<ThumbnailSize>(size, out var value))
            return $"error: no view size {size}";

        _viewModel.Pane.SetViewSizeCommand.Execute(value);

        return "ok";
    }

    /// <summary>none (no thumbnail asked for), waiting, or image.</summary>
    private static string ThumbState(DetailsPaneViewModel pane)
    {
        if (pane.ThumbItem is not { } item)
            return "none";

        return item.Thumb.Image is null ? "waiting" : "image";
    }

    private static string OpenDevice(string name)
    {
        var device = CoreData.Devices?.LogicalDeviceViewModels?.FirstOrDefault(d => d.Name == name || d.ID == name);
        if (device is null)
            return $"error: no device named {name}";

        _viewModel.OpenDevice(device);

        return "ok";
    }

    private static string Navigate(string path)
    {
        // "[RecycleBin]" and the like are the tree's locations, not paths
        if (path.StartsWith('['))
            _ = _viewModel.Pane.NavigateTo(new(path));
        else
            _viewModel.Pane.NavigateToPath(path);

        return "ok";
    }

    private static string RunCommand(string name)
    {
        if (typeof(ExplorerPaneViewModel).GetProperty($"{name}Command")?.GetValue(_viewModel.Pane) is not System.Windows.Input.ICommand command)
            return $"error: no command {name}";

        if (!command.CanExecute(null))
            return $"error: {name} isn't available";

        command.Execute(null);

        return "ok";
    }

    private static string State()
    {
        var vm = _viewModel;

        return $"page={vm.ActivePage} device={vm.SelectedDevice?.Name} location=:{vm.Pane.CurrentPath} drivesView={vm.Pane.IsDrivesView} "
            + $"search={vm.Pane.IsSearchMode} viewSize={vm.Pane.ThumbsSize} listing={vm.Pane.IsBusy || vm.Pane.IsOpeningFolder} selected={vm.Pane.SelectedItems.Count} items={vm.Pane.Items.Count} "
            + $"renaming={vm.Pane.Items.Any(i => i.Rename.IsActive)} status={FullStatus(vm.Pane).Replace(' ', '_')} "
            + $"first={vm.Pane.Items.FirstOrDefault()?.FullPath}";
    }

    private static string Crash(string message)
    {
        Dispatcher.UIThread.Post(() => throw new InvalidOperationException(message.Length > 0 ? message : "Debug pipe crash"));
        return "ok";
    }

    private static string Quit()
    {
        Dispatcher.UIThread.Post(_window.Close);
        return "ok";
    }

    private static string Activate(string name)
    {
        if (_viewModel.Pane.Items.FirstOrDefault(i => i.Name == name) is not { } item)
            return $"error: no item {name}";

        _viewModel.Pane.DoubleClick(item);

        return "ok";
    }

    private static string Compress(string arg)
    {
        var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !_viewModel.Pane.CanCompress || !_viewModel.Pane.CanCreateArchive(parts[0]))
            return "error: can't compress here";

        _viewModel.Pane.BeginCompress(parts[0], parts[1] == "sel");

        return "ok";
    }

    private static string CommitName(string name)
    {
        if (_viewModel.Tree.EditingNode is not null)
        {
            _viewModel.Tree.CommitEdit(name, restorePreviousSelection: true);

            return "ok";
        }

        if (_viewModel.Pane.Items.FirstOrDefault(i => i.Rename.IsActive) is not { } item)
            return "error: nothing is being named";

        return _viewModel.Pane.CommitRename(item, name) ? "ok" : $"error: {_viewModel.Pane.Status}";
    }

    private static string Step(string direction)
    {
        var command = direction switch
        {
            "back" => _viewModel.Pane.GoBackCommand,
            "forward" => _viewModel.Pane.GoForwardCommand,
            "up" => _viewModel.Pane.GoUpCommand,
            _ => null,
        };

        if (command is null)
            return $"error: no step {direction}";

        if (!command.CanExecute(null))
            return $"error: {direction} isn't available";

        command.Execute(null);

        return "ok";
    }

    private static string Select(string names)
    {
        var wanted = names.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var missing = wanted.Except(_viewModel.Pane.Items.Select(i => i.Name)).ToList();
        if (missing.Count > 0)
            return $"error: not listed: {string.Join('|', missing)}";

        var list = FileList();
        list.SelectedItems?.Clear();

        foreach (var item in _viewModel.Pane.Items.Where(i => wanted.Contains(i.Name)))
        {
            list.SelectedItems?.Add(item);
        }

        return "ok";
    }

    private static string EnabledActions()
        => string.Join(' ', typeof(FileActionsEnableBase).GetProperties()
            .Where(p => p.PropertyType == typeof(bool) && p.GetValue(_viewModel.Pane.Actions) is true)
            .Select(p => p.Name)
            .Order());

    private static string SetSearchScope(string scope)
    {
        _viewModel.Pane.IsSearchAllSubfolders = scope == "all";

        return "ok";
    }

    private static string Search(string text)
    {
        _viewModel.Pane.IsSearchAllSubfolders = true;
        _viewModel.Pane.SearchText = text;

        return "ok";
    }

    private static async Task<string> PullAsync(string folder)
    {
        if (!Directory.Exists(folder))
            return $"error: no folder {folder}";

        if (_viewModel.Prompts is not { } prompts)
            return "error: no prompts";

        if (!_viewModel.Pane.PullCommand.CanExecute(null))
            return "error: pull isn't available";

        _viewModel.Prompts = new FixedFolderPrompts(prompts, folder);

        async Task Run()
        {
            try
            {
                await _viewModel.Pane.PullCommand.ExecuteAsync(null);
            }
            finally
            {
                _viewModel.Prompts = prompts;
            }
        }

        // A conflict dialog waits for the test's answer, so the pull's queued or the dialog is up
        var run = Run();
        while (!run.IsCompleted && DescribeDialog() == "none")
            await Task.Delay(50);

        return "ok";
    }

    private static string SetShowHidden(string value)
    {
        if (!bool.TryParse(value, out var show))
            return "error: true or false";

        CoreData.Settings.ShowHiddenItems = show;

        return "ok";
    }

    private static string OpenOperationFolder(string side)
    {
        if (_viewModel.Queue.Operations.OfType<TransferOperation>().LastOrDefault() is not { } operation)
            return "error: no operations";

        var page = _viewModel.OperationsPage;
        var command = side == "target" ? page.OpenTargetCommand : page.OpenSourceCommand;
        command.Execute(operation);

        return "ok";
    }

    private static string ValidateNewest()
    {
        if (_viewModel.Queue.Operations.OfType<TransferOperation>().LastOrDefault() is not { } operation)
            return "error: no operations";

        var page = _viewModel.OperationsPage;
        page.Selected.Clear();
        page.Selected.Add(operation);
        if (!page.ValidateCommand.CanExecute(null))
            return "disabled";

        page.ValidateCommand.Execute(null);

        return "ok";
    }

    private static IUserPrompts? _windowPrompts;

    private static string LogPage(string arg)
    {
        if (_window.GetVisualDescendants().OfType<Views.LogView>().FirstOrDefault(v => v.IsVisible) is not { } page)
            return "error: no log page";

        var (command, value) = arg.Split(' ', 2) is [var first, var second] ? (first, second) : (arg, "");
        switch (command)
        {
            case "":
                return page.Describe();

            case "fill":
                var started = CoreData.CommandLog.Count;
                var count = int.Parse(value);
                _ = Task.Run(() =>
                {
                    for (var i = 1; i <= count; i++)
                        CoreData.CommandLog.Add(new($"entry {started + i} {new string('x', i % 200)}"));
                });
                return "ok";

            case "press":
                page.PressFileButton();
                return "ok";

            default:
                return $"error: no {command}";
        }
    }

    private static string AnswerPickers(string path)
    {
        _windowPrompts ??= _viewModel.Prompts;
        if (_windowPrompts is null)
            return "error: no prompts";

        _viewModel.Prompts = path.Length > 0 ? new FixedFolderPrompts(_windowPrompts, path) : _windowPrompts;

        return "ok";
    }

    private static async Task<string> PushAsync(string path)
    {
        if (!File.Exists(path))
            return $"error: no file {path}";

        if (_viewModel.Prompts is not { } prompts)
            return "error: no prompts";

        if (!_viewModel.Pane.PushFilesCommand.CanExecute(null))
            return "error: push isn't available";

        _viewModel.Prompts = new FixedFolderPrompts(prompts, path);

        try
        {
            await _viewModel.Pane.PushFilesCommand.ExecuteAsync(null);
        }
        finally
        {
            _viewModel.Prompts = prompts;
        }

        return "ok";
    }

    private static string DescribeDevices()
        => string.Join(';', CoreData.Devices?.LogicalDeviceViewModels?
            .Select(d => $"{d.Name}={string.Join(',', d.Connections.Select(c => $"{c.Type}:{c.Status}").Order())}") ?? []);

    private static string Focus(string target)
    {
        Control? control = target switch
        {
            "list" => ListFocusTarget(),
            "search" => Named("SearchBox"),
            "path" => PathFocusTarget(),
            _ => null,
        };

        if (control is null)
            return $"error: no focus target {target}";

        _window.Activate();
        control.Focus(NavigationMethod.Pointer);

        return control.IsKeyboardFocusWithin
            ? "ok"
            : $"error: {target} didn't take focus ({FocusedElement()?.GetType().Name}; visible={control.IsEffectivelyVisible} active={_window.IsActive})";
    }

    // A click on the selected row puts focus there, where the list's own keys are handled
    private static Control ListFocusTarget()
    {
        var list = FileList();

        var item = list.SelectedItem ?? list.Items.Cast<object>().FirstOrDefault();

        return item is not null && list.ContainerFromItem(item) is { } row ? row : list;
    }

    // As a click on the breadcrumbs does: the path box replaces them and takes focus
    private static Control? PathFocusTarget()
    {
        if (Named("PathBox") is not TextBox box || Named("CrumbRow") is not { } crumbs)
            return null;

        box.Text = _viewModel.Pane.CurrentPath;
        box.IsVisible = true;
        crumbs.IsVisible = false;

        return box;
    }

    private static string DescribeFocus()
    {
        if (FocusedElement() is not Visual focused)
            return "none";

        bool Within(Visual? owner) => owner is not null && (ReferenceEquals(owner, focused) || focused.GetVisualAncestors().Contains(owner));

        if (OpenDialog() is { } dialog && Within(dialog))
            return "dialog";

        if (focused is TextBox && Within(FileList()))
            return "rename";

        if (Within(Named("SearchBox")))
            return "search";

        if (Within(Named("PathBox")) || Within(Named("CrumbRow")))
            return "path";

        return Within(FileList()) ? "list" : focused.GetType().Name;
    }

    private static string DescribeDialog()
        => OpenDialog() is { } dialog ? $"{dialog.Title}" : "none";

    private static string DescribeCrumbs()
    {
        if (Named("CrumbPanel") is not { } panel)
            return "error: no crumbs";

        return string.Join('|', panel.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text));
    }

    private static string Shot(string file)
    {
        var scale = _window.RenderScaling;
        var size = new PixelSize((int)(_window.Bounds.Width * scale), (int)(_window.Bounds.Height * scale));

        using var bitmap = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
        bitmap.Render(_window);
        bitmap.Save(file, PngBitmapEncoderOptions.Default);

        return "ok";
    }

    private static ListBox FileList() => (ListBox)_window.FocusedPaneView.ListControl;

    private static Control? Named(string name)
        => _window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);

    private static IInputElement? FocusedElement() => TopLevel.GetTopLevel(_window)?.FocusManager?.GetFocusedElement();

    private static string AcceptDialog()
    {
        if (OpenDialog() is not { } dialog)
            return "error: no dialog";

        dialog.Hide(FAContentDialogResult.Primary);

        return "ok";
    }

    private static string CancelDialog()
    {
        if (OpenDialog() is not { } dialog)
            return "error: no dialog";

        dialog.Hide(FAContentDialogResult.None);

        return "ok";
    }

    private static string DialogKeys()
    {
        if (OpenDialog() is not { } dialog)
            return "none";

        return string.Join('|', new[] { dialog.Title as string, dialog.PrimaryButtonText, dialog.SecondaryButtonText }.Select(KeyOf));
    }

    /// <summary>The resource name of a shown string, so the tests don't depend on the UI language.</summary>
    private static string KeyOf(string? text)
    {
        var set = Strings.Resources.ResourceManager.GetResourceSet(Strings.Resources.Culture ?? System.Globalization.CultureInfo.CurrentUICulture, true, true);
        foreach (System.Collections.DictionaryEntry entry in set!)
        {
            if (entry.Value as string == text)
                return (string)entry.Key;
        }

        return text ?? "";
    }

    private static string PickConflictOption(string option)
    {
        if (OpenDialog()?.Content is not ConflictResolutionView view)
            return "error: no conflict dialog";

        if (!Enum.TryParse<ConflictResolutionView.Resolution>(option, ignoreCase: true, out var choice))
            return $"error: no option {option}";

        view.Pick(choice);

        return "ok";
    }

    private static string SidebarLook()
    {
        string Color(string key)
            => _window.TryFindResource(key, _window.ActualThemeVariant, out var value) && value is Avalonia.Media.ISolidColorBrush brush ? $"#{brush.Color.ToUInt32():x8}" : "none";

        var pill = "none";
        if (_window.SelectionBar.Fill is Avalonia.Media.ISolidColorBrush pillBrush)
            pill = $"#{pillBrush.Color.ToUInt32():x8}";

        var variant = Application.Current?.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark ? "dark" : "light";
        return $"variant={variant} pane={Color("AppSidebarBackground")} selected={Color("TreeViewItemBackgroundSelected")} selectedtext={Color("TreeViewItemForegroundSelected")} pill={pill} contrast={LinuxLook.Appearance.HighContrast} scheme={LinuxLook.Appearance.ColorScheme} gtk={LinuxLook.Appearance.GtkTheme}";
    }

    private static string ScrollList(string by)
    {
        if (FileList().FindDescendantOfType<ScrollViewer>() is not { } scroller)
            return "error: no list";

        scroller.Offset = scroller.Offset.WithY(double.TryParse(by, out var pixels) ? scroller.Offset.Y + pixels : 0);
        _window.UpdateLayout();

        return FormattableString.Invariant($"{scroller.Offset.Y:0} {scroller.Extent.Height:0} {scroller.Viewport.Height:0}");
    }

    /// <summary>Replies once the scrolled tree is drawn: until then, a click hits the row that was there before.</summary>
    private static async Task<string> TreeToTopAsync()
    {
        if (_window.NavigationTree.FindDescendantOfType<ScrollViewer>() is { } scroller)
            scroller.Offset = default;

        _window.UpdateLayout();
        if (ElementComposition.GetElementVisual(_window)?.Compositor is { } compositor)
            await compositor.RequestCompositionBatchCommitAsync().Rendered;

        return "ok";
    }

    private static string TreeRows()
    {
        var scale = _window.RenderScaling;
        var rows = _window.NavigationTree.GetVisualDescendants().OfType<TreeViewItem>()
            .Where(r => r.IsEffectivelyVisible)
            // The row's own line is its top; an expanded row's bounds hold its children too
            .Select(r => (Row: r, Point: r.TranslatePoint(new Point(r.Bounds.Width / 2, 14), _window)))
            // Only rows the tree shows, not those scrolled out of its viewport
            .Where(r => r.Point is { } p && _window.NavigationTree.TranslatePoint(default, _window) is { } top
                && p.Y >= top.Y && p.Y <= top.Y + _window.NavigationTree.Bounds.Height)
            .Select(r => $"{(int)(r.Point!.Value.X * scale)} {(int)(r.Point.Value.Y * scale)} {r.Row.IsSelected} {(r.Row.DataContext as ADB_Explorer.ViewModels.NavigationTreeNode)?.DisplayName}");

        return string.Join('|', rows);
    }

    private static string FooterPoint()
    {
        var footer = _window.Footer;
        if (footer.TranslatePoint(new Point(footer.Bounds.Width / 2, footer.Bounds.Height - 12), _window) is not { } point)
            return "error: no footer";

        var scale = _window.RenderScaling;

        return $"{(int)(point.X * scale)} {(int)(point.Y * scale)}";
    }

    private static string SettingsPill(string index)
    {
        if (_window.GetVisualDescendants().OfType<SettingsView>().FirstOrDefault(v => v.IsEffectivelyVisible) is not { } view)
            return "error: settings not shown";

        if (index.Length > 0)
        {
            if (!int.TryParse(index, out var n) || n < 0 || n >= view.GroupList.ItemCount)
                return $"error: no group {index}";

            view.GroupList.SelectedIndex = n;

            return "ok";
        }

        return view.DescribePill(_window);
    }

    /// <summary>"?" tells whether the search view is shown, "off" leaves it; anything else opens it and searches for it.</summary>
    private static string SearchSettings(string query)
    {
        var page = _viewModel.SettingsPage;
        if (query == "?")
            return $"searching={page.IsSearching}";

        if (query == "off")
        {
            page.IsSearching = false;
            page.SearchText = "";
            return "ok";
        }

        page.IsSearching = true;
        page.SearchText = query;

        return string.Join('|', page.SearchResults.Select(s => s.Description));
    }

    private static FAContentDialog? OpenDialog()
        => _window.GetVisualDescendants().OfType<FAContentDialog>().FirstOrDefault(d => d.IsEffectivelyVisible);

    /// <summary>The window's prompts, except that a picker answers with <paramref name="folder"/> (a folder, or one file) at once.</summary>
    private sealed class FixedFolderPrompts(IUserPrompts inner, string folder) : IUserPrompts
    {
        public Task<string?> AskTextAsync(string title, string initialText, string confirmText) => inner.AskTextAsync(title, initialText, confirmText);

        public Task<bool> ConfirmAsync(string title, string message, string confirmText, string? closeText = null) => inner.ConfirmAsync(title, message, confirmText, closeText);

        public Task<PromptChoice> ChooseAsync(string title, string message, string primaryText, string? secondaryText) => inner.ChooseAsync(title, message, primaryText, secondaryText);

        public Task ShowMessageAsync(string title, string message) => inner.ShowMessageAsync(title, message);

        public Task<IReadOnlySet<string>?> ResolveConflictsAsync(string sourcePath, string destinationPath, IReadOnlyList<ConflictComparisonInfo> conflicts)
            => inner.ResolveConflictsAsync(sourcePath, destinationPath, conflicts);

        public Task<string?> PickPathAsync(string title, bool file, (string Name, string Pattern)? type = null) => Task.FromResult<string?>(folder);

        public Task<IReadOnlyList<string>> PickPathsAsync(string title, bool files) => Task.FromResult<IReadOnlyList<string>>([folder]);

        public Task<string?> PickSavePathAsync(string title, string suggestedName) => Task.FromResult<string?>(folder);

        public Task CopyTextAsync(string text) => inner.CopyTextAsync(text);

        public Task<bool> CopyImageAsync(Stream image) => inner.CopyImageAsync(image);

        public Task<bool> SaveClipboardImageAsync(string path) => inner.SaveClipboardImageAsync(path);

        public void ChangeSelection(SelectionChange change) => inner.ChangeSelection(change);

        public void SelectOnly(FileItem item) => inner.SelectOnly(item);
    }

    /// <summary>The status bar's two parts, as one line.</summary>
    private static string FullStatus(ExplorerPaneViewModel pane)
        => string.IsNullOrEmpty(pane.SelectionStatus) ? pane.Status : $"{pane.Status}    {pane.SelectionStatus}";
}
#endif

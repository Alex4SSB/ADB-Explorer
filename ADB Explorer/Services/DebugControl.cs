#if DEBUG
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;

namespace ADB_Explorer.Services;

/// <summary>
/// Debug builds only: a named pipe (<c>adbx-debug-&lt;pid&gt;</c>) through which an agent drives the app without the mouse.
/// One command per line; each gets one reply line, <c>ok</c> or <c>error: ...</c>.
/// </summary>
public static class DebugControl
{
    public static void Start() => _ = Task.Run(ServeAsync);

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
                    await writer.WriteLineAsync(Run(line));
                }
            }
            catch (IOException)
            {
                // The client went away mid-reply
            }
        }
    }

    private static string Run(string line)
    {
        var split = line.IndexOf(' ');
        var command = split < 0 ? line : line[..split];
        var arg = split < 0 ? "" : line[(split + 1)..];

        try
        {
            string result = "ok";
            App.SafeInvoke(() => result = command switch
            {
                // Opens a device by its shown name or ID, as its navigation tree node does
                "device" => OpenDevice(arg),
                // Navigates the focused pane, as a breadcrumb does, from any view
                "path" => Navigate(arg),
                // The focused pane's device, location and listed item count
                "state" => State(),
                // Sets the focused pane's view size by ThumbnailSize name, as the View menu does
                "view" => SetView(arg),
                // How many listed files show a device thumbnail
                // The thumbnail cache's entry for a listed file, by name
                "thumb" => DescribeThumbnail(arg),
                "thumbs" => (Data.ActiveExplorerInstance.FileList.DirList?.FileList.Count(f => f.IconViewModel.HasThumbnail) ?? 0).ToString(),
                // Scrolls the file list by <pixels>, or to its "top"; answers its offset, content height and height
                "scrolllist" => ScrollList(arg),
                // Renders the main window to a PNG, since WPF doesn't paint an off-screen window for PrintWindow
                "shot" => Shot(arg),
                // back, forward or up, as the navigation buttons
                "nav" => Step(arg),
                // Selects listed items by name, separated by |, as clicking them would
                "select" => Select(arg),
                // The names of the focused pane's file action flags that are on
                "actions" => EnabledActions(Data.ActiveExplorerInstance.FileList.Actions),
                // Searches all subfolders of the current folder, as typing in the search box
                "search" => Search(arg),
                // Pulls the selection into a local folder, as Pull after picking that folder
                "pull" => Pull(arg),
                // Drags the selection onto a local folder's shell drop target, as dropping it on that folder would
                "dragto" => DragTo(arg),
                // min or restore the main window; minimized, it's inactive as when the user switches to File Explorer
                "window" => SetWindow(arg),
                // How many file descriptors the app's own clipboard or drag data holds; 0 while they're prepared
                "transfer" => (Data.CopyPaste.SelfTransfer?.FileGroup?.FileDescriptors.Count() ?? 0).ToString(),
                // Each device as name=its connection types
                "devices" => DescribeDevices(),
                // Gives keyboard focus to list, search, path or preview (the details pane's text editor)
                "focus" => Focus(arg),
                // Presses a gesture such as Ctrl+A at the keyboard focus; replies handled or unhandled
                "key" => PressKey(arg),
                // Opens the side pane in a SidePaneMode (details or preview), or closes it
                "pane" => SetPane(arg),
                // The open content dialog's title, or none
                "dialog" => DescribeDialog(),
                // Answers the open dialog with its primary button, or closes it as Cancel does
                "dialogaccept" => PressDialogButton(isPrimary: true),
                "dialogcancel" => PressDialogButton(isPrimary: false),
                // Answers the taken names dialog: Replace, SkipConflicts or PerFile
                "conflict" => PickConflictOption(arg),
                // Ends the inline edit in the list or the tree with this name, as Enter in its box does
                "commitname" => CommitName(arg),
                // Pushes a local file or folder into the open folder, as Push with it picked
                "push" => PushLocal(arg),
                // Installs a local package, and backs the selected apps up into a local folder, as after their pickers
                "pushpackages" => PushPackages(arg),
                "backup" => Backup(arg),
                // The file operations, as type:status:name separated by |
                "operations" => string.Join('|', Data.FileOpQ.Operations.Select(o => $"{o.OperationName}:{o.Status}:{o.FilePath?.FullName}")),
                // The log page: fill <count> adds entries, file <path> or file off switches writing to a file; else what it shows
                "log" => LogPage(arg),
                // What validating each operation showed, as validated:message separated by |
                "validations" => string.Join('|', Data.FileOpQ.Operations.Select(DescribeValidation)),
                // Compares the newest operation's files with their sources, as the Validate button
                "validate" => ValidateNewest(),
                // The status bar's thumbnail loading message, empty when nothing is loading
                "thumbprogress" => ThumbnailProgress.Current.Text,
                // Where keyboard focus is: dialog, rename, preview, search, path, list, or the focused element's type
                "focused" => DescribeFocus(),
                // Sets the thumbnail mode by ThumbnailMode name, as the Icons settings do
                "thumbsmode" => SetThumbsMode(arg),
                // What the preview pane shows: thumbsOff, photo, text, message <text> or none
                "preview" => ActivePage() is { } previewPage ? previewPage.DetailsPaneControl.DescribePreview() : "error: no explorer page",
                // The preview's thumbnails-off link, as clicking it
                "thumbsettings" => OpenThumbnailSettings(),
                // The shown page's type name, and on Settings the selected group; "page explorer" (or devices, settings...) shows that page
                "page" => string.IsNullOrEmpty(arg) ? DescribePage() : ShowPage(arg),
                // Selects settings group <n>, as clicking it in the groups list
                "settingsgroup" => SelectSettingsGroup(arg),
                // Searches the settings as the sorted list's search box, or "off" to leave it
                "settingssearch" => SearchSettings(arg),
                // Reads a setting by its property name, or sets it: "setting ShowExtensions False"
                "setting" => DebugSettings.Run(arg),
                // The menus and toolbar as shown, or runs an entry: "contextmenu New>Folder", "nodemenu /sdcard/DCIM :: Copy", "toolbar"
                "contextmenu" => DebugMenus.ContextMenu(arg),
                "nodemenu" => DebugMenus.NodeMenu(arg),
                "toolbar" => ActivePage() is { MainToolBar.ItemsSource: IEnumerable<IMenuItem> tools } ? DebugMenus.Toolbar(arg, tools) : "error: no toolbar",
                // The new-user help: "help guide [step] [connection]", "help step <step>", "help close", "help tour", "help tip", "help usb"
                "help" => Help(arg),
                // The mDNS card: its state, adb summary and whether the tips show; "mdns tips" opens or closes them, "mdns report" gives the diagnostics
                "mdns" => DescribeMdns(arg),
                // The adb in use as checked, and the version the settings' ADB group shows
                "adb" => $"{AdbState.Current.Status} {AdbState.Current.Version} {AdbState.Current.Path}",
                _ => $"error: unknown command {command}",
            });

            // One line per reply, whatever a name or message holds
            return result.ReplaceLineEndings(" ");
        }
        catch (Exception e)
        {
            return $"error: {e.Message}";
        }
    }

    private static string OpenDevice(string name)
    {
        var device = CoreData.Devices?.LogicalDeviceViewModels?.FirstOrDefault(d => d.Name == name || d.ID == name);
        if (device is null)
            return $"error: no device named {name}";

        DeviceHelper.OpenDevice(device);

        return "ok";
    }

    private static string DescribeMdns(string arg)
    {
        if (arg == "report")
            return WifiDiagnostics.GetReport(Data.MdnsService, Data.DevicesObject.HistoryDeviceViewModels.Count());

        if (arg == "tips")
            Data.MdnsService.ShowTips = !Data.MdnsService.ShowTips;

        return $"{Data.MdnsService.State} {Data.MdnsService.AdbSummary} tips={Data.MdnsService.ShowTips}";
    }

    private static string State()
    {
        var instance = Data.ActiveExplorerInstance;
        var actions = instance.FileList.Actions;
        var focused = App.Services.GetService<ExplorerTabsViewModel>()?.EnsureFocusedPane();

        return $"focusedIsActive={ReferenceEquals(focused, instance)} device={instance.EffectiveDevice?.Name} "
            + $"drives={instance.EffectiveDevice?.Drives.Count} location={instance.History.Current?.Location}:{instance.History.Current?.Path} "
            + $"driveView={actions.IsDriveViewVisible} explorer={actions.IsExplorerVisible} search={actions.IsSearchMode} listing={actions.ListingInProgress} "
            + $"selected={actions.SelectedItemsCount} items={instance.FileList.DirList?.FileList.Count} "
            + $"drive={instance.FileList.CurrentDrive?.Path}>{instance.FileList.CurrentDrive?.LinkTargetPath} "
            + $"first={instance.FileList.DirList?.FileList.FirstOrDefault()?.ParsedFullPath} "
            + $"windowActive={App.Current.MainWindow?.IsActive}";
    }

    private static string DescribeThumbnail(string name)
    {
        var instance = Data.ActiveExplorerInstance;
        var file = instance.FileList.DirList?.FileList.FirstOrDefault(f => f.FullName == name);
        if (file is null || instance.EffectiveDevice is not { } device)
            return $"error: no listed file {name}";

        var found = ThumbnailStore.Find(device, file);

        return $"initialized={ThumbnailStore.IsInitialized(device.SerialNumber)} id={found?.Info.Id} "
            + $"infoOnly={found?.Info.IsInfoOnly} local={found?.LocalFile} shown={file.IconViewModel.HasThumbnail}";
    }

    private static string SetView(string name)
    {
        if (!Enum.TryParse<ThumbnailSize>(name, true, out var size))
            return $"error: no view size {name}";

        if (!ThumbsSizeSelector.ThumbSizeItem.IsThumbSizeChangeAllowed())
            return "error: the view size can't change here";

        Data.ActiveExplorerInstance.CurrentThumbsSize = size;

        return "ok";
    }

    private static string ScrollList(string by)
    {
        if (Descendants(App.Current.MainWindow).OfType<Controls.ExplorerListHost>().FirstOrDefault(h => h.IsVisible)?.ActiveScrollViewer is not { } scroller)
            return "error: no list";

        scroller.ScrollToVerticalOffset(double.TryParse(by, out var pixels) ? scroller.VerticalOffset + pixels : 0);
        scroller.UpdateLayout();

        return FormattableString.Invariant($"{scroller.VerticalOffset:0} {scroller.ExtentHeight:0} {scroller.ViewportHeight:0}");
    }

    private static string Shot(string file)
    {
        var window = App.Current.MainWindow;
        window.UpdateLayout();

        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)(window.ActualWidth * dpi.DpiScaleX), (int)(window.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);

        bitmap.Render(window);

        // The tour's callout is a popup window, so it's drawn over the shot where it sits on screen
        if (window is MainWindow { OpenTourCallout: { IsVisible: true } callout }
            && PresentationSource.FromVisual(callout)?.RootVisual is FrameworkElement popupRoot)
        {
            // The popup's root, so the card's margin and shadow fit in the image
            popupRoot.UpdateLayout();

            var offset = popupRoot.PointToScreen(new()) - window.PointToScreen(new());
            var calloutBitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)(popupRoot.ActualWidth * dpi.DpiScaleX), (int)(popupRoot.ActualHeight * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);

            calloutBitmap.Render(popupRoot);

            var visual = new System.Windows.Media.DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawImage(bitmap, new(0, 0, window.ActualWidth, window.ActualHeight));
                context.DrawImage(calloutBitmap, new(offset.X / dpi.DpiScaleX, offset.Y / dpi.DpiScaleY, popupRoot.ActualWidth, popupRoot.ActualHeight));
            }

            bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                bitmap.PixelWidth, bitmap.PixelHeight, dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
        }

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));

        using var stream = File.Create(file);
        encoder.Save(stream);

        return "ok";
    }

    private static string Step(string direction)
    {
        if (!Enum.TryParse<Navigation.SpecialLocation>(direction, true, out var location)
            || location is not (Navigation.SpecialLocation.Back or Navigation.SpecialLocation.Forward or Navigation.SpecialLocation.Up))
            return $"error: no step {direction}";

        Data.RequestNavigation(new AdbLocation(location));

        return "ok";
    }

    private static string Select(string names)
    {
        var files = Data.ActiveExplorerInstance.FileList;
        if (files.Actions.IsAppDrive)
            return SelectPackages(names);

        if (files.DirList?.FileList is not { } list)
            return "error: nothing listed";

        var wanted = names.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var missing = wanted.Except(list.Select(f => f.FullName)).ToList();
        if (missing.Count > 0)
            return $"error: not listed: {string.Join('|', missing)}";

        foreach (var file in list)
        {
            file.IsSelected = wanted.Contains(file.FullName);
        }

        // The view's own selection too, which rename and the row keys read
        if (ActivePage()?.ExplorerList.ActiveView is { } view)
        {
            var chosen = list.Where(f => f.IsSelected).ToList();

            if (view is System.Windows.Controls.Primitives.MultiSelector grid)
            {
                grid.UnselectAll();
                chosen.ForEach(f => grid.SelectedItems.Add(f));
            }
            else if (view is ListBox box)
            {
                box.UnselectAll();
                chosen.ForEach(f => box.SelectedItems.Add(f));
            }
        }

        files.SelectedFiles = list.Where(f => f.IsSelected).ToList();
        files.Actions.SelectedItemsCount = files.SelectedFiles.Count();
        FileActionLogic.UpdateFileActions(files);

        return "ok";
    }

    // In the view, whose selection handler sets the rest
    private static string SelectPackages(string names)
    {
        if (ActivePage()?.ExplorerList.ActiveView is not { } view)
            return "error: no list";

        var wanted = names.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var chosen = view.Items.OfType<Package>().Where(p => wanted.Contains(p.Name)).ToList();
        if (chosen.Count < wanted.Length)
            return "error: not listed";

        var selected = view is ListBox box ? box.SelectedItems : ((System.Windows.Controls.Primitives.MultiSelector)view).SelectedItems;
        selected.Clear();
        chosen.ForEach(p => selected.Add(p));

        return "ok";
    }

    internal static string EnabledActions(FileActionsEnableBase actions)
        => string.Join(' ', typeof(FileActionsEnableBase).GetProperties()
            .Where(p => p.PropertyType == typeof(bool) && p.GetValue(actions) is true)
            .Select(p => p.Name)
            .Order());

    private static string Search(string text)
    {
        Data.Settings.SearchBox = SearchBoxMode.AllSubfolders;
        Data.ActiveExplorerInstance.FileList.Actions.ExplorerFilter = text;
        Data.RaiseRunExplorerSearch();

        return "ok";
    }

    private static string Pull(string folder)
    {
        if (!Directory.Exists(folder))
            return $"error: no folder {folder}";

        if (!Data.SelectedFiles.Any() && !Data.SelectedPackages.Any())
            return "error: nothing selected";

        FileActionLogic.PullFiles(folder);

        return "ok";
    }

    /// <summary>
    /// The OLE drag loop needs the mouse, so this calls the folder's drop target as that loop would.
    /// The drop source's feedback (cursor, Esc) isn't exercised.
    /// </summary>
    private static string DragTo(string folder)
    {
        if (!Directory.Exists(folder))
            return $"error: no folder {folder}";

        if (!Data.SelectedFiles.Any())
            return "error: nothing selected";

        var vfdo = AdbDataObject.PrepareTransfer(Data.SelectedFiles.ToList(), DragDropEffects.None);
        if (vfdo is null)
            return "error: no device";

        Data.CopyPaste.BeginSelfDrag();
        Data.CopyPaste.UpdateSelfVFDO(true);

        // A user's drag takes longer than preparing the descriptors; pump, as their preparation ends on this thread
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (vfdo.FileGroup?.FileDescriptors.Any() != true && DateTime.UtcNow < deadline)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            App.AppDispatcher!.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => frame.Continue = false);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Thread.Sleep(50);
        }

        using Vanara.Windows.Shell.ShellItem item = new(folder);
        // BHID_SFUIObject, which Vanara's GetHandler doesn't allow for IDropTarget
        Guid sfUIObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
        item.IShellItem.BindToHandler(null, sfUIObject, typeof(Vanara.PInvoke.Ole32.IDropTarget).GUID, out var handler).ThrowIfFailed();
        var target = (Vanara.PInvoke.Ole32.IDropTarget)handler!;
        var dataObject = (System.Runtime.InteropServices.ComTypes.IDataObject)vfdo;
        var buttons = Vanara.PInvoke.MouseButtonState.MK_LBUTTON;
        Vanara.PInvoke.POINT point = new(0, 0);
        var effect = Vanara.PInvoke.Ole32.DROPEFFECT.DROPEFFECT_COPY | Vanara.PInvoke.Ole32.DROPEFFECT.DROPEFFECT_MOVE;

        // DoDragDrop sets this for the whole loop
        vfdo.SetData(ShellClipboardFormat.CFSTR_INDRAGLOOP, BitConverter.GetBytes(1));
        try
        {
            target.DragEnter(dataObject, buttons, point, ref effect).ThrowIfFailed();
            target.DragOver(buttons, point, ref effect).ThrowIfFailed();

            // As the drop source's feedback keeps one effect, preferring Copy
            effect = Vanara.PInvoke.Ole32.DROPEFFECT.DROPEFFECT_COPY;
            vfdo.CurrentEffect = DragDropEffects.Copy;
            target.Drop(dataObject, 0, point, ref effect).ThrowIfFailed();
        }
        finally
        {
            vfdo.SetData(ShellClipboardFormat.CFSTR_INDRAGLOOP, BitConverter.GetBytes(0));
            Data.CopyPaste.DragStatus = CopyPasteService.DragState.None;

            // As the list does on the mouse's next move
            Data.CopyPaste.ClearDrag();
        }

        return $"ok effect={effect}";
    }

    private static System.Windows.Interop.HwndSource? _otherWindow;

    private static string SetWindow(string state)
    {
        var window = App.Current.MainWindow;
        switch (state)
        {
            case "min":
                window.WindowState = WindowState.Minimized;

                // A hidden desktop has no other window to activate, and leaves a minimized one active
                _otherWindow ??= new(new System.Windows.Interop.HwndSourceParameters("Other window", 100, 100));
                Vanara.PInvoke.User32.SetActiveWindow(_otherWindow.Handle);
                break;
            case "restore":
                _otherWindow?.Dispose();
                _otherWindow = null;
                window.WindowState = WindowState.Normal;
                window.Activate();
                break;
            default:
                return $"error: unknown window state {state}";
        }

        return "ok";
    }

    private static string DescribeDevices()
        => string.Join(';', CoreData.Devices?.LogicalDeviceViewModels?
            .Select(d => $"{d.Name}={string.Join(',', d.Connections.Select(c => $"{c.Type}:{c.Status}").Order())}") ?? []);

    private static Views.Pages.ExplorerPageContent? ActivePage()
        => Descendants(App.Current.MainWindow).OfType<Views.Pages.ExplorerPageContent>()
            .FirstOrDefault(p => p.IsVisible && ReferenceEquals(p.Instance, Data.ActiveExplorerInstance));

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;

            foreach (var below in Descendants(child))
                yield return below;
        }
    }

    // Debug only: the page keeps these private
    private static object? Member(object owner, string name)
        => owner.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(owner)
            ?? owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(owner);

    private static string Focus(string target)
    {
        if (ActivePage() is not { } page)
            return "error: no explorer page";

        object? element = target switch
        {
            "list" => Member(page.ExplorerList, "ActiveView"),
            "search" => Member(page, "SearchBox"),
            "path" => Member(page, "NavigationBox"),
            "preview" => Member(page.DetailsPaneControl, "EditorTextBox"),
            _ => null,
        };

        if (element is not UIElement control)
            return $"error: no focus target {target}";

        // Tests run the app on a desktop of its own, where activating it takes nothing from the user
        App.Current.MainWindow.Activate();

        // A click on the selected item puts focus in its row, where the row keys are handled;
        // in the editor a click puts it in the text area
        if (target == "list" && control is System.Windows.Controls.Primitives.Selector { SelectedItem: { } selected } view
            && view.ItemContainerGenerator.ContainerFromItem(selected) is UIElement container)
        {
            control = Descendants(container).OfType<UIElement>().FirstOrDefault(c => c.Focusable && c.IsVisible) ?? container;
        }
        else if (target == "preview")
        {
            if (Member(control, "EditorTextBox") is not ICSharpCode.AvalonEdit.TextEditor { TextArea: { IsVisible: true } area })
                return "error: the preview editor isn't shown";

            control = area;
        }
        else if (control is Control { IsTabStop: false } || !control.Focusable)
            control = Descendants(control).OfType<UIElement>().FirstOrDefault(c => c.Focusable && c.IsVisible) ?? control;

        Keyboard.Focus(control);

        return control.IsKeyboardFocusWithin
            ? "ok"
            : $"error: {target} didn't take focus ({Keyboard.FocusedElement?.GetType().Name}; window active={App.Current.MainWindow.IsActive})";
    }

    private static string PressKey(string gesture)
    {
        var parts = gesture.Split('+');
        if (!Enum.TryParse<Key>(parts[^1], true, out var key))
            return $"error: no key {parts[^1]}";

        var state = new byte[256];
        GetKeyboardState(state);
        var pressed = (byte[])state.Clone();

        foreach (var modifier in parts[..^1])
        {
            int[] keys = modifier.ToLowerInvariant() switch
            {
                "ctrl" => [0x11, 0xA2],
                "alt" => [0x12, 0xA4],
                "shift" => [0x10, 0xA0],
                _ => [],
            };

            if (keys.Length == 0)
                return $"error: no modifier {modifier}";

            foreach (var vk in keys)
            {
                pressed[vk] = 0x80;
            }
        }

        var target = Keyboard.FocusedElement as UIElement ?? App.Current.MainWindow;
        var source = PresentationSource.FromVisual(App.Current.MainWindow);
        var isAlt = parts[..^1].Any(m => m.Equals("alt", StringComparison.OrdinalIgnoreCase));

        // Only this thread's key state changes: Keyboard.Modifiers reads it, the user's keyboard is untouched
        SetKeyboardState(pressed);

        try
        {
            // Through the input pipeline, as a real key: it raises KeyDown after the preview, and runs access keys and command bindings
            var preview = KeyArgs(source, key, isAlt, Keyboard.PreviewKeyDownEvent, target);
            InputManager.Current.ProcessInput(preview);

            return $"sent at={target.GetType().Name}";
        }
        finally
        {
            SetKeyboardState(state);
        }
    }

    /// <summary>A key event as WPF raises it from Win32; with Alt it's a system key, as WM_SYSKEYDOWN makes it.</summary>
    private static KeyEventArgs KeyArgs(PresentationSource source, Key key, bool isAlt, RoutedEvent routedEvent, UIElement target)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = routedEvent, Source = target };

        if (isAlt)
            typeof(KeyEventArgs).GetMethod("MarkSystem", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(args, null);

        return args;
    }

    private static Wpf.Ui.Controls.ContentDialog? OpenDialog()
        => App.Services.GetRequiredService<Wpf.Ui.IContentDialogService>().GetDialogHostEx()?.Content as Wpf.Ui.Controls.ContentDialog
            ?? Descendants(App.Current.MainWindow).OfType<Wpf.Ui.Controls.ContentDialog>().FirstOrDefault(d => d.IsVisible);

    private static string SetThumbsMode(string name)
    {
        if (!Enum.TryParse<AppSettings.ThumbnailMode>(name, true, out var mode))
            return $"error: no thumbnail mode {name}";

        Data.Settings.ThumbsMode = mode;

        return "ok";
    }

    private static string OpenThumbnailSettings()
    {
        DetailsPane.OpenThumbnailSettings();

        return "ok";
    }

    private static string ShowPage(string name)
    {
        var page = typeof(Views.Pages.ExplorerPage).Assembly.GetType($"{typeof(Views.Pages.ExplorerPage).Namespace}.{name}Page", false, true);
        if (page is null)
            return $"error: no page {name}";

        Data.CurrentPage.Value = page;

        return "ok";
    }

    private static string Help(string arg)
    {
        var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var panel = OpenDialog()?.Content as SetupGuidePanel;

        switch (parts.FirstOrDefault())
        {
            case "guide":
                SetupStep? step = parts.Length > 1 ? Enum.Parse<SetupStep>(parts[1], true) : null;
                var connection = parts.Length > 2 ? Enum.Parse<SetupConnection>(parts[2], true) : SetupConnection.Both;
                NewUserHelp.ShowSetupGuide(step, connection);
                return "ok";

            case "step" when panel is not null:
                if (parts.Length > 1)
                    panel.ShowStep(Enum.Parse<SetupStep>(parts[1], true));

                return panel.CurrentStep.ToString();

            case "close" when OpenDialog() is { } dialog:
                dialog.Hide();
                return "ok";

            case "tour":
                NewUserHelp.StartTour();
                return ((MainWindow)App.Current.MainWindow).TourStopTitle ?? "none";

            case "tournext":
                ((MainWindow)App.Current.MainWindow).NextTourStop();
                return ((MainWindow)App.Current.MainWindow).TourStopTitle ?? "none";

            case "tip":
                return App.Services.GetService<DevicesViewModel>()?.Help.Tip?.ToString() ?? "none";

            case "usb":
                var unlisted = UsbPhoneWatcher.Instance.Phone is { } phone ? $"{phone.Maker} {phone.Problem}" : "none";
                return $"unlisted={unlisted} plugged={UsbPhoneWatcher.Instance.PluggedInMaker?.ToString() ?? "none"}";

            default:
                return $"error: help {arg}";
        }
    }

    private static string SelectSettingsGroup(string index)
    {
        if (App.Services.GetService<SettingsViewModel>() is not { } settings)
            return "error: no settings";

        var groups = UISettings.SettingsList.OfType<SettingsGroup>().ToList();
        if (!int.TryParse(index, out var n) || n < 0 || n >= groups.Count)
            return $"error: no group {index}";

        settings.SortedView = false;
        settings.SelectedGroup = groups[n];

        return groups[n].Name;
    }

    private static string SearchSettings(string query)
    {
        if (App.Services.GetService<SettingsViewModel>() is not { } settings)
            return "error: no settings";

        if (query == "off")
        {
            settings.SearchText = "";
            settings.SortedView = false;

            return "ok";
        }

        settings.SortedView = true;
        settings.SearchText = query;

        return string.Join('|', settings.SortedSettings.Cast<AbstractSetting>().Select(s => s.Description));
    }

    private static string DescribeValidation(FileOperation operation)
    {
        var message = operation.StatusInfo switch
        {
            CompletedShellProgressViewModel completed => completed.Message,
            FailedOpProgressViewModel failed => failed.Error,
            _ => "",
        };

        return $"{operation.IsValidated}:{message}";
    }

    private static string ValidateNewest()
    {
        if (Data.FileOpQ.Operations.LastOrDefault() is not { } operation)
            return "error: no operations";

        if (!operation.ValidationAllowed)
            return "disabled";

        _ = operation.Validate();

        return "ok";
    }

    private static string DescribePage()
    {
        var page = Data.CurrentPage.Value?.Name;
        if (Data.CurrentPage.Value != typeof(Views.Pages.SettingsPage))
            return $"{page}";

        var settings = App.Services.GetService<SettingsViewModel>();

        return $"{page} group={settings?.SelectedGroup?.Name} sorted={settings?.SortedView}";
    }

    private static string SetPane(string state)
    {
        if (ActivePage() is not { } page)
            return "error: no explorer page";

        if (state == "close")
        {
            page.DetailsPaneControl.IsOpen = false;
            return "ok";
        }

        if (!Enum.TryParse<SidePaneMode>(state, true, out var mode))
            return $"error: no pane mode {state}";

        // As the pane's own toggle: navigating re-applies the setting, so a mode set on the pane alone wouldn't last
        Data.Settings.SidePane = mode;
        page.DetailsPaneControl.Mode = mode;
        page.DetailsPaneControl.IsOpen = true;

        return "ok";
    }

    private static string DescribeFocus()
    {
        if (Keyboard.FocusedElement is not DependencyObject focused)
            return "none";

        bool Within(object? owner) => owner is DependencyObject root && (ReferenceEquals(root, focused) || Descendants(root).Contains(focused));

        var page = ActivePage();
        if (OpenDialog() is { } dialog && Within(dialog))
            return "dialog";

        if (page is null)
            return focused.GetType().Name;

        if (focused is TextBox && Within(page.ExplorerList))
            return "rename";

        if (Within(Member(page.DetailsPaneControl, "EditorTextBox")))
            return "preview";

        if (Within(Member(page, "SearchBox")))
            return "search";

        if (Within(Member(page, "NavigationBox")))
            return "path";

        return Within(page.ExplorerList) ? "list" : focused.GetType().Name;
    }

    private static string DescribeDialog()
    {
        var dialog = OpenDialog();

        return dialog is null ? "none" : $"{dialog.Title}";
    }

    private static string LogPage(string arg)
    {
        var (command, value) = arg.Split(' ', 2) is [var first, var second] ? (first, second) : (arg, "");
        switch (command)
        {
            case "":
                return Descendants(App.Current.MainWindow).OfType<Views.Pages.LogPageContent>().FirstOrDefault(p => p.IsVisible)?.Describe()
                    ?? "error: no log page";

            case "fill":
                var started = Data.CommandLog.Count;
                _ = Task.Run(() =>
                {
                    for (var i = 1; i <= int.Parse(value); i++)
                        Data.CommandLog.Add(new($"entry {started + i} {new string('x', i % 200)}"));
                });
                return "ok";

            case "file" when value is "off":
                CoreData.LogFile.Stop();
                return "ok";

            case "file":
                FileActionLogic.StartLogFile(value);
                return "ok";

            default:
                return $"error: no {command}";
        }
    }

    private static string PressDialogButton(bool isPrimary)
    {
        if (OpenDialog() is not { } dialog)
            return "error: no dialog";

        dialog.Hide(isPrimary ? Wpf.Ui.Controls.ContentDialogResult.Primary : Wpf.Ui.Controls.ContentDialogResult.None);

        return "ok";
    }

    private static string PickConflictOption(string option)
    {
        if (OpenDialog() is not { } dialog || Descendants(dialog).OfType<Controls.ConflictResolutionPanel>().FirstOrDefault() is not { } panel)
            return "error: no conflict dialog";

        if (!Enum.TryParse<MergeConflicts.ConflictResolution>(option, ignoreCase: true, out var choice))
            return $"error: no option {option}";

        panel.Pick(choice);

        return "ok";
    }

    private static string CommitName(string name)
    {
        var box = Descendants(App.Current.MainWindow).OfType<TextBox>()
            .FirstOrDefault(b => b.IsVisible && b.DataContext is FileClass or NavigationTreeNode { IsInEditMode: true });
        if (box is null)
            return "error: nothing is being named";

        Keyboard.Focus(box);
        box.Text = name;

        return PressKey("Return");
    }

    private static string PushLocal(string path)
    {
        CopyPasteService.VerifyAndPush(FileActionRules.PasteTarget([.. Data.SelectedFiles], Data.CurrentPath, Data.ActiveExplorerInstance.EffectiveDevice?.ID ?? ""), [Vanara.Windows.Shell.ShellItem.Open(path)]);

        return "ok";
    }

    private static string PushPackages(string path)
    {
        if (Data.ActiveExplorerInstance.EffectiveDevice is not { } device)
            return "error: no device";

        ShellFileOperation.PushPackages(device, [Vanara.Windows.Shell.ShellItem.Open(path)], App.AppDispatcher);

        return "ok";
    }

    private static string Backup(string folder)
    {
        if (Data.ActiveExplorerInstance.EffectiveDevice is not { } device)
            return "error: no device";

        ShellFileOperation.BackupPackages(device, Data.SelectedPackages.ToList(), folder, App.AppDispatcher);

        return "ok";
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState(byte[] state);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] state);

    private static string Navigate(string path)
    {
        var isArchive = false;
        if (Data.ActiveExplorerInstance.EffectiveDevice is { } device)
        {
            path = ArchiveFormats.ResolveTypedPath(path, device.ID);
            isArchive = ArchivePath.IsArchivePath(path, device.ID);
        }

        var location = new AdbLocation(path);

        // The explorer drops a path that fails this check without a word
        if (!isArchive && location.Location is Navigation.SpecialLocation.None && !path.StartsWith('[') && FolderHelper.FolderExists(path, Data.ActiveExplorerInstance.EffectiveDevice) is null)
            return $"error: {path} isn't a folder on {Data.ActiveExplorerInstance.EffectiveDevice?.ID}";

        Data.RequestNavigation(location);

        return "ok";
    }
}
#endif

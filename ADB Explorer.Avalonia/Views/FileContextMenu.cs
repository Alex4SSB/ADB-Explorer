using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Ic = ADB_Explorer.Models.Icons.AppIcon;
using R = ADB_Explorer.Strings.Resources;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>
/// The file list's context menu in the Windows app's order (ExplorerContextMenu): only the items that apply to
/// the selection show, separators only between visible groups, and a placeholder when nothing applies.
/// Items this app can't do yet still show where the Windows app would; they do nothing for now.
/// </summary>
public static class FileContextMenu
{
    private const double IconSize = 16;

    /// <summary>For the menu being filled.</summary>
    private static bool _showGestures = true;

    /// <summary>An icon wider than the menu's icon slot, drawn at full size over the gap before the text (App.axaml).</summary>
    private const string WideIcon = "wideIcon";

    /// <summary>An item that opens a dialog first ends in "…".</summary>
    private static string Dialog(string header, bool opensDialog = true) => opensDialog ? $"{header}…" : header;

    /// <param name="AccentFormat">The format <paramref name="Header"/> is made from, whose "{0}" is accented.</param>
    private sealed record Entry(string Header, Control? Icon, Action? Run, string? Gesture = null, IReadOnlyList<object>? Children = null, bool IsChecked = false, string? AccentFormat = null);

    /// <param name="isTreeMenu">The tree's menu shows no shortcuts and no empty placeholder, as in the Windows app.</param>
    public static void Fill(MenuFlyout flyout, MainViewModel vm, bool isTreeMenu = false)
    {
        _showGestures = !isTreeMenu;
        flyout.Items.Clear();

        // Sort and view are the list's own, as in the Windows app: a tree node's or drive card's menu has none
        List<List<Entry>> groups = [isTreeMenu ? [] : Sorting(vm), Opening(vm), Transfers(vm), New(vm), Clipboard(vm), Archive(vm), ItemActions(vm), Package(vm), Deleting(vm)];
        var visible = groups.Where(g => g.Count > 0).ToList();

        for (var i = 0; i < visible.Count; i++)
        {
            if (i > 0)
                flyout.Items.Add(new Separator());

            foreach (var entry in visible[i])
            {
                flyout.Items.Add(Item(entry));
            }
        }

        // The Windows app's empty placeholder
        if (visible.Count == 0 && !isTreeMenu)
            flyout.Items.Add(Item(new(R.S_MENU_EMPTY, AppIcon(Ic.Subtract), null)));
    }

    /// <summary>A device node's menu, as the Windows app's DeviceContextMenu: only what's enabled shows.</summary>
    /// <returns>False when nothing applies, so no menu opens.</returns>
    public static bool FillDevice(MenuFlyout flyout, LogicalDeviceViewModel device, Action open)
    {
        _showGestures = false;
        flyout.Items.Clear();

        static Entry? Enabled(string header, Control? icon, BaseAction action)
            => action.IsEnabled ? new(header, icon, action.Execute) : null;

        var canOpen = device.Status is DeviceStatus.Ok && device.Type is not DeviceType.Sideload;
        List<Entry?> opening =
        [
            canOpen ? new(R.S_OPEN_IN_NEW_TAB, Composed(ComposedIcons.OpenInNewTab), open) : null,
            Enabled(device.OpenInExplorerCommand.Description, Composed(ComposedIcons.FolderOpen), device.OpenInExplorerCommand),
        ];

        var toggleRoot = device.Root is RootStatus.Enabled ? R.S_BUTTON_DISABLE : R.S_BUTTON_ENABLE;
        Entry? root = null;
        if (canOpen)
            root = new(string.Format(R.S_ROOT_STATUS_TITLE, device.RootString), AppIcon(Ic.Admin), null, Children: [.. new[] { Enabled(toggleRoot, null, device.ToggleRootCommand) }.OfType<Entry>().Select(e => (object)e)]);

        Entry? reboot = null;
        if (device.Status is DeviceStatus.Ok)
            reboot = new(R.S_DEVICE_REBOOT_TITLE, AppIcon(Ic.ArrowCounterclockwise), null, Children: [.. device.RebootCommands.Select(c => Enabled(c.Description, null, c)).OfType<Entry>().Select(e => (object)e)]);

        List<Entry?> device_ =
        [
            root,
            reboot,
            Enabled(device.RemoveCommand.Description, AppIcon(Ic.Dismiss), device.RemoveCommand),
            Enabled(R.S_REBOOT_SIDELOAD, AppIcon(Ic.Firmware), device.SideloadCommand),
        ];

        var visible = new[] { opening, device_ }
            .Select(g => g.OfType<Entry>().Where(e => e.Run is not null || e.Children is { Count: > 0 }).ToList())
            .Where(g => g.Count > 0)
            .ToList();

        for (var i = 0; i < visible.Count; i++)
        {
            if (i > 0)
                flyout.Items.Add(new Separator());

            foreach (var entry in visible[i])
            {
                flyout.Items.Add(Item(entry));
            }
        }

        return visible.Count > 0;
    }

    private static List<Entry> Sorting(MainViewModel vm)
    {
        if (!vm.Pane.Actions.IsContextSortViewEnabled)
            return [];

        Entry SortBy(string name, SortColumn column) => new(name, null, () => vm.Pane.SortByColumn(column, vm.Pane.SortDescending), IsChecked: vm.Pane.SortColumn == column);
        Entry SortIn(string name, bool descending) => new(name, null, () => vm.Pane.SortByColumn(vm.Pane.SortColumn, descending), IsChecked: vm.Pane.SortDescending == descending);

        Entry SizeOf(string name, ThumbnailSize size)
            => new(name, ExplorerIcons.ThumbSize(size), vm.Pane.CanChangeViewSize ? () => vm.Pane.SetViewSizeCommand.Execute(size) : null, IsChecked: vm.Pane.ThumbsSize == size);

        return
        [
            new(R.S_SORT, ExplorerIcons.SortDirection(vm.Pane.SortDescending), null, Children:
            [
                SortBy(R.S_COLUMN_NAME, SortColumn.Name),
                SortBy(R.S_COLUMN_DATE_MODIFIED, SortColumn.Modified),
                SortBy(R.S_COLUMN_SIZE, SortColumn.Size),
                SortBy(R.S_COLUMN_TYPE, SortColumn.Type),
                new Separator(),
                SortIn(R.S_SORT_ASCENDING, false),
                SortIn(R.S_SORT_DESCENDING, true),
            ]),
            new(R.S_THUMBSIZE_TITLE, ExplorerIcons.ThumbSize(vm.Pane.ThumbsSize), null, Children:
            [
                SizeOf(R.S_THUMBSIZE_XL, ThumbnailSize.ExtraLarge),
                SizeOf(R.S_THUMBSIZE_LARGE, ThumbnailSize.Large),
                SizeOf(R.S_THUMBSIZE_MEDIUM, ThumbnailSize.Medium),
                SizeOf(R.S_THUMBSIZE_DETAILS, ThumbnailSize.Disabled),
                SizeOf(R.S_THUMBSIZE_CONTENT, ThumbnailSize.Content),
            ]),
        ];
    }

    private static List<Entry> Opening(MainViewModel vm)
    {
        if (vm.Pane.ActionItems is not [{ IsFolderLike: true } folder])
            return [];

        return
        [
            new(R.S_OPEN_FOLDER, Composed(ComposedIcons.FolderOpen), () => vm.Pane.Open(folder), "Enter"),
            new(R.S_OPEN_IN_NEW_TAB, Composed(ComposedIcons.OpenInNewTab), () => vm.OpenInNewTab(folder.FullPath)),
        ];
    }

    private static List<Entry> Transfers(MainViewModel vm)
    {
        // Filled while the menu's target is the action scope, so a tree node's menu names that node
        var actions = vm.Pane.Actions;
        List<Entry> entries = [];
        if (vm.Pane.ActionItems.Count > 0 && actions.PullEnabled)
            entries.Add(new(Dialog(actions.PullDescription.Value), TransferIcon(pull: true), () => vm.Pane.PullCommand.Execute(null), "Alt+C", AccentFormat: R.S_PULL_ITEMS));

        if (actions.ContextPushEnabled)
        {
            entries.Add(new(actions.PushDescription.Value, TransferIcon(pull: false), null, Children:
            [
                new Entry(Dialog(R.S_MENU_FOLDERS), AppIcon(Ic.Folder), () => vm.Pane.PushFoldersCommand.Execute(null)),
                new Entry(Dialog(R.S_MENU_FILES), AppIcon(Ic.Document), () => vm.Pane.PushFilesCommand.Execute(null), "Alt+V"),
            ], AccentFormat: R.S_PUSH_TO));
        }

        return entries;
    }

    private static List<Entry> New(MainViewModel vm)
    {
        if (!vm.Pane.Actions.ContextNewEnabled)
            return [];

        return
        [
            new(R.S_MENU_NEW, Composed(ComposedIcons.AddCircle), null, Children:
            [
                new Entry(R.S_MENU_FOLDER, AppIcon(Ic.Folder), () => vm.Pane.NewFolderCommand.Execute(null)),
                new Entry(R.S_MENU_FILE, AppIcon(Ic.Document), () => vm.Pane.NewFileCommand.Execute(null)),
                .. (IEnumerable<object>)(vm.Pane.CanCompress
                    ? [new Separator(), new Entry(R.S_MENU_ARCHIVE, Composed(ComposedIcons.Zip), null, Children: TarFormats(vm, withSelection: false))]
                    : []),
            ]),
        ];
    }

    private static List<Entry> Clipboard(MainViewModel vm)
    {
        List<Entry> entries = [];

        if (vm.Pane.CutCommand.CanExecute(null))
            entries.Add(new(R.S_MENU_CUT, Composed(ComposedIcons.Cut), () => vm.Pane.CutCommand.Execute(null), "Ctrl+X"));

        if (vm.Pane.CopyCommand.CanExecute(null))
            entries.Add(new(R.S_MENU_COPY, Composed(ComposedIcons.Copy), () => vm.Pane.CopyCommand.Execute(null), "Ctrl+C"));

        if (vm.Pane.Actions.IsCopyLinkEnabled)
            entries.Add(new(R.S_MENU_COPY_LINK, Composed(ComposedIcons.DocumentLink), () => vm.Pane.CopyLinkCommand.Execute(null), "Ctrl+Shift+L"));

        if (vm.Pane.Actions.IsCopyAsImageEnabled)
            entries.Add(new(R.S_MENU_COPY_AS_IMAGE, Composed(ComposedIcons.ClipboardImage), () => vm.Pane.CopyAsImageCommand.Execute(null)));

        if (vm.Pane.PasteCommand.CanExecute(null))
        {
            var clipboard = vm.CopyPaste;
            var count = clipboard.Files.Length;
            var paste = clipboard.IsCut ? Strings.Plurals.PasteCutItems(count) : Strings.Plurals.PasteCopiedItems(count);
            entries.Add(new(paste, Composed(ComposedIcons.Paste), () => vm.Pane.PasteCommand.Execute(null), "Ctrl+V"));

            if (vm.Pane.CanPasteLink())
                entries.Add(new(R.S_MENU_PASTE_LINK, Composed(ComposedIcons.DocumentLink), () => vm.Pane.PasteLinkCommand.Execute(null), "Ctrl+L"));
        }

        return entries;
    }

    private static List<Entry> Archive(MainViewModel vm)
    {
        List<Entry> entries = [];
        var selection = vm.Pane.ActionItems.ToList();

        if (vm.Pane.SelectedArchive is not null)
        {
            entries.Add(new(R.S_MENU_COPY_CONTENTS, Composed(ComposedIcons.CopyArrowRight), () => vm.Pane.CopyArchiveContentsCommand.Execute(null)));
            if (!DrivePaths.GetRestrictions(vm.Pane.ActionFolder, vm.Pane.ActionDevice).ReadOnly)
                entries.Add(new(R.S_MENU_EXTRACT_HERE, Composed(ComposedIcons.FolderArrowRight), () => vm.Pane.ExtractArchiveHereCommand.Execute(null)));
        }

        if (selection.Count > 0 && vm.Pane.CanCompress)
            entries.Add(new(R.S_MENU_COMPRESS_TO, Composed(ComposedIcons.Zip), null, Children: TarFormats(vm, withSelection: true)));

        return entries;
    }

    private static List<Entry> ItemActions(MainViewModel vm)
    {
        List<Entry> entries = [];
        var selection = vm.Pane.ActionItems.ToList();

        if (vm.Pane.RenameCommand.CanExecute(null))
            entries.Add(new(R.S_MENU_RENAME, Composed(ComposedIcons.RenameA), () => vm.Pane.RenameCommand.Execute(null), "F2"));

        // A search result opens its folder with it selected
        if (vm.Pane.Actions.IsOpenItemLocationEnabled && selection is [FileItem result])
            entries.Add(new(R.S_MENU_OPEN_LOCATION, Composed(ComposedIcons.FolderOpen), () => vm.Pane.OpenItemLocation(result)));

        if (vm.Pane.Actions.IsFollowLinkEnabled)
            entries.Add(new(R.S_MENU_OPEN_LOCATION, Composed(ComposedIcons.FolderOpen), () => vm.Pane.FollowLinkCommand.Execute(null), "Shift+Enter"));

        if (vm.Pane.OpenApkLocationCommand.CanExecute(null))
            entries.Add(new(R.S_MENU_OPEN_LOCATION, Composed(ComposedIcons.FolderOpen), () => vm.Pane.OpenApkLocationCommand.Execute(null), "Enter"));

        // In the Apps drive this copies the package id, named by the shared rules
        var copyPathHeader = vm.Pane.IsAppDrive ? vm.Pane.Actions.CopyPathDescription.Value : R.S_COPY_PATH;
        if (vm.Pane.Actions.IsCopyItemPathEnabled)
            entries.Add(new(copyPathHeader, Composed(PlatformIcons.ItemPath), () => vm.Pane.CopyItemPathCommand.Execute(null), "Ctrl+Shift+C"));

        if (selection is [{ IsFolderLike: true } folder] && vm.Pane.CanSaveLocation && vm.Pane.ActionDevice is { } device)
        {
            var key = device.SavedLocationsKey;
            var saved = CoreData.Settings.SavedLocations.FirstOrDefault(e => e.DeviceId == key && e.Path == folder.FullPath);
            if (saved is null)
                entries.Add(new(R.S_MENU_ADD_SAVED_LOCATION, AppIcon(Ic.Star), () => CoreData.Settings.SavedLocations.Add(new(key, folder.FullPath))));
            else
                entries.Add(new(R.S_MENU_REMOVE_SAVED_LOCATION, AppIcon(Ic.StarOffFilled), () => CoreData.Settings.SavedLocations.Remove(saved)));
        }

        if (vm.Pane.Actions.UpdateModifiedEnabled)
            entries.Add(new(R.S_MENU_UPDATE_MODIFIED, AppIcon(Ic.Calendar), () => vm.Pane.UpdateModifiedCommand.Execute(null)));

        return entries;
    }

    private static List<Entry> Package(MainViewModel vm)
    {
        // The Apps drive's own: uninstall the selected apps, or install more when none is selected
        if (vm.Pane.IsAppDrive)
        {
            if (vm.Pane.Actions.UninstallPackageEnabled)
            {
                List<Entry> entries = [];
                if (vm.Pane.BackupPackagesCommand.CanExecute(null))
                    entries.Add(new(Dialog(R.S_MENU_BACKUP_PACKAGE), Composed(ComposedIcons.Zip), () => vm.Pane.BackupPackagesCommand.Execute(null)));

                entries.Add(new(Dialog(R.S_UNINSTALL), Composed(ComposedIcons.Uninstall), () => vm.Pane.UninstallPackagesCommand.Execute(null)));
                if (vm.Pane.SearchApkOnWebCommand.CanExecute(null))
                    entries.Add(new(R.S_MENU_SEARCH_WEB, Composed(ComposedIcons.GlobeSearch), () => vm.Pane.SearchApkOnWebCommand.Execute(null), "Ctrl+O"));

                return entries;
            }

            if (vm.Pane.Actions.ContextPushPackagesEnabled)
                return [new(Dialog(R.S_PUSH_PKG), Composed(ComposedIcons.Install), () => vm.Pane.PushPackagesCommand.Execute(null))];

            return [];
        }

        if (!vm.Pane.Actions.PackageActionsEnabled)
            return [];

        List<Entry> children = [];
        if (vm.Pane.InstallPackagesCommand.CanExecute(null))
            children.Add(new(R.S_MENU_INSTALL, Composed(ComposedIcons.Install), () => vm.Pane.InstallPackagesCommand.Execute(null), "Shift+F10"));

        if (vm.Pane.UninstallPackagesCommand.CanExecute(null))
            children.Add(new(Dialog(R.S_UNINSTALL), Composed(ComposedIcons.Uninstall), () => vm.Pane.UninstallPackagesCommand.Execute(null)));

        if (children.Count == 0)
            return [];

        return [new(R.S_MENU_PACKAGE, new VectorIconView { Icon = VectorIcons.Box, Size = IconSize }, null, Children: children)];
    }

    private static List<Entry> Deleting(MainViewModel vm)
    {
        List<Entry> entries = [];
        if (vm.Pane.RestoreCommand.CanExecute(null))
            entries.Add(new(R.S_RESTORE_ACTION, Composed(ComposedIcons.Restore), () => vm.Pane.RestoreCommand.Execute(null)));

        if (vm.Pane.DeleteCommand.CanExecute(null))
            entries.Add(new(Dialog(vm.Pane.DeleteEmptiesBin ? R.S_EMPTY_TRASH : R.S_DELETE_ACTION, vm.Pane.DeleteOpensDialog), Composed(ComposedIcons.Delete), () => vm.Pane.DeleteCommand.Execute(null), "Delete"));

        return entries;
    }

    /// <summary>The tar formats the device can write, each starting a new archive row.</summary>
    private static IReadOnlyList<object> TarFormats(MainViewModel vm, bool withSelection)
        => [.. ExplorerPaneViewModel.TarExtensions
            .Where(vm.Pane.CanCreateArchive)
            .Select(ext => (object)new Entry(ext, null, () => vm.Pane.BeginCompress(ext, withSelection)))];

    private static MenuItem Item(Entry entry)
    {
        object header = entry.AccentFormat is null ? entry.Header : new AccentedText(entry.Header, entry.AccentFormat);
        var item = new MenuItem { Header = header, Icon = entry.Icon };
        if (entry.Icon?.Classes.Contains(WideIcon) is true)
            item.Classes.Add(WideIcon);

        if (_showGestures && entry.Gesture is { } gesture)
            item.InputGesture = KeyGesture.Parse(gesture);

        if (entry.IsChecked)
        {
            item.ToggleType = MenuItemToggleType.Radio;
            item.IsChecked = true;
        }

        if (entry.Children is { } children)
        {
            foreach (var child in children)
            {
                item.Items.Add(child is Entry childEntry ? Item(childEntry) : child);
            }
        }
        else if (entry.Run is { } run)
        {
            item.Click += (_, _) => run();
        }

        return item;
    }

    private static ComposedIconView Composed(ComposedIcon icon) => new() { Icon = icon, Size = IconSize };

    private static AppIconView AppIcon(Ic icon) => new() { Icon = icon, Size = IconSize };

    /// <summary>
    /// The Windows app's Pull and Push icons (PullIcon, PushIcon): a phone and an accent arrow out of or into it,
    /// at the menu's icon height. It's wider than the icon slot, so it's left to overflow it rather than shrink.
    /// </summary>
    private static Control TransferIcon(bool pull)
    {
        var arrow = new AppIconView { Icon = pull ? Ic.ChevronRight : Ic.ChevronLeft, Size = 12 };
        arrow.Classes.Add("accentGlyph");

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = -4,
            Height = IconSize,
            ClipToBounds = false,
            Classes = { WideIcon },
        };
        panel.Children.Add(new AppIconView { Icon = Ic.Phone, Size = IconSize });
        panel.Children.Add(arrow);

        return panel;
    }

}

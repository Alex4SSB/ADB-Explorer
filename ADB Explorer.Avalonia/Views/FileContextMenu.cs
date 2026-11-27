using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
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

    private sealed record Entry(string Header, Control? Icon, Action? Run, string? Gesture = null, IReadOnlyList<object>? Children = null, bool IsChecked = false);

    public static void Fill(MenuFlyout flyout, MainViewModel vm)
    {
        flyout.Items.Clear();

        List<List<Entry>> groups = [Sorting(vm), Opening(vm), Transfers(vm), New(vm), Clipboard(vm), Archive(vm), ItemActions(vm), Package(vm), Deleting(vm)];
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
        if (visible.Count == 0)
            flyout.Items.Add(Item(new(R.S_MENU_EMPTY, AppIcon(Ic.Subtract), null)));
    }

    private static List<Entry> Sorting(MainViewModel vm)
    {
        if (vm.IsDrivesView || vm.SelectedItems.Count > 0)
            return [];

        Entry SortBy(string name, SortColumn column) => new(name, null, () => vm.SortByColumn(column, vm.SortDescending), IsChecked: vm.SortColumn == column);
        Entry SortIn(string name, bool descending) => new(name, null, () => vm.SortByColumn(vm.SortColumn, descending), IsChecked: vm.SortDescending == descending);

        Entry SizeOf(string name, bool isCurrent) => new(name, null, isCurrent ? null : static () => { }, IsChecked: isCurrent);

        return
        [
            new(R.S_SORT, AppIcon(Ic.Sort), null, Children:
            [
                SortBy(R.S_COLUMN_NAME, SortColumn.Name),
                SortBy(R.S_COLUMN_DATE_MODIFIED, SortColumn.Modified),
                SortBy(R.S_COLUMN_SIZE, SortColumn.Size),
                SortBy(R.S_COLUMN_TYPE, SortColumn.Type),
                new Separator(),
                SortIn(R.S_SORT_ASCENDING, false),
                SortIn(R.S_SORT_DESCENDING, true),
            ]),
            // Icon sizes: only the details layout exists here yet
            new(R.S_THUMBSIZE_TITLE, AppIcon(Ic.Grid), null, Children:
            [
                SizeOf(R.S_THUMBSIZE_XL, false),
                SizeOf(R.S_THUMBSIZE_LARGE, false),
                SizeOf(R.S_THUMBSIZE_MEDIUM, false),
                SizeOf(R.S_THUMBSIZE_DETAILS, true),
                SizeOf(R.S_THUMBSIZE_CONTENT, false),
            ]),
        ];
    }

    private static List<Entry> Opening(MainViewModel vm)
    {
        if (vm.SelectedItems is not [{ IsFolderLike: true } folder])
            return [];

        return
        [
            new(R.S_OPEN_FOLDER, Composed(ComposedIcons.FolderOpen), () => vm.Open(folder), "Enter"),
            new(R.S_OPEN_IN_NEW_TAB, Composed(ComposedIcons.OpenInNewTab), static () => { }),
        ];
    }

    private static List<Entry> Transfers(MainViewModel vm)
    {
        if (vm.IsDrivesView)
            return [];

        if (vm.SelectedItems.Count > 0)
            return [new(R.S_PULL_ACTION, TransferIcon(pull: true), static () => { }, "Alt+C")];

        return
        [
            new(R.S_BUTTON_PUSH, TransferIcon(pull: false), null, Children:
            [
                new Entry(R.S_MENU_FOLDERS, AppIcon(Ic.Folder), static () => { }),
                new Entry(R.S_MENU_FILES, AppIcon(Ic.Document), static () => { }),
            ]),
        ];
    }

    private static List<Entry> New(MainViewModel vm)
    {
        if (vm.IsDrivesView || vm.SelectedItems.Count > 0)
            return [];

        return
        [
            new(R.S_MENU_NEW, Composed(ComposedIcons.AddCircle), null, Children:
            [
                new Entry(R.S_MENU_FOLDER, AppIcon(Ic.Folder), () => vm.NewFolderCommand.Execute(null)),
                new Entry(R.S_MENU_FILE, AppIcon(Ic.Document), () => vm.NewFileCommand.Execute(null)),
                new Separator(),
                new Entry(R.S_MENU_ARCHIVE, Composed(ComposedIcons.Zip), null, Children: TarFormats()),
            ]),
        ];
    }

    private static List<Entry> Clipboard(MainViewModel vm)
    {
        List<Entry> entries = [];
        var selection = vm.SelectedItems.ToList();

        if (vm.CutCommand.CanExecute(null))
            entries.Add(new(R.S_MENU_CUT, Composed(ComposedIcons.Cut), () => vm.CutCommand.Execute(null), "Ctrl+X"));

        if (vm.CopyCommand.CanExecute(null))
            entries.Add(new(R.S_MENU_COPY, Composed(ComposedIcons.Copy), () => vm.CopyCommand.Execute(null), "Ctrl+C"));

        // Links need root, as in the Windows app
        if (selection is [_] && vm.SelectedDevice?.Root is RootStatus.Enabled)
            entries.Add(new(R.S_MENU_COPY_LINK, Composed(ComposedIcons.DocumentLink), static () => { }, "Ctrl+Shift+L"));

        if (selection is [{ Kind: FileKind.File } image] && IsImage(image.Name))
            entries.Add(new(R.S_MENU_COPY_AS_IMAGE, Composed(ComposedIcons.ClipboardImage), static () => { }));

        if (vm.PasteCommand.CanExecute(null) && vm.Clipboard is { } clipboard)
        {
            var paste = clipboard.IsCut ? Strings.Plurals.PasteCutItems(clipboard.Items.Count) : Strings.Plurals.PasteCopiedItems(clipboard.Items.Count);
            entries.Add(new(paste, Composed(ComposedIcons.Paste), () => vm.PasteCommand.Execute(null), "Ctrl+V"));

            if (clipboard is { IsCut: false, Items.Count: 1 } && vm.SelectedDevice?.Root is RootStatus.Enabled)
                entries.Add(new(R.S_MENU_PASTE_LINK, Composed(ComposedIcons.DocumentLink), static () => { }, "Ctrl+L"));
        }

        return entries;
    }

    private static List<Entry> Archive(MainViewModel vm)
    {
        List<Entry> entries = [];
        var selection = vm.SelectedItems.ToList();

        if (selection is [{ Kind: FileKind.File } archive] && vm.SelectedDevice is { } device && ArchiveFormats.CanBrowse(archive.Name, device.ID))
        {
            entries.Add(new(R.S_MENU_COPY_CONTENTS, Composed(ComposedIcons.CopyArrowRight), static () => { }));
            entries.Add(new(R.S_MENU_EXTRACT_HERE, Composed(ComposedIcons.FolderArrowRight), static () => { }));
        }

        if (selection.Count > 0)
            entries.Add(new(R.S_MENU_COMPRESS_TO, Composed(ComposedIcons.Zip), null, Children: TarFormats()));

        return entries;
    }

    private static List<Entry> ItemActions(MainViewModel vm)
    {
        List<Entry> entries = [];
        var selection = vm.SelectedItems.ToList();

        if (vm.RenameCommand.CanExecute(null))
            entries.Add(new(R.S_MENU_RENAME, Composed(ComposedIcons.RenameA), () => vm.RenameCommand.Execute(null), "F2"));

        if (selection is [{ Kind: FileKind.Link }])
            entries.Add(new(R.S_MENU_OPEN_LOCATION, Composed(ComposedIcons.FolderOpen), static () => { }, "Shift+Enter"));

        if (selection is [_])
            entries.Add(new(R.S_COPY_PATH, Composed(ComposedIcons.ItemPath), () => vm.CopyItemPathCommand.Execute(null), "Ctrl+Shift+C"));

        if (selection is [{ IsFolderLike: true } folder] && vm.SelectedDevice is { } device)
        {
            var key = device.SavedLocationsKey;
            var saved = CoreData.Settings.SavedLocations.FirstOrDefault(e => e.DeviceId == key && e.Path == folder.FullPath);
            if (saved is null)
                entries.Add(new(R.S_MENU_ADD_SAVED_LOCATION, AppIcon(Ic.Star), () => CoreData.Settings.SavedLocations.Add(new(key, folder.FullPath))));
            else
                entries.Add(new(R.S_MENU_REMOVE_SAVED_LOCATION, AppIcon(Ic.StarOffFilled), () => CoreData.Settings.SavedLocations.Remove(saved)));
        }

        if (selection.Count > 0 && selection.All(f => f.Kind is FileKind.File && !IsApk(f.Name)))
            entries.Add(new(R.S_MENU_UPDATE_MODIFIED, AppIcon(Ic.Calendar), static () => { }));

        return entries;
    }

    private static List<Entry> Package(MainViewModel vm)
    {
        if (!CoreData.Settings.EnableApk || vm.SelectedItems.Count == 0 || !vm.SelectedItems.All(f => f.Kind is FileKind.File && IsApk(f.Name)))
            return [];

        return
        [
            new(R.S_MENU_PACKAGE, new VectorIconView { Icon = VectorIcons.Box, Size = IconSize }, null, Children:
            [
                new Entry(R.S_MENU_INSTALL, Composed(ComposedIcons.Install), static () => { }, "Shift+F10"),
            ]),
        ];
    }

    private static List<Entry> Deleting(MainViewModel vm)
        => vm.DeleteCommand.CanExecute(null)
            ? [new(R.S_DELETE_ACTION, Composed(ComposedIcons.Delete), () => vm.DeleteCommand.Execute(null), "Delete")]
            : [];

    private static IReadOnlyList<object> TarFormats()
        => [.. new[] { ".tar", ".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst" }.Select(ext => (object)new Entry(ext, null, static () => { }))];

    private static MenuItem Item(Entry entry)
    {
        var item = new MenuItem { Header = entry.Header, Icon = entry.Icon };
        if (entry.Gesture is { } gesture)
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

    /// <summary>The Windows app's Pull and Push icons: the phone with an accent arrow out of or into it.</summary>
    private static Control TransferIcon(bool pull)
    {
        var arrow = AppIcon(pull ? Ic.ChevronRight : Ic.ChevronLeft);
        arrow.Size = 11;
        arrow.Classes.Add("accentGlyph");

        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = -4, Height = IconSize };
        panel.Children.Add(AppIcon(Ic.Phone));
        panel.Children.Add(arrow);

        return panel;
    }

    private static bool IsApk(string name) => name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase);

    private static bool IsImage(string name)
        => Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp";
}

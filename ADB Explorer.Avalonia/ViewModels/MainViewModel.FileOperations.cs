using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>Set by the window; operations that need an answer do nothing without it.</summary>
    public IUserPrompts? Prompts { get; set; }

    /// <summary>Items copied or cut, waiting for a paste on the same device.</summary>
    public CopyPasteServiceBase CopyPaste { get; } = new();

    /// <summary>The rows <see cref="CopyPaste"/> holds, which the paste needs for their names and kinds.</summary>
    public IReadOnlyList<FileItem> ClipboardItems { get; private set; } = [];

    /// <summary>How many items wait for a paste, shown next to Paste as in the Windows app; empty without any.</summary>
    public string CutItemsCount => CopyPaste.HasClipboardFiles ? $"{CopyPaste.Files.Length}" : "";

    private void SetClipboard(IReadOnlyList<FileItem> items, ClipboardEffect effect)
    {
        if (effect is ClipboardEffect.None || SelectedDevice is not { } device)
        {
            CopyPaste.ClearItems();
            ClipboardItems = [];
        }
        else
        {
            CopyPaste.SetDeviceItems(device, items.Select(i => i.FullPath), effect);
            ClipboardItems = items;
        }

        OnPropertyChanged(nameof(CutItemsCount));
        UpdateFileActions();
    }

    private bool IsFolderOpen => !IsDrivesView && SelectedDevice is not null && !IsBusy;

    /// <summary>Which file actions apply, by the rules the Windows app uses.</summary>
    public FileActionsEnableBase Actions { get; } = new();

    /// <summary>Fills <see cref="Actions"/> from the selection, location and clipboard, then refreshes the commands.</summary>
    private void UpdateFileActions()
    {
        var device = SelectedDevice;
        var folderOpen = IsFolderOpen;
        List<FileClassBase> selection = [.. SelectedItems.Select(i => i.File).OfType<FileClassBase>()];
        var single = selection is [{ IsDirectory: true } folder] ? folder : null;

        var clipboardIsSelection = CopyPaste.IsExactly(selection, device);

        var context = new FileActionContext
        {
            Selection = selection,
            IsExplorerVisible = folderOpen,
            IsDriveViewVisible = IsDrivesView && device is not null,
            EnableApk = CoreData.Settings.EnableApk,
            Device = device,
            HasRoot = device?.Root is RootStatus.Enabled,
            ListingPath = folderOpen ? CurrentPath : null,
            LocationCanWrite = folderOpen && _lister?.CurrentPath == CurrentPath && _lister.CurrentLocation?.CanWriteLocation == true,
            IsSelectedPasteTarget = single is not null,
            IsSelectedTargetModifiable = single is not null && !DrivePaths.GetRestrictions(single.FullPath, device).ReadOnly,
            CutIsMove = clipboardIsSelection && CopyPaste.PasteEffect is ClipboardEffect.Move,
            CutIsCopy = clipboardIsSelection && CopyPaste.PasteEffect is ClipboardEffect.Copy,
            HasDirList = folderOpen,
        }.Derive();

        FileActionRules.ApplyAll(context, Actions);

        // Items of this device into a writable folder, not into themselves or back where they were cut from
        Actions.PasteEnabled = folderOpen
            && context.IsWritable
            && CopyPaste.HasClipboardFiles
            && CopyPaste.IsFromDevice(device)
            && !CopyPaste.IsPasteIntoSource(CurrentPath, device);

        // Busy means a listing or an operation is running; nothing acts on the old rows meanwhile
        if (IsBusy)
        {
            Actions.CutEnabled = Actions.CopyEnabled = Actions.RenameEnabled = Actions.DeleteEnabled = false;
            Actions.IsCopyItemPathEnabled = false;
        }

        Actions.NotifyAllChanged();
        NewFolderCommand.NotifyCanExecuteChanged();
        NewFileCommand.NotifyCanExecuteChanged();
        CopyItemPathCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        CutCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged();
        PullCommand.NotifyCanExecuteChanged();
        PushFoldersCommand.NotifyCanExecuteChanged();
        PushFilesCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value) => UpdateFileActions();

    private bool CanCreate() => Actions.NewEnabled;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task NewFolder()
    {
        if (Prompts is null || SelectedDevice is not { } device)
            return;

        var name = await Prompts.AskTextAsync(Strings.Resources.S_NEW_FOLDER, UniqueName(Strings.Resources.S_NEW_FOLDER), Strings.Resources.S_NEW_FOLDER);
        if (ValidateNewName(name, null) is not { } valid)
            return;

        var target = ChildPath(CurrentPath, valid);
        await RunAsync(() => DeviceFileCommands.MakeDirs(device.ID, [target]));
    }

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task NewFile()
    {
        if (Prompts is null || SelectedDevice is not { } device)
            return;

        var name = await Prompts.AskTextAsync(Strings.Resources.S_MENU_FILE, UniqueName(Strings.Resources.S_MENU_FILE), Strings.Resources.S_MENU_NEW);
        if (ValidateNewName(name, null) is not { } valid)
            return;

        var target = ChildPath(CurrentPath, valid);
        await RunAsync(() => DeviceFileCommands.MakeFile(device.ID, target));
    }

    /// <summary>The selected items' paths, one per line, or the open folder's without a selection.</summary>
    [RelayCommand(CanExecute = nameof(CanCopyItemPath))]
    private async Task CopyItemPath()
    {
        if (Prompts is null)
            return;

        var paths = SelectedItems.Count > 0 ? SelectedItems.Select(i => i.FullPath) : [CurrentPath];
        await Prompts.CopyTextAsync(string.Join(Environment.NewLine, paths));
    }

    [RelayCommand]
    private void SelectAll() => Prompts?.ChangeSelection(SelectionChange.All);

    [RelayCommand]
    private void SelectNone() => Prompts?.ChangeSelection(SelectionChange.None);

    [RelayCommand]
    private void InvertSelection() => Prompts?.ChangeSelection(SelectionChange.Invert);

    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task Rename()
    {
        if (Prompts is null || SelectedDevice is not { } device || SelectedItems is not [var item])
            return;

        var name = await Prompts.AskTextAsync(Strings.Resources.S_MENU_RENAME, item.Name, Strings.Resources.S_MENU_RENAME);
        if (name == item.Name || ValidateNewName(name, item) is not { } valid)
            return;

        var target = ChildPath(CurrentPath, valid);
        await RunAsync(() => Check(DeviceFileCommands.Move(device.ID, item.FullPath, target, out var error), error));
    }

    private bool CanRename() => Actions.RenameEnabled;

    private bool CanCopyItemPath() => Actions.IsCopyItemPathEnabled || (SelectedItems.Count == 0 && Actions.IsCopyCurrentPathEnabled);

    /// <summary>Deletes permanently; there is no recycle bin here yet.</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task Delete()
    {
        if (Prompts is null || SelectedDevice is not { } device)
            return;

        var items = SelectedItems.ToList();
        // The Windows app's wording: the names (or how many), then Delete
        var what = items is [var single] ? single.Name : Strings.Plurals.Items(items.Count);
        if (!await Prompts.ConfirmAsync(Strings.Resources.S_DEL_CONF_TITLE, string.Format(Strings.Resources.S_DELETE_PERMANENT, what), Strings.Resources.S_DELETE_ACTION))
            return;

        await RunAsync(() => Check(DeviceFileCommands.Delete(device.ID, items.Select(i => i.FullPath), out var error), error));
    }

    private bool CanDelete() => Actions.DeleteEnabled;

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void Copy() => SetClipboard([.. SelectedItems], ClipboardEffect.Copy);

    private bool CanCopy() => Actions.CopyEnabled;

    private bool CanCut() => Actions.CutEnabled;

    [RelayCommand(CanExecute = nameof(CanCut))]
    private void Cut() => SetClipboard([.. SelectedItems], ClipboardEffect.Move);

    /// <summary>Pastes into the open folder; copies get a new name when theirs is taken.</summary>
    [RelayCommand(CanExecute = nameof(CanPaste))]
    private async Task Paste()
    {
        if (!CopyPaste.HasClipboardFiles || SelectedDevice is not { } device)
            return;

        var items = ClipboardItems;
        var isCut = CopyPaste.IsCut;
        var folder = CurrentPath;
        var taken = _listing.Select(i => i.Name).ToHashSet(StringComparer.Ordinal);

        await RunAsync(() =>
        {
            List<string> errors = [];
            foreach (var item in items)
            {
                if (IsUnder(folder, item.FullPath))
                {
                    errors.Add($"{item.Name}: can't be placed inside itself");
                    continue;
                }

                // Cutting into the folder it came from leaves it in place
                if (isCut && ParentPath(item.FullPath) == folder.TrimEnd('/'))
                    continue;

                var name = isCut ? item.Name : UniqueName(item.Name, taken, keepExtension: !item.IsFolderLike);
                taken.Add(name);
                var target = ChildPath(folder, name);

                string error;
                bool done;
                if (isCut)
                    done = DeviceFileCommands.Move(device.ID, item.FullPath, target, out error);
                else
                    done = DeviceFileCommands.Copy(device.ID, item.FullPath, target, item.IsFolderLike, out error);

                if (!done)
                    errors.Add($"{item.Name}: {error.Trim()}");
            }

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));

            return Task.CompletedTask;
        });

        if (isCut)
            SetClipboard([], ClipboardEffect.None);
    }

    private bool CanPaste() => Actions.PasteEnabled;

    /// <summary>Runs a device command off the UI thread, then reloads the folder; failures go to the status bar.</summary>
    private async Task RunAsync(Func<Task> operation)
    {
        var path = CurrentPath;
        IsBusy = true;
        string? error = null;
        try
        {
            await Task.Run(operation);
        }
        catch (Exception e)
        {
            error = e.Message.Trim();
        }
        finally
        {
            IsBusy = false;
        }

        if (CurrentPath == path)
            ShowLocation(path);

        if (error is not null)
            _pendingError = error;
    }

    /// <summary>A failure shown once the reload that follows it has finished.</summary>
    private string? _pendingError;

    private static Task Check(bool succeeded, string error)
    {
        if (!succeeded)
            throw new Exception(error);

        return Task.CompletedTask;
    }

    /// <returns>The trimmed name, or null (with the reason in the status bar) when it can't be used.</returns>
    private string? ValidateNewName(string? name, FileItem? renaming)
    {
        if (name is null)
            return null;

        var trimmed = name.Trim();
        string? problem = null;
        if (trimmed.Length == 0 || trimmed is "." or "..")
            problem = "That name can't be used.";
        else if (trimmed.Contains('/'))
            problem = "Names can't contain \"/\".";
        else if (_listing.Any(i => i != renaming && i.Name == trimmed))
            problem = $"\"{trimmed}\" already exists here.";

        if (problem is null)
            return trimmed;

        Status = problem;

        return null;
    }

    private string UniqueName(string name) => UniqueName(name, _listing.Select(i => i.Name).ToHashSet(StringComparer.Ordinal), keepExtension: false);

    /// <summary>"name", else "name (2)", "name (3)"…, optionally keeping the extension last.</summary>
    private static string UniqueName(string name, HashSet<string> taken, bool keepExtension)
    {
        if (!taken.Contains(name))
            return name;

        var dot = keepExtension ? name.LastIndexOf('.') : -1;
        var stem = dot > 0 ? name[..dot] : name;
        var extension = dot > 0 ? name[dot..] : "";

        for (var i = 2; ; i++)
        {
            var candidate = $"{stem} ({i}){extension}";
            if (!taken.Contains(candidate))
                return candidate;
        }
    }

    private static string ChildPath(string folder, string name) => $"{folder.TrimEnd('/')}/{name}";
}

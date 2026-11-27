using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>Items copied or cut, waiting for a paste on the same device.</summary>
public sealed record FileClipboard(string DeviceId, IReadOnlyList<FileItem> Items, bool IsCut);

public sealed partial class MainViewModel
{
    /// <summary>Set by the window; operations that need an answer do nothing without it.</summary>
    public IUserPrompts? Prompts { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PasteCommand))]
    [NotifyPropertyChangedFor(nameof(CutItemsCount))]
    public partial FileClipboard? Clipboard { get; set; }

    /// <summary>How many cut items wait for a paste, shown next to Paste as in the Windows app; empty without any.</summary>
    public string CutItemsCount => Clipboard is { IsCut: true, Items.Count: > 0 } clipboard ? $"{clipboard.Items.Count}" : "";

    private bool IsFolderOpen => !IsDrivesView && SelectedDevice is not null && !IsBusy;

    private bool HasSelection => IsFolderOpen && SelectedItems.Count > 0;

    private void NotifyFileCommands()
    {
        NewFolderCommand.NotifyCanExecuteChanged();
        NewFileCommand.NotifyCanExecuteChanged();
        CopyItemPathCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        CutCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value) => NotifyFileCommands();

    [RelayCommand(CanExecute = nameof(IsFolderOpen))]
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

    [RelayCommand(CanExecute = nameof(IsFolderOpen))]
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
    [RelayCommand(CanExecute = nameof(IsFolderOpen))]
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

    private bool CanRename() => IsFolderOpen && SelectedItems.Count == 1;

    /// <summary>Deletes permanently; there is no recycle bin here yet.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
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

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Copy() => Clipboard = new(SelectedDevice!.ID, [.. SelectedItems], IsCut: false);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Cut() => Clipboard = new(SelectedDevice!.ID, [.. SelectedItems], IsCut: true);

    /// <summary>Pastes into the open folder; copies get a new name when theirs is taken.</summary>
    [RelayCommand(CanExecute = nameof(CanPaste))]
    private async Task Paste()
    {
        if (Clipboard is not { } clipboard || SelectedDevice is not { } device)
            return;

        var folder = CurrentPath;
        var taken = _listing.Select(i => i.Name).ToHashSet(StringComparer.Ordinal);

        await RunAsync(() =>
        {
            List<string> errors = [];
            foreach (var item in clipboard.Items)
            {
                if (IsUnder(folder, item.FullPath))
                {
                    errors.Add($"{item.Name}: can't be placed inside itself");
                    continue;
                }

                // Cutting into the folder it came from leaves it in place
                if (clipboard.IsCut && ParentPath(item.FullPath) == folder.TrimEnd('/'))
                    continue;

                var name = clipboard.IsCut ? item.Name : UniqueName(item.Name, taken, keepExtension: !item.IsFolderLike);
                taken.Add(name);
                var target = ChildPath(folder, name);

                string error;
                bool done;
                if (clipboard.IsCut)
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

        if (clipboard.IsCut)
            Clipboard = null;
    }

    private bool CanPaste() => IsFolderOpen && Clipboard is { } clipboard && clipboard.DeviceId == SelectedDevice?.ID;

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

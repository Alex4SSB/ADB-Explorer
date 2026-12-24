using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The rules a name being typed meets, as the Windows app's FileViewModelBase.UpdateRenameLegality.</summary>
public partial class ExplorerPaneViewModel
{
    private static readonly TimeSpan NameCheckDelay = TimeSpan.FromSeconds(1);

    [ObservableProperty]
    public partial RenameCheck NameCheck { get; set; }

    /// <summary>Search results don't list the item's folder, so its names are read from the device; no name is taken meanwhile.</summary>
    [ObservableProperty]
    public partial bool IsCheckingName { get; set; }

    private CancellationTokenSource? _nameCheckCts;
    private (string Path, string Name, bool IsUnique)? _checkedName;

    /// <summary>Checks the text in the item's name box, for the checklist next to it.</summary>
    public void CheckName(FileItem item, string text)
    {
        var name = text.Trim();
        if (name.Length > 0)
            name += item.HiddenExtension;

        if (IsSearchMode)
            CheckOnDevice(item, name);

        NameCheck = CheckNewName(name, item, null);
    }

    private RenameCheck CheckNewName(string name, FileItem? renaming, IReadOnlySet<string>? taken)
    {
        if (IsSearchMode && renaming is not null && taken is null)
        {
            var isUnique = name == renaming.Name || (_checkedName is { } known && known.Path == renaming.FullPath && known.Name == name && known.IsUnique);

            return RenameCheck.Legality(name) with { Unique = isUnique };
        }

        IEnumerable<string> siblings;
        if (taken is not null)
            siblings = taken.Where(n => n != renaming?.Name);
        else
            siblings = (ActionListing ?? []).Where(i => i != renaming).Select(i => i.Name);

        return RenameCheck.Of(name, siblings, NamingRestrictions(renaming));
    }

    private DriveRestrictions NamingRestrictions(FileItem? renaming)
    {
        var folder = renaming is null ? ActionFolder : ParentPath(renaming.FullPath) ?? ActionFolder;

        return DrivePaths.GetRestrictions(folder, ActionDevice);
    }

    /// <summary>Reads the folder's names once the typing pauses; a check that was replaced leaves no answer.</summary>
    private async void CheckOnDevice(FileItem item, string name)
    {
        StopNameCheck();
        if (name.Length == 0 || name == item.Name || ActionDevice is not { } device
            || (_checkedName is { } known && known.Path == item.FullPath && known.Name == name))
        {
            return;
        }

        var cts = _nameCheckCts = new();
        var comparison = RenameCheck.Comparison(NamingRestrictions(item));
        IsCheckingName = true;
        try
        {
            await Task.Delay(NameCheckDelay, cts.Token);
            var isUnique = await Task.Run(() => RenameCheck.IsUniqueOnDevice(device.ID, item.FullPath, name, comparison, cts.Token), cts.Token);
            if (cts.IsCancellationRequested)
                return;

            _checkedName = (item.FullPath, name, isUnique);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        IsCheckingName = false;
        NameCheck = CheckNewName(name, item, null);
    }

    private void StopNameCheck()
    {
        _nameCheckCts?.Cancel();
        _nameCheckCts = null;
        IsCheckingName = false;
    }
}

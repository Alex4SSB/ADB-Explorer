using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The Windows app's "View size" for a folder, shared with the list's Size column through <see cref="FolderSizes"/>.</summary>
public sealed partial class DetailsPaneViewModel
{
    /// <summary>The size and content rows of a folder: counted, being counted, or the link that counts them.</summary>
    private void AddFolderSize(PaneContext context, FileClassBase file)
    {
        // As the explorer's size column: a link isn't followed to size its target
        if (!file.IsDirectory || file.IsLink || context.Device is not { } device)
            return;

        if (FolderSizes.Get(device.ID, file.FullPath) is { } counted)
        {
            Add(Rows, Strings.Resources.S_COLUMN_SIZE, counted.SizeText, isLtr: true);
            Add(Rows, Strings.Resources.S_THUMBSIZE_CONTENT, counted.ContentText);

            return;
        }

        if (FolderSizes.IsCounting(device.ID, file.FullPath))
        {
            Add(Rows, Strings.Resources.S_COLUMN_SIZE, Strings.Resources.S_STATUS_CALCULATING_SIZE);
            return;
        }

        Rows.Add(new(Strings.Resources.S_COLUMN_SIZE, "")
        {
            Action = CalculateFolderSizeCommand,
            ActionParameter = file,
            ActionText = Strings.Resources.S_BUTTON_VIEW_SIZE,
            ActionTip = Strings.Resources.S_VIEW_SIZE_TOOLTIP,
        });
    }

    [RelayCommand]
    private Task CalculateFolderSize(FileClassBase? file)
    {
        if (file is null || _context?.Device is not { } device)
            return Task.CompletedTask;

        return FolderSizes.CountAsync(device.ID, file.FullPath);
    }

    // The rows follow a count started here or from the list
    private void OnFolderSizeChanged(string key)
    {
        if (_watchedFile is { } file && _context?.Device is { } device && FolderSizes.IsKeyOf(key, device.ID, file.FullPath))
            OnFileChanged(file, new(nameof(FileClassBase.Size)));
    }
}

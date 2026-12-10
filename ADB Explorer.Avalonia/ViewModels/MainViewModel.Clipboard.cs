using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>What every pane shares for file operations: the prompts and the clipboard.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Set by the window; operations that need an answer do nothing without it.</summary>
    public IUserPrompts? Prompts { get; set; }

    /// <summary>Items copied or cut, waiting for a paste on the same device.</summary>
    public CopyPasteServiceBase CopyPaste { get; } = new();

    /// <summary>The rows <see cref="CopyPaste"/> holds, which the paste needs for their names and kinds.</summary>
    public IReadOnlyList<FileItem> ClipboardItems { get; private set; } = [];

    internal void SetClipboard(LogicalDeviceViewModel? device, IReadOnlyList<FileItem> items, ClipboardEffect effect)
    {
        if (effect is ClipboardEffect.None || device is null)
        {
            CopyPaste.ClearItems();
            ClipboardItems = [];
        }
        else
        {
            CopyPaste.SetDeviceItems(device, items.Select(i => i.FullPath), effect);
            ClipboardItems = items;
        }

        foreach (var pane in Tabs.AllInstances)
        {
            pane.OnClipboardChanged();
        }
    }
}

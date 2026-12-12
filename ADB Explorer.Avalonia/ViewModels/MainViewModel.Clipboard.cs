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

    /// <summary>Files of this computer copied in another app, newer than the app's own copy; Paste pushes them.</summary>
    public IReadOnlyList<string> SystemClipboardFiles { get; private set; } = [];

    /// <summary>The system clipboard's files when last read, so the app's own later copy isn't overridden by them again.</summary>
    private string _lastSystemFiles = "";

    /// <summary>Takes the system clipboard's files, read as the window is activated, when another app put new ones there.</summary>
    internal void OnSystemClipboardRead(IReadOnlyList<string> paths)
    {
        var key = string.Join('\n', paths);
        if (key == _lastSystemFiles)
            return;

        _lastSystemFiles = key;
        if (paths.Count == 0)
            return;

        CopyPaste.ClearItems();
        ClipboardItems = [];
        SystemClipboardFiles = paths;
        NotifyClipboardChanged();
    }

    internal void SetClipboard(LogicalDeviceViewModel? device, IReadOnlyList<FileItem> items, ClipboardEffect effect)
    {
        SystemClipboardFiles = [];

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

        NotifyClipboardChanged();
    }

    private void NotifyClipboardChanged()
    {
        foreach (var pane in Tabs.AllInstances)
        {
            pane.OnClipboardChanged();
        }
    }
}

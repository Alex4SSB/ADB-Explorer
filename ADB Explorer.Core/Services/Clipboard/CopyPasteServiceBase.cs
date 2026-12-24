using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

/// <summary>What a paste of the clipboard's items does; the values match WPF's DragDropEffects.</summary>
[Flags]
public enum ClipboardEffect
{
    None = 0,
    Copy = 1,
    Move = 2,
    Link = 4,
}

/// <summary>
/// The clipboard's items and what pasting them does, shared by every UI.
/// Each app fills it from its own clipboard and adds drag and drop.
/// </summary>
public partial class CopyPasteServiceBase : ObservableObject
{
    [Flags]
    public enum DataSource
    {
        None = 0x8000,
        Android = 0x1,      // 0 for Windows
        Virtual = 0x4,      // 0 for immediately available files
    }

    public ClipboardEffect PasteEffect
    {
        get;
        set
        {
            if (FieldHelper.TrySet(ref field, value))
                OnPasteEffectChanged();
        }
    } = ClipboardEffect.None;

    protected virtual void OnPasteEffectChanged() { }

    public DataSource PasteSource
    {
        get;
        set
        {
            if (FieldHelper.TrySet(ref field, value)
                && field.HasFlag(DataSource.None)
                && value is not DataSource.None)
            {
                // Remove the none flag when setting something else
                field &= ~DataSource.None;
            }
        }
    } = DataSource.None;

    /// <summary>The full paths of the clipboard's items.</summary>
    public string[] Files { get; set; } = [];

    public string ParentFolder { get; set; } = "";

    public LogicalDeviceViewModel? SourceDevice { get; protected set; }

    public bool HasClipboardFiles => PasteSource is not DataSource.None && Files.Length > 0;

    public bool IsCut => PasteEffect is ClipboardEffect.Move;

    /// <summary>Puts items of a device on the clipboard.</summary>
    public void SetDeviceItems(LogicalDeviceViewModel device, IEnumerable<string> paths, ClipboardEffect effect)
    {
        Files = [.. paths];
        ParentFolder = Files.Length > 0 ? PathHelper.GetParentPath(Files[0]) : "";
        SourceDevice = device;
        PasteSource = DataSource.Android;
        PasteEffect = effect;
    }

    public void ClearItems()
    {
        Files = [];
        ParentFolder = "";
        SourceDevice = null;
        PasteSource = DataSource.None;
        PasteEffect = ClipboardEffect.None;
    }

    /// <summary>What a drop does out of what the target allows: Ctrl copies, Shift moves and Alt links; without them, items move within their device.</summary>
    public static ClipboardEffect ResolveDropEffect(ClipboardEffect allowed, bool ctrl, bool shift, bool alt, bool sameSource)
    {
        if ((!allowed.HasFlag(ClipboardEffect.Copy) && ctrl)
            || (!allowed.HasFlag(ClipboardEffect.Move) && shift)
            || (!allowed.HasFlag(ClipboardEffect.Link) && alt))
        {
            return ClipboardEffect.None;
        }

        if (allowed.HasFlag(ClipboardEffect.Move) && ((sameSource && !ctrl && !alt) || shift))
            return ClipboardEffect.Move;

        if (allowed.HasFlag(ClipboardEffect.Link) && alt)
            return ClipboardEffect.Link;

        // Copy is the default and does not require Ctrl to be activated
        return allowed.HasFlag(ClipboardEffect.Copy) ? ClipboardEffect.Copy : allowed;
    }

    public bool IsFromDevice(LogicalDeviceViewModel? device)
        => SourceDevice is not null && device is not null && SourceDevice.ID == device.ID;

    public bool ContainsPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || Files.Length == 0)
            return false;

        foreach (var file in Files)
        {
            if (NavigationTreeNode.PathsEqual(file, path))
                return true;
        }

        return false;
    }

    /// <summary>How an item shows that it waits for a paste: faded while cut, accented while copied.</summary>
    public NodeCutState CutStateOf(LogicalDeviceViewModel? device, string? path)
    {
        if (!HasClipboardFiles || !IsFromDevice(device) || !ContainsPath(path))
            return NodeCutState.None;

        return PasteEffect switch
        {
            ClipboardEffect.Move => NodeCutState.Move,
            ClipboardEffect.Copy => NodeCutState.Copy,
            _ => NodeCutState.None,
        };
    }

    /// <summary>All of <paramref name="selection"/>, and nothing else, is on the clipboard from <paramref name="device"/>.</summary>
    public bool IsExactly(IReadOnlyCollection<FileClassBase> selection, LogicalDeviceViewModel? device)
        => IsFromDevice(device)
            && Files.Length == selection.Count
            && Files.AnyAll(item => selection.Any(f => NavigationTreeNode.PathsEqual(f.FullPath, item)));

    /// <summary>
    /// A paste into <paramref name="targetPath"/> on <paramref name="device"/> would put an item inside itself,
    /// or move items into the folder they're already in.
    /// </summary>
    public bool IsPasteIntoSource(string targetPath, LogicalDeviceViewModel? device)
    {
        if (!IsFromDevice(device))
            return false;

        if (PasteEffect is not ClipboardEffect.Link
            && Files.Any(f => PathHelper.RelationFrom(f, targetPath) is RelationType.Descendant or RelationType.Self))
            return true;

        return IsCut && AreAllIn(targetPath);
    }

    /// <summary>Whether every item is directly in <paramref name="folder"/>; those of search results come from several.</summary>
    public bool AreAllIn(string folder) => PathHelper.AreAllIn(Files, folder);
}

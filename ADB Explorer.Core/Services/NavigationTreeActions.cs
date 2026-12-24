namespace ADB_Explorer.Services;

/// <summary>How a tree node or listed item shows a pending cut or copy of it.</summary>
public enum NodeCutState
{
    None = 0,
    Copy = 1,
    Move = 2,
}

/// <summary>
/// What the navigation tree asks of the UI: the active tab's explorer state, navigation, icons and file actions.
/// Each app derives from this; the defaults do nothing.
/// </summary>
public class NavigationTreeActions
{
    public virtual bool IsDriveViewVisible => false;

    public virtual bool IsSearchMode => false;

    public virtual bool IsAppDrive => false;

    public virtual bool IsRecycleBin => false;

    public virtual bool IsTemp => false;

    public virtual bool IsArchive => false;

    public virtual bool ListingInProgress => false;

    /// <summary>Set while a tree node is being renamed.</summary>
    public virtual bool IsExplorerEditing { get; set; }

    /// <summary>The active tab's current folder as its listing resolved it, or <see langword="null"/>.</summary>
    public virtual FileClassBase? CurrentLocation => null;

    /// <summary>Set while a tab switches device, when tree selection changes come from the switch.</summary>
    public virtual bool IsSwitchingTabDevice => false;

    /// <summary>Opens <paramref name="device"/> in the active tab, then <paramref name="location"/> on it, or its drives.</summary>
    public virtual void SwitchTabToDevice(LogicalDeviceViewModel device, AdbLocation? location) { }

    public virtual void OpenDeviceInNewTab(LogicalDeviceViewModel device, AdbLocation? location) { }

    public virtual void Navigate(AdbLocation location) { }

    public virtual void UpdateRecycledItemsCount(LogicalDeviceViewModel device) { }

    /// <summary>Renames a folder node or creates its temporary new folder, with <paramref name="text"/> as the name.</summary>
    public virtual void RenameNode(NavigationTreeNode node, string text) { }

    public virtual NodeCutState GetCutState(NavigationTreeNode node) => NodeCutState.None;

    /// <summary>A file item the app's lists use, for a tree folder or archive.</summary>
    public virtual FileClassBase CreateFile(string name, string path, AbstractFile.FileType type, bool isLink = false, bool isTemp = false)
        => new(name, path, type, isLink, isTemp: isTemp);

    // Icons are the UI framework's image objects
    public virtual object? DeviceIcon() => null;

    public virtual object? DriveIcon(DriveViewModel drive) => null;

    public virtual object? FolderIcon(string path, string? deviceId) => null;

    public virtual object? FileIcon(FileClassBase file) => null;

    public virtual object? FileIconOverlay(FileClassBase file) => null;
}

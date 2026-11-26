namespace ADB_Explorer.Services;

/// <summary>The Windows app's answers to what the navigation tree asks of the UI.</summary>
public sealed class WpfNavigationTreeActions : NavigationTreeActions
{
    public override bool IsDriveViewVisible => Data.FileActions.IsDriveViewVisible;

    public override bool IsSearchMode => Data.FileActions.IsSearchMode;

    public override bool IsAppDrive => Data.FileActions.IsAppDrive;

    public override bool IsRecycleBin => Data.FileActions.IsRecycleBin;

    public override bool IsTemp => Data.FileActions.IsTemp;

    public override bool IsArchive => Data.FileActions.IsArchive;

    public override bool ListingInProgress => Data.FileActions.ListingInProgress;

    public override bool IsExplorerEditing
    {
        get => Data.FileActions.IsExplorerEditing;
        set => Data.FileActions.IsExplorerEditing = value;
    }

    public override FileClassBase? CurrentLocation => Data.DirList?.CurrentLocation;

    public override bool IsSwitchingTabDevice => DeviceHelper.IsSwitchingTabDevice;

    public override void SwitchTabToDevice(LogicalDeviceViewModel device, AdbLocation? location)
    {
        Data.RuntimeSettings.PendingLocationAfterDeviceOpen = location;
        DeviceHelper.SwitchTabToDevice(device);
    }

    public override void OpenDeviceInNewTab(LogicalDeviceViewModel device, AdbLocation? location)
        => DeviceHelper.OpenDeviceInNewTab(device, location);

    public override void Navigate(AdbLocation location) => Data.RequestNavigation(location);

    public override void UpdateRecycledItemsCount(LogicalDeviceViewModel device) => TrashHelper.UpdateRecycledItemsCount(device);

    public override void RenameNode(NavigationTreeNode node, string text) => FileActionLogic.RenameTreeNode(node, text);

    public override NodeCutState GetCutState(NavigationTreeNode node)
    {
        if (Data.CopyPaste.PasteSource is CopyPasteService.DataSource.None
            || Data.CopyPaste.Files.Length == 0)
            return NodeCutState.None;

        if (!Data.CopyPaste.IsFromDevice(node.OwnerDevice))
            return NodeCutState.None;

        if (!Data.CopyPaste.ContainsPath(node.Path))
            return NodeCutState.None;

        return Data.CopyPaste.PasteState switch
        {
            DragDropEffects.Move => NodeCutState.Move,
            DragDropEffects.Copy => NodeCutState.Copy,
            _ => NodeCutState.None,
        };
    }

    public override FileClassBase CreateFile(string name, string path, AbstractFile.FileType type, bool isLink = false, bool isTemp = false)
        => new FileClass(name, path, type, isLink, isTemp: isTemp);

    public override object? DeviceIcon() => NavigationTreeNode.DeviceIcon();

    public override object? DriveIcon(DriveViewModel drive) => NavigationTreeNode.DriveIcon(drive);

    public override object? FolderIcon(string path, string? deviceId) => NavigationTreeNode.FolderIcon(path, deviceId);

    public override object? FileIcon(FileClassBase file) => (file as FileClass)?.Icon;

    public override object? FileIconOverlay(FileClassBase file) => (file as FileClass)?.IconOverlay;
}

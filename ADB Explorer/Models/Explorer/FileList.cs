namespace ADB_Explorer.Models;

/// <summary>
/// Per-session file browser (explorer tab, tree context target, or a future extra tab).
/// Adds the listing, selection and action state; selection- and location-dependent file actions read <see cref="Data.Active"/>.
/// </summary>
public class FileList : FileListBase
{
    public DirectoryLister? DirList { get; set; }

    public IEnumerable<FileClass> SelectedFiles { get; set; } = [];

    public IEnumerable<Package> SelectedPackages { get; set; } = [];

    public FileActionsEnable Actions { get; } = new();

    public static FileList? FromTreeNode(NavigationTreeNode node)
    {
        if (node.Device is not null)
            return null;

        var device = node.OwnerDevice;
        var drive = node.Drive;
        if (drive is null && !string.IsNullOrEmpty(node.Path))
            drive = DriveHelper.GetCurrentDrive(node.Path, device);

        var list = new FileList
        {
            Device = device,
            CurrentDrive = drive,
            ForbidDestructive = node.Drive is not null
                || drive?.Type is AbstractDrive.DriveType.Root
                || node.IsSavedLocation,
            ForbidPaste = node.Drive?.Type is AbstractDrive.DriveType.Root,
            ForbidNew = node.IsSavedLocation,
        };

        list.Actions.RemoveSavedLocationEnabled = node.IsSavedLocation;
        list.Actions.AddSavedLocationEnabled = CanAddSavedLocation(node);

        if (drive?.Type is AbstractDrive.DriveType.Package)
        {
            list.Path = node.Path;
            list.SelectedPackages = [];
            list.Actions.IsExplorerVisible = true;
            list.Actions.IsAppDrive = true;
            return list;
        }

        if (drive?.Type is AbstractDrive.DriveType.Trash)
        {
            list.Path = AdbExplorerConst.RECYCLE_PATH;
            list.Actions.IsExplorerVisible = true;
            list.Actions.IsRecycleBin = true;
            return list;
        }

        var folder = FindListedFile(node.Path, device)
            ?? new FileClass(FileHelper.GetFullName(node.Path), node.Path, AbstractFile.FileType.Folder);

        list.SelectedFiles = [folder];
        list.Path = FileHelper.GetParentPath(node.Path);
        list.Actions.IsExplorerVisible = true;
        list.CanWrite = DriveHelper.GetRestrictions(node.Path, device).ReadOnly is not true;
        return list;
    }

    /// <summary>A folder or storage drive (not a saved shortcut) whose path isn't saved for its device yet.</summary>
    private static bool CanAddSavedLocation(NavigationTreeNode node)
    {
        if (node.IsSavedLocation || node.IsTemp || !(node.IsFolderNode || node.IsLogicalDriveNode))
            return false;

        if (node.OwnerDevice?.SavedLocationsKey is not { } deviceId
            || AdbLocation.LocationFromString(node.Path) is not Navigation.SpecialLocation.None)
            return false;

        return !FileActionLogic.IsSavedLocation(deviceId, node.Path);
    }

    private static FileClass? FindListedFile(string path, LogicalDeviceViewModel? device)
    {
        if (device is not null && Data.Files.Device is { } open && open.ID != device.ID)
            return null;

        return Data.Files.DirList?.FileList?.FirstOrDefault(file =>
            NavigationTreeNode.PathsEqual(file.FullPath, path));
    }
}

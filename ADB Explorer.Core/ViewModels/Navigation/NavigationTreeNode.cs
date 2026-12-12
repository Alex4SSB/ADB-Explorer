namespace ADB_Explorer.ViewModels;

public partial class NavigationTreeNode : ObservableObject
{
    private readonly Action<NavigationTreeNode>? _onUserSelect;
    private readonly Action<NavigationTreeNode>? _onExpanded;
    private bool _suppressSelectionCallback;

    public static int SuppressUserSelectFromExpander;

    public static int SuppressUserSelectFromEdit;

    public DriveViewModel? Drive { get; }

    public LogicalDeviceViewModel? Device { get; }

    public LogicalDeviceViewModel? OwnerDevice { get; }

    public bool AlwaysExpandable { get; }

    public bool ChildrenLoaded { get; set; }

    [ObservableProperty]
    public partial bool ChildrenLoading { get; set; }

    public int ChildrenLoadEpoch { get; set; }

    public string Path { get; private set; }

    public ObservableList<NavigationTreeNode> Children { get; } = [];

    [ObservableProperty]
    public partial string DisplayName { get; set; }

    [ObservableProperty]
    public partial object? Icon { get; set; }

    [ObservableProperty]
    public partial object? IconOverlay { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool ShowSeparator { get; set; }

    [ObservableProperty]
    public partial bool CanExpand { get; set; }

    [ObservableProperty]
    public partial bool IsContextTarget { get; set; }

    [ObservableProperty]
    public partial bool IsDragOver { get; set; }

    [ObservableProperty]
    public partial bool IsDragSource { get; set; }

    [ObservableProperty]
    public partial NodeCutState CutState { get; set; }

    [ObservableProperty]
    public partial bool IsInEditMode { get; set; }

    [ObservableProperty]
    public partial bool IsRenameUnixLegal { get; set; }

    [ObservableProperty]
    public partial bool IsRenameNamingLegal { get; set; }

    [ObservableProperty]
    public partial bool IsRenameWindowsLegal { get; set; }

    [ObservableProperty]
    public partial bool IsRenameDriveRootLegal { get; set; }

    [ObservableProperty]
    public partial bool IsRenameUnique { get; set; }

    public bool IsTemp { get; set; }

    /// <summary>A saved-location entry shown above the device's drives, not an actual drive-tree folder.</summary>
    public bool IsSavedLocation { get; set; }

    public FileClassBase? File { get; set; }

    public bool IsRtlName => TextDirection.ContainsRtl(DisplayName);

    public bool IsLogicalDriveNode => Drive is LogicalDriveViewModel
        || Drive?.Type is AbstractDrive.DriveType.Temp;

    public bool IsFolderNode => Device is null && Drive is null;

    public string DropTargetPath
    {
        get
        {
            if (Drive?.LinkTargetPath is string link && !string.IsNullOrEmpty(link))
                return link;

            return Path;
        }
    }

    public NavigationTreeNode(
        string path,
        string displayName,
        object? icon,
        Action<NavigationTreeNode>? onUserSelect,
        DriveViewModel? drive = null,
        LogicalDeviceViewModel? device = null,
        LogicalDeviceViewModel? ownerDevice = null,
        Action<NavigationTreeNode>? onExpanded = null)
    {
        Path = path;
        DisplayName = displayName;
        Icon = icon;
        Drive = drive;
        Device = device;
        OwnerDevice = ownerDevice ?? device;
        _onUserSelect = onUserSelect;
        _onExpanded = onExpanded;
        AlwaysExpandable = drive?.Type is AbstractDrive.DriveType.Root or AbstractDrive.DriveType.Internal;

        if (AlwaysExpandable)
            CanExpand = true;
        else if (drive is not null
                 && drive.Type is not AbstractDrive.DriveType.Package
                 && drive.Type is not AbstractDrive.DriveType.Trash)
            CanExpand = true;
        else if (drive is null && device is null)
            CanExpand = true;

        if (drive is not null)
            drive.PropertyChanged += Drive_PropertyChanged;

        if (device is not null)
            device.PropertyChanged += Device_PropertyChanged;
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
            _onExpanded?.Invoke(this);
    }

    partial void OnDisplayNameChanged(string value)
        => OnPropertyChanged(nameof(IsRtlName));

    partial void OnIsSelectedChanged(bool value)
    {
        if (_suppressSelectionCallback)
            return;

        if (SuppressUserSelectFromExpander > 0 || SuppressUserSelectFromEdit > 0)
        {
            if (value)
                SetSelected(false);
            return;
        }

        if (value)
            _onUserSelect?.Invoke(this);
    }

    public void SetSelected(bool selected)
    {
        _suppressSelectionCallback = true;
        IsSelected = selected;
        _suppressSelectionCallback = false;
    }

    public void UpdatePath(string path) => Path = path;

    public void Detach()
    {
        if (Drive is not null)
            Drive.PropertyChanged -= Drive_PropertyChanged;

        if (Device is not null)
            Device.PropertyChanged -= Device_PropertyChanged;

        foreach (var child in Children)
            child.Detach();
    }

    public NavigationTreeNode? FindChild(string path)
        => Children.FirstOrDefault(child => PathsEqual(child.Path, path));

    public bool IsDirectChildPath(string childPath)
    {
        var parentPath = PathHelper.GetParentPath(childPath);

        if (Drive is not null)
            return IsDriveRootPath(parentPath, Drive) || PathsEqual(parentPath, Path);

        return PathsEqual(parentPath, Path);
    }

    public static string FolderDisplayName(string path, string? deviceId = null)
    {
        deviceId ??= CoreData.GetActiveDeviceId();

        if (ArchivePath.IsArchivePath(path, deviceId))
            return ArchivePath.GetBreadcrumbLabel(path, deviceId);

        return PathHelper.GetFullName(path);
    }

    public static bool PathsEqual(string? left, string? right, string? deviceId = null)
    {
        if (left is null || right is null)
            return false;

        if (left == right)
            return true;

        var a = NormalizePath(left, deviceId);
        var b = NormalizePath(right, deviceId);
        if (a == b)
            return true;

        var leftRelative = RelativeToInternalRoot(a);
        var rightRelative = RelativeToInternalRoot(b);
        if (leftRelative is null || rightRelative is null)
            return false;

        return leftRelative == rightRelative;
    }

    /// <summary>
    /// The part of <paramref name="path"/> below <paramref name="parent"/> ("" when equal, else starting with '/'),
    /// or null when it isn't inside it. Internal storage aliases (/sdcard, /storage/emulated/0) count as one.
    /// </summary>
    public static string? PathBelow(string path, string parent, string? deviceId = null)
    {
        if (PathsEqual(path, parent, deviceId))
            return "";

        var current = NormalizePath(path, deviceId);
        var root = NormalizePath(parent, deviceId);
        if (current.StartsWith($"{root}/", StringComparison.Ordinal))
            return current[root.Length..];

        var currentRelative = RelativeToInternalRoot(current);
        var rootRelative = RelativeToInternalRoot(root);
        if (currentRelative is null || rootRelative is null)
            return null;

        if (rootRelative == "")
            return currentRelative == "" ? "" : $"/{currentRelative}";

        if (currentRelative.StartsWith($"{rootRelative}/", StringComparison.Ordinal))
            return currentRelative[rootRelative.Length..];

        return null;
    }

    public static string NormalizePath(string path, string? deviceId = null)
    {
        if (string.IsNullOrEmpty(path) || path == "/")
            return path;

        deviceId ??= CoreData.GetActiveDeviceId();
        if (ArchivePath.IsArchivePath(path, deviceId))
            return path;

        return path.TrimEnd('/');
    }

    public static bool IsDriveRootPath(string path, DriveViewModel drive)
    {
        if (PathsEqual(path, drive.Path))
            return true;

        if (drive.LinkTargetPath is string link && PathsEqual(path, link))
            return true;

        if (drive.Type is AbstractDrive.DriveType.Internal)
        {
            return AdbExplorerConst.DRIVE_TYPES.Any(kv =>
                kv.Value is AbstractDrive.DriveType.Internal && path == kv.Key);
        }

        return false;
    }

    private void Device_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Device is null)
            return;

        if (e.PropertyName is nameof(LogicalDeviceViewModel.Name)
            or nameof(LogicalDeviceViewModel.UseIdForName)
            or nameof(LogicalDeviceViewModel.BrandName))
        {
            DisplayName = Device.Name;
        }
    }

    private void Drive_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Drive is null)
            return;

        if (e.PropertyName is nameof(DriveViewModel.Type) or nameof(DriveViewModel.IsTrashEmpty))
        {
            DisplayName = Drive.DisplayName;
            Icon = CoreData.TreeActions.DriveIcon(Drive);
        }
        else if (e.PropertyName is nameof(VirtualDriveViewModel.ItemsCount)
                 && Drive.Type is AbstractDrive.DriveType.Trash)
        {
            Icon = CoreData.TreeActions.DriveIcon(Drive);
        }
    }

    private static string? RelativeToInternalRoot(string path)
    {
        if (!AdbExplorerConst.IsInternalStoragePath(path))
            return null;

        var roots = AdbExplorerConst.DRIVE_TYPES
            .Where(kv => kv.Value is AbstractDrive.DriveType.Internal)
            .Select(kv => kv.Key)
            .OrderByDescending(key => key.Length);

        foreach (var root in roots)
        {
            if (path == root)
                return "";

            if (path.StartsWith($"{root}/", StringComparison.Ordinal))
                return path[(root.Length + 1)..];
        }

        return null;
    }
}

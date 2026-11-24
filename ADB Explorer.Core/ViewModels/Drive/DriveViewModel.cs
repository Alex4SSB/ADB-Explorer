namespace ADB_Explorer.ViewModels;

public partial class DriveViewModel : AbstractDrive, IBrowserItem
{
    #region Full properties

    [ObservableProperty]
    public partial Drive Drive { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = false;

    /// <summary>A drag that may drop onto this drive is over its card.</summary>
    [ObservableProperty]
    public partial bool IsDragOver { get; set; }

    #endregion

    #region Read only properties

    public string Path => Drive.Path;
    public string? LinkTargetPath => (Drive as LogicalDrive)?.LinkTargetPath;

    public new DriveType Type => Drive.Type;

    public new string DisplayName => Drive.DisplayName;

    public DriveRestrictions Restrictions => DriveRestrictions.From(FSInfo?.Options);

    public bool HasDriveRestrictions => Restrictions.HasAny;

    public string RestrictionsTooltip => Restrictions.GetTooltipText();

    [ObservableProperty]
    public partial Models.FileSystemInfo? FSInfo { get; set; }

    partial void OnFSInfoChanged(Models.FileSystemInfo? value)
    {
        OnPropertyChanged(nameof(BlockDevice));
        OnPropertyChanged(nameof(FileSystem));
        OnPropertyChanged(nameof(MountPoint));
        OnPropertyChanged(nameof(MountOptions));
        OnPropertyChanged(nameof(HasDriveRestrictions));
        OnPropertyChanged(nameof(RestrictionsTooltip));
    }

    public string BlockDevice => FSInfo?.BlockDev;
    public string FileSystem => FSInfo?.FileSystemType;
    public string MountPoint => FSInfo?.MountPoint;
    public string[] MountOptions => FSInfo?.Options;

    /// <summary>Whether this is a trash drive with nothing in it; drive icons show an empty bin.</summary>
    public bool IsTrashEmpty => this is VirtualDriveViewModel { ItemsCount: null or <= 0 };

    #endregion

    #region Commands

    public BaseAction BrowseCommand { get; private set; }
    
    #endregion

    public DriveViewModel(Drive drive)
    {
        Drive = drive;

        BrowseCommand = new(() => true, () => CoreData.DeviceActions.BrowseDrive(this));
    }

    public void SetType(DriveType type)
    {
        if (Drive.Type != type)
        {
            Drive.Type = type;
            OnPropertyChanged(nameof(Type));
            OnPropertyChanged(nameof(DisplayName));
        }
    }
}

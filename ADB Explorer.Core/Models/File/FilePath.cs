namespace ADB_Explorer.Models;

public class FilePath : AbstractFile, IBaseFile
{
    public FilePathType PathType { get; set; }

    public SpecialFileType SpecialType { get; protected set; }

    public bool IsRegularFile => SpecialType.HasFlag(SpecialFileType.Regular);

    public bool IsDirectory => SpecialType.HasFlag(SpecialFileType.Folder);

    private string _fullPath = "";
    public string FullPath
    {
        get => _fullPath;
        protected set => SetProperty(ref _fullPath, value);
    }

    public string ParentPath => PathHelper.GetParentPath(FullPath);

    private string _fullName = "";
    public string FullName
    {
        get => _fullName;
        protected set => SetProperty(ref _fullName, value);
    }

    public string NoExtName => IsRegularFile ? FullName[..^Extension.Length] : FullName;

    public bool NameIsRtl => TextDirection.ContainsRtl(NoExtName);

    public bool ExtensionIsRtl => TextDirection.ContainsRtl(Extension);

    public string DisplayName
    {
        get
        {
            var noExtName = NoExtName;
            return CoreData.Settings.ShowExtensions ? $"{noExtName}{Extension}" : noExtName;
        }
    }

    public bool IsRtlName => TextDirection.ContainsRtl(FullName);

    /// <summary>The OS shell object a local path was made from (a Vanara <c>ShellItem</c> on Windows); absent for Android paths.</summary>
    public object? PlatformItem { get; set; }

    public bool IsHidden => IsHiddenName(FullName);

    /// <summary>A dot file or folder, hidden on Android by convention.</summary>
    public static bool IsHiddenName(string name) => name.StartsWith('.');

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>
    /// Returns the extension (including the period ".").<br />
    /// Returns an empty string if file has no extension.
    /// </summary>
    public virtual string Extension => PathHelper.GetExtension(FullName);

    public long? ShellLsSize
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                OnShellLsSizeChanged(value);
        }
    } = null;

    protected virtual void OnShellLsSizeChanged(long? value) { }

    public void UpdateSizeFromShell(CancellationToken cancellationToken)
    {
        if (PathType is not FilePathType.Android)
            return;

        var deviceId = CoreData.GetActiveDeviceId();
        if (deviceId is null || !ShellCommands.StatExists(deviceId))
            return;

        var res = AdbService.ExecuteDeviceAdbShellCommand(deviceId,
                                                          "stat",
                                                          out string stdout,
                                                          out _,
                                                          cancellationToken,
                                                          "-c",
                                                          "%s",
                                                          AdbService.EscapeAdbShellString(FullPath));

        if (res != 0 || string.IsNullOrEmpty(stdout)
            || !long.TryParse(stdout.Trim(), out long size))
        {
            ShellLsSize = -1;
            return;
        }

        ShellLsSize = size;
    }

    /// <summary>A local path the OS shell described; <paramref name="platformItem"/> is the shell object it came from.</summary>
    protected FilePath((string FullPath, string FullName, bool IsFolder) local, object platformItem)
    {
        PlatformItem = platformItem;
        PathType = FilePathType.Windows;
        FullPath = local.FullPath;
        FullName = local.FullName;
        SpecialType = local.IsFolder ? SpecialFileType.Folder : SpecialFileType.Regular;
    }

    public FilePath(string androidPath,
                    string fullName = "",
                    FileType fileType = FileType.File)
    {
        PathType = FilePathType.Android;

        FullPath = androidPath;
        FullName = string.IsNullOrEmpty(fullName) ? PathHelper.GetFullName(androidPath) : fullName;

        SpecialType = fileType switch
        {
            FileType.Folder => SpecialFileType.Folder,
            FileType.Unknown => SpecialFileType.Unknown,
            FileType.BrokenLink => SpecialFileType.BrokenLink,
            FileType.Gallery => SpecialFileType.Gallery,
            FileType.EnterFolder => SpecialFileType.EnterFolder,
            _ => SpecialFileType.Regular,
        };

        if (fileType is FileType.File)
        {
            var ext = PathHelper.GetExtension(FullName).ToUpper();
            if (AdbExplorerConst.APK_NAMES.Contains(ext))
                SpecialType |= SpecialFileType.Apk;

            if (AdbExplorerConst.ARCHIVE_NAMES.Contains(ext))
                SpecialType |= SpecialFileType.Archive;
        }
    }

    public virtual void UpdatePath(string newPath)
    {
        FullPath = newPath;
        FullName = PathHelper.GetFullName(newPath);

        OnPropertyChanged(nameof(NoExtName));
        OnPropertyChanged(nameof(DisplayName));
    }

    /// <summary>
    /// Returns the relation of the <paramref name="other"/> file to <see langword="this"/> file.<br />
    /// Example: File.RelationFrom(File.Parent) = Ancestor
    /// </summary>
    public RelationType RelationFrom(FilePath other) => Relation(other.FullPath);

    public RelationType Relation(string other) => PathHelper.RelationFrom(FullPath, other);

    public override string ToString()
    {
        return FullName;
    }
}

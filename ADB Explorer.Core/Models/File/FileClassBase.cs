namespace ADB_Explorer.Models;

/// <summary>
/// A file or folder as a listing describes it: name, type, size, times, owner and permissions.
/// The Windows app derives its <c>FileClass</c> from this, adding icons, view-models and drag and drop.
/// </summary>
public partial class FileClassBase : FilePath, IFileStat, IBrowserItem
{
    /// <summary>Owning device, set at the main listing construction sites.</summary>
    public LogicalDeviceViewModel? Device { get; set; }

    #region Notify Properties

    [ObservableProperty]
    public partial long? Size { get; set; }

    partial void OnSizeChanged(long? value) => OnSizeOrShellSizeChanged();

    protected override void OnShellLsSizeChanged(long? value) => OnSizeOrShellSizeChanged();

    /// <summary>Runs when <see cref="Size"/> or <see cref="FilePath.ShellLsSize"/> changes.</summary>
    protected virtual void OnSizeOrShellSizeChanged() { }

    [ObservableProperty]
    public partial UnixFileMode? Permissions { get; set; }

    [ObservableProperty]
    public partial int? OwnerUid { get; set; }

    [ObservableProperty]
    public partial int? OwnerGid { get; set; }

    public AccessMask? ProbedAccess { get; set; }

    public AccessMask EffectiveAccess { get; set; }

    public bool CanWriteLocation => EffectiveAccess.HasFlag(AccessMask.Write);

    private bool _isLink;
    public bool IsLink
    {
        get => _isLink;
        set
        {
            if (SetProperty(ref _isLink, value))
                UpdateSpecialType();
        }
    }

    [ObservableProperty]
    public partial string LinkTarget { get; set; } = "";

    [ObservableProperty]
    public partial bool IsIconPlaceholder { get; set; }

    /// <summary>Files support F2 / delayed-click rename in icon view; packages do not.</summary>
    public bool SupportsIconRename => true;

    private FileType _type;
    public FileType Type
    {
        get => _type;
        set
        {
            if (SetProperty(ref _type, value))
                UpdateSpecialType();
        }
    }

    [ObservableProperty]
    public partial string? User { get; set; }

    [ObservableProperty]
    public partial string? Group { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? LastAccessTime { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? CreationTime { get; set; }

    /// <summary>True after <c>stat</c> has been run for creation time (whether or not a value was parsed).</summary>
    [ObservableProperty]
    public partial bool IsCreationTimeResolved { get; set; }

    /// <summary>The listing (LIS2) gave this item's access time and owner ids, so the selection stat may be skipped.</summary>
    public bool HasListingStat { get; private set; }

    // A reset means the item changed since it was listed
    partial void OnIsCreationTimeResolvedChanged(bool value)
    {
        if (!value)
            HasListingStat = false;
    }

    public long? CompressedSize { get; set; }

    public string? CompressionMethod { get; set; }

    public string? CompressionRatio { get; set; }

    public string? Crc32 { get; set; }

    public DateTime? ModifiedTime
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                OnModifiedTimeChanged();
        }
    } = null;

    public DateTimeOffset? ModifiedTimeWithOffset
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                OnModifiedTimeChanged();
        }
    } = null;

    /// <summary>Runs when <see cref="ModifiedTime"/> or <see cref="ModifiedTimeWithOffset"/> changes.</summary>
    protected virtual void OnModifiedTimeChanged() { }

    public double? UnixTime => ModifiedTime.ToUnixTime();

    #endregion

    public bool IsTemp { get; set; }

    public FileNameSort SortName { get; protected set; }

    #region Read Only Properties

    /// <summary>The path as the device's media database names it: the open drive's link target for its link path.</summary>
    public virtual string ParsedFullPath => DrivePaths.ToLinkTarget(FullPath, CoreData.GetActiveDevice());

    public bool IsApk => AdbExplorerConst.APK_NAMES.Contains(Extension.ToUpper());

    public bool IsInstallApk => Array.IndexOf(AdbExplorerConst.INSTALL_APK, Extension.ToUpper()) > -1;

    /// <summary>
    /// Returns the extension (including the period ".") of a regular file.<br />
    /// Returns an empty string if file has no extension, or is not a regular file.
    /// </summary>
    public override string Extension => Type is FileType.File ? base.Extension : "";

    #endregion

    public FileClassBase(FolderTree treeItem)
        : this("",
               treeItem.Name,
               treeItem.IsFolder ? FileType.Folder : FileType.File,
               size: treeItem.Size,
               modifiedTime: treeItem.Date.FromUnixTime())
    { }

    public FileClassBase(
        string fileName,
        string path,
        FileType type,
        bool isLink = false,
        long? size = null,
        DateTime? modifiedTime = null,
        bool isTemp = false,
        UnixFileMode? permissions = null)
        : base(path, fileName, type)
    {
        Type = type;
        Size = size;
        ModifiedTime = modifiedTime;
        IsLink = isLink;
        IsTemp = isTemp;
        Permissions = permissions;

        SortName = new(FullName);
    }

    public FileClassBase(FileClassBase other)
        : this(other.FullName, other.FullPath, other.Type, other.IsLink, other.Size, other.ModifiedTime, other.IsTemp, other.Permissions)
    {
        User = other.User;
        Group = other.Group;
        OwnerUid = other.OwnerUid;
        OwnerGid = other.OwnerGid;
        ProbedAccess = other.ProbedAccess;
        EffectiveAccess = other.EffectiveAccess;
        LastAccessTime = other.LastAccessTime;
        CreationTime = other.CreationTime;
        ModifiedTimeWithOffset = other.ModifiedTimeWithOffset;
        LinkTarget = other.LinkTarget;
        CompressedSize = other.CompressedSize;
        CompressionMethod = other.CompressionMethod;
        CompressionRatio = other.CompressionRatio;
        Crc32 = other.Crc32;
    }

    public FileClassBase(FilePath other)
        : this(other.FullName, other.FullPath, other.IsDirectory ? FileType.Folder : FileType.File)
    { }

    /// <summary>A local item the OS shell described; <paramref name="platformItem"/> is the shell object it came from.</summary>
    protected FileClassBase((string FullPath, string FullName, bool IsFolder) local, object platformItem)
        : base(local, platformItem)
    {
        Type = IsDirectory ? FileType.Folder : FileType.File;
        SortName = new(FullName);
    }

    /// <summary>An item from a device listing.</summary>
    public FileClassBase(FileStat fileStat)
        : this(fileStat.FullName, fileStat.FullPath, fileStat.Type, fileStat.IsLink, fileStat.Size, fileStat.ModifiedTime, permissions: fileStat.Permissions)
    {
        CompressedSize = fileStat.CompressedSize;
        CompressionMethod = fileStat.CompressionMethod;
        CompressionRatio = fileStat.CompressionRatio;
        Crc32 = fileStat.Crc32;

        if (fileStat.AccessTime is { } accessTime && fileStat.OwnerUid is int uid && fileStat.OwnerGid is int gid)
        {
            LastAccessTime = accessTime.ToLocalTime();
            OwnerUid = uid;
            OwnerGid = gid;
            HasListingStat = true;
        }
    }

    public override void UpdatePath(string androidPath)
    {
        base.UpdatePath(androidPath);
        UpdateType();

        SortName = new(FullName);
    }

    /// <summary>Refreshes everything that follows the name, type and link state.</summary>
    public virtual void UpdateType() => UpdateSpecialType();

    public void UpdateSpecialType()
    {
        SpecialType = Type switch
        {
            FileType.Folder => SpecialFileType.Folder,
            FileType.Unknown => SpecialFileType.Unknown,
            FileType.BrokenLink => SpecialFileType.BrokenLink,
            FileType.Gallery => SpecialFileType.Gallery,
            FileType.EnterFolder => SpecialFileType.EnterFolder,
            _ => SpecialFileType.Regular
        };

        if (IsApk)
            SpecialType |= SpecialFileType.Apk;

        if (Type is FileType.File && AdbExplorerConst.ARCHIVE_NAMES.Contains(Extension.ToUpperInvariant()))
            SpecialType |= SpecialFileType.Archive;

        if (IsLink && Type is not FileType.BrokenLink)
            SpecialType |= SpecialFileType.LinkOverlay;
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        // Refresh after the new value is stored — UpdateType reads Type / FullName / IsLink.
        if (e.PropertyName is nameof(FullName) or nameof(Type) or nameof(IsLink))
            UpdateType();
    }
}

/// <summary>Sorts names the way the OS file manager does, with digit runs compared as numbers.</summary>
public partial class FileNameSort(string name) : IComparable
{
    public string Name { get; } = name;

    public override string ToString()
    {
        return Name;
    }

    public int CompareTo(object? obj)
    {
        if (obj is not FileNameSort other)
            return 0;

        return Compare(Name, other.Name);
    }

    public static int Compare(string? x, string? y)
    {
        if (OperatingSystem.IsWindows())
            return StrCmpLogicalW(x ?? "", y ?? "");

        return NaturalCompare(x ?? "", y ?? "");
    }

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int StrCmpLogicalW(string psz1, string psz2);

    private static int NaturalCompare(string x, string y)
    {
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                int startX = i, startY = j;
                while (i < x.Length && char.IsAsciiDigit(x[i]))
                    i++;

                while (j < y.Length && char.IsAsciiDigit(y[j]))
                    j++;

                var numberX = x[startX..i].TrimStart('0');
                var numberY = y[startY..j].TrimStart('0');

                if (numberX.Length != numberY.Length)
                    return numberX.Length.CompareTo(numberY.Length);

                var digits = string.CompareOrdinal(numberX, numberY);
                if (digits != 0)
                    return digits;

                continue;
            }

            var chars = string.Compare(x, i, y, j, 1, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
            if (chars != 0)
                return chars;

            i++;
            j++;
        }

        return (x.Length - i).CompareTo(y.Length - j);
    }
}

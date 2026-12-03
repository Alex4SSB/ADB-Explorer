using Vanara.PInvoke;
using Vanara.Windows.Shell;

namespace ADB_Explorer.Models;

public partial class FileClass : FilePath, IFileStat, IBrowserItem
{
    /// <summary>Owning device, set at the main listing construction sites (not yet consulted by anything - groundwork for per-tab devices).</summary>
    public LogicalDeviceViewModel? Device { get; set; }

    #region Notify Properties

    public string ParsedFullPath => Data.CurrentDrive?.LinkTargetPath is null
        ? FullPath
        : FullPath.Replace(Data.CurrentDrive.Path, Data.CurrentDrive.LinkTargetPath);

    /// <summary>Search-results path display: relative to the search's origin folder when enabled, absolute otherwise.</summary>
    public string SearchDisplayPath =>
        Data.FileActions.IsSearchMode && !string.IsNullOrEmpty(Data.SearchOriginPath)
            ? FileHelper.ExtractRelativePath(ParentPath, Data.SearchOriginPath, isSearchMode: true)
            : FullPath;

    [ObservableProperty]
    public partial long? Size { get; set; }

    partial void OnSizeChanged(long? value)
    {
        _folderViewModel?.OnSizeChanged();
        _iconViewModel?.OnSizeChanged();
    }

    protected override void OnShellLsSizeChanged(long? value)
    {
        _folderViewModel?.OnSizeChanged();
        _iconViewModel?.OnSizeChanged();
    }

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
            {
                _folderViewModel?.OnModifiedTimeChanged();
                _iconViewModel?.OnModifiedTimeChanged();
            }
        }
    } = null;

    public DateTimeOffset? ModifiedTimeWithOffset
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                _folderViewModel?.OnModifiedTimeChanged();
                _iconViewModel?.OnModifiedTimeChanged();
            }
        }
    } = null;

    public double? UnixTime => ModifiedTime.ToUnixTime();

    private BitmapSource? _icon = null;
    public BitmapSource Icon
    {
        get
        {
            if (_icon is null)
                GetIcon();

            return _icon;
        }
    }

    private BitmapSource? _apkIcon;
    public BitmapSource? ApkIcon => _apkIcon;

    public void ApplyApkIcon(BitmapSource icon)
    {
        if (icon is null || ReferenceEquals(_apkIcon, icon))
            return;

        _apkIcon = icon;
        GetIcon();
        OnPropertyChanged(nameof(ApkIcon));
        OnPropertyChanged(nameof(LargeIcon));
        OnPropertyChanged(nameof(DragImage));
        _iconViewModel?.OnApkIconChanged();
    }

    [ObservableProperty]
    public partial BitmapSource? IconOverlay { get; set; } = null;

    public BitmapSource DragImage
    {
        get
        {
            // Parsed APK launcher icons take priority over shell / thumbnail placeholders.
            if (ApkIcon is not null)
                return ApkIcon;

            if (Data.Settings.ThumbsMode is not AppSettings.ThumbnailMode.Off
                && CacheThumbnail?.Image is BitmapSource cached)
                return cached;

            return Data.Settings.ThumbsMode > AppSettings.ThumbnailMode.IconViewOnly
                ? LargeIcon
                : LargeFileIcon;
        }
    }

    public BitmapSource LargeIcon =>
        ApkIcon
        ?? (Data.Settings.ThumbsMode is AppSettings.ThumbnailMode.Off
            ? LargeFileIcon
            : CacheThumbnail?.Image ?? LargeFileIcon);

    private BitmapSource LargeFileIcon => ApkIcon ?? FileIconProvider.GetImage(this, 120).First();

    public ThumbnailService.Thumbnail? CacheThumbnail => ThumbnailService.GetPaneThumbnail(this);

    public void BeginLoadCacheThumbnail() =>
        ThumbnailService.BeginPaneThumbnailLoad(this, ThumbnailService.ThumbnailSize.Drag, scaleWithDpi: false);

    public void CancelCacheThumbnailLoading() => ThumbnailService.CancelPaneThumbnailLoad(this);

    internal void NotifyPaneThumbnailChanged()
    {
        OnPropertyChanged(nameof(CacheThumbnail));
        OnPropertyChanged(nameof(LargeIcon));
        OnPropertyChanged(nameof(DragImage));
    }

    public BitmapSource FileIcon32 => FileIconProvider.GetImage(this, 32).First();

    private FileIconViewModel? _iconViewModel;
    public FileIconViewModel IconViewModel 
        => _iconViewModel ??= new FileIconViewModel(this);

    public void DisposeIconViewModel()
    {
        _iconViewModel?.Dispose();
        _iconViewModel = null;
    }

    public void InvalidateIconViewModelThumbnail() => _iconViewModel?.InvalidateThumbnail();

    private FolderViewModel? _folderViewModel;
    public FolderViewModel FolderViewModel
        => _folderViewModel ??= new FolderViewModel(this);

    public void DisposeFolderViewModel()
    {
        _folderViewModel?.Dispose();
        _folderViewModel = null;
    }

    public FileViewModelBase ActiveViewModel => FolderViewModel.IsInEditMode 
        ? FolderViewModel 
        : IconViewModel;

    [ObservableProperty]
    public partial DragDropEffects CutState { get; set; }

    private TrashIndexer? _trashIndex;
    public TrashIndexer? TrashIndex
    {
        get => _trashIndex;
        set
        {
            SetProperty(ref _trashIndex, value);
            if (value is not null && value.OriginalPath is not null)
            {
                FullName = FileHelper.GetFullName(value.OriginalPath);
                SortName = new(FullName);
                OnPropertyChanged(nameof(DisplayName));
                OnPropertyChanged(nameof(NoExtName));
            }
        }
    }

    #endregion

    public bool IsTemp { get; set; }

    public FileNameSort SortName { get; private set; }

    /// <summary>Tree fetched by the "View size" button or a drag/drop, reused by whichever needs it next.</summary>
    public FolderTree[]? CachedChildren { get; set; }

    /// <summary>Links and other non-regular files under the folder - not in <see cref="CachedChildren"/>, but still counted as files.</summary>
    public int CachedOtherCount { get; set; }

    public void CancelFolderSizeCalculation() => _folderViewModel?.CancelSizeCalculation();

    public FolderTree[]? GetChildren(string? deviceId = null)
    {
        if (!IsDirectory)
            return null;

        if (CachedChildren is not null)
            return CachedChildren;

        deviceId ??= Data.ActiveDevice?.ID;
        FolderTree[] tree;
        var otherCount = 0;

        if (deviceId is not null
            && ArchivePath.TryParse(FullPath, out var archivePath, out var internalPath, deviceId))
        {
            tree = ArchiveExtract.GetArchiveFolderTree(
                deviceId,
                archivePath,
                internalPath,
                Data.DeviceCts.Token);
        }
        else
        {
            tree = FileHelper.GetFolderTree([FullPath], out otherCount, cancellationToken: Data.DeviceCts.Token, deviceId: deviceId);
        }

        CachedChildren = tree;
        CachedOtherCount = otherCount;

        // A drag/drop also just fetched the tree - update the "View size" column with it, if shown.
        if (_folderViewModel is { } vm)
            App.SafeBeginInvoke(() => vm.SetCalculatedSizeFromTree(tree));

        return tree;
    }

    public IEnumerable<FileDescriptor>? Descriptors { get; private set; }

    /// <summary>Device temp root used when staging archive extract for pull; cleaned after VFDO completes.</summary>
    private string? _archivePullStagingRoot;

    #region Read Only Properties

    public bool IsApk => AdbExplorerConst.APK_NAMES.Contains(Extension.ToUpper());

    public bool IsInstallApk => Array.IndexOf(AdbExplorerConst.INSTALL_APK, Extension.ToUpper()) > -1;

    /// <summary>
    /// Returns the extension (including the period ".") of a regular file.<br />
    /// Returns an empty string if file has no extension, or is not a regular file.
    /// </summary>
    public override string Extension => Type is FileType.File ? base.Extension : "";

    #endregion

    public FileClass(FolderTree treeItem)
        : this("",
               treeItem.Name,
               treeItem.IsFolder ? FileType.Folder : FileType.File,
               size: treeItem.Size,
               modifiedTime: treeItem.Date.FromUnixTime())
    { }

    public FileClass(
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

        // Use a weak event pattern to prevent Settings from rooting this object
        WeakEventManager<INotifyPropertyChanged, PropertyChangedEventArgs>.AddHandler(
            Data.Settings, nameof(Data.Settings.PropertyChanged), OnSettingsPropertyChanged);
    }

    public FileClass(FileClass other)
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

    public FileClass(FilePath other)
        : this(other.FullName, other.FullPath, other.IsDirectory ? FileType.Folder : FileType.File)
    { }

    public FileClass(SyncFile other)
        : this(other.FullName,
               other.FullPath,
               other.IsDirectory ? FileType.Folder : FileType.File,
               other.SpecialType.HasFlag(SpecialFileType.LinkOverlay),
               other.Size,
               other.DateModified)
    { }

    public FileClass(ShellItem windowsPath)
        : base(windowsPath)
    {
        Type = IsDirectory ? FileType.Folder : FileType.File;
        IsLink = windowsPath.IsLink;

        SortName = new(FullName);

        if (!IsDirectory)
        {
            try
            {
                var info = new FileInfo(windowsPath.ParsingName);
                if (info.Exists)
                {
                    Size = info.Length;
                    ModifiedTime = info.LastWriteTime;
                }
                else // Not on the file system (a zip member, a file on a phone over MTP)
                    (Size, ModifiedTime) = FileHelper.GetShellSizeDate(windowsPath, false);
            }
            catch
            { }
        }
    }

    public FileClass(FileDescriptor fileDescriptor)
        : base(fileDescriptor.SourcePath ?? "", fileDescriptor.Name, fileDescriptor.IsDirectory ? FileType.Folder : FileType.File)
    {
        Size = fileDescriptor.Length;
        ModifiedTime = fileDescriptor.ChangeTimeUtc;
        Type = fileDescriptor.IsDirectory ? FileType.Folder : FileType.File;
        SortName = new(FullName);
    }

    public static FileClass GenerateAndroidFile(FileStat fileStat)
    {
        var file = new FileClass(
            fileName: fileStat.FullName,
            path: fileStat.FullPath,
            type: fileStat.Type,
            isLink: fileStat.IsLink,
            size: fileStat.Size,
            modifiedTime: fileStat.ModifiedTime,
            permissions: fileStat.Permissions)
        {
            CompressedSize = fileStat.CompressedSize,
            CompressionMethod = fileStat.CompressionMethod,
            CompressionRatio = fileStat.CompressionRatio,
            Crc32 = fileStat.Crc32
        };

        if (fileStat.AccessTime is { } accessTime && fileStat.OwnerUid is int uid && fileStat.OwnerGid is int gid)
        {
            file.LastAccessTime = accessTime.ToLocalTime();
            file.OwnerUid = uid;
            file.OwnerGid = gid;
            file.HasListingStat = true;
        }

        return file;
    }

    /// <summary>
    /// Fills what the selection stat would from the listing, once the owner ids have known names.
    /// Returns false when the stat is still needed.
    /// </summary>
    public bool TryResolveExtraInfoFromListing(LogicalDeviceViewModel? device)
    {
        if (!HasListingStat
            || device is null
            || OwnerUid is not int uid
            || OwnerGid is not int gid
            || !device.TryGetUnixNames(uid, gid, out var user, out var group))
            return false;

        var zone = device.TimeZone;

        User = user;
        Group = group;

        if (LastAccessTime is { } accessTime)
            LastAccessTime = InTimeZone(accessTime, zone);

        // With noatime the access time is never updated, so it stays the time the file was created.
        if (DriveHelper.HasNoAccessTime(FullPath))
            CreationTime = LastAccessTime;

        if (ModifiedTime is DateTime modified)
            ModifiedTimeWithOffset = InTimeZone(new DateTimeOffset(modified), zone);

        if (!IsDirectory && Size is long size && size >= 0)
            ShellLsSize ??= size;

        IsCreationTimeResolved = true;
        return true;
    }

    private static DateTimeOffset InTimeZone(DateTimeOffset time, TimeZoneInfo? zone)
    {
        if (zone is null)
            return time.ToLocalTime();

        return TimeZoneInfo.ConvertTime(time, zone);
    }

    public static FileClass BuildCurrentLocation(
        string path,
        LocationInfo? info,
        FileClass? source,
        ShellIdentity? identity,
        DriveRestrictions restrictions,
        string? deviceId = null)
    {
        FileClass location;
        if (source is not null && (source.FullPath == path || source.LinkTarget == path))
        {
            location = source;
        }
        else if (ArchivePath.TryParse(path, out var archivePath, out var internalPath, deviceId) && string.IsNullOrEmpty(internalPath))
        {
            location = new FileClass(
                FileHelper.GetFullName(archivePath),
                path,
                FileType.File);

            if (source is not null && source.FullPath == archivePath)
            {
                if (source.ShellLsSize is long shellLsSize && shellLsSize >= 0)
                    location.ShellLsSize = shellLsSize;

                location.Size = source.ShellLsSize is >= 0 ? source.ShellLsSize : source.Size;
            }
        }
        else
        {
            var name = ArchivePath.IsArchivePath(path, deviceId)
                ? ArchivePath.GetBreadcrumbLabel(path, deviceId)
                : FileHelper.GetFullName(path);

            location = new FileClass(
                name,
                path,
                FileType.Folder,
                permissions: info?.Permissions ?? source?.Permissions);
        }

        ApplyLocationInfo(location, info, identity, restrictions);
        return location;
    }

    public static void ApplyLocationInfo(
        FileClass location,
        LocationInfo? info,
        ShellIdentity? identity,
        DriveRestrictions restrictions)
    {
        if (info is null)
        {
            if (location.Permissions is UnixFileMode mode
                && location.OwnerUid is int ownerUid
                && location.OwnerGid is int ownerGid
                && identity is not null)
            {
                location.EffectiveAccess = ShellAccessHelper.ApplyRestrictions(
                    ShellAccessHelper.ResolveEffective(mode, ownerUid, ownerGid, identity),
                    restrictions);
            }
            else
            {
                location.EffectiveAccess = ShellAccessHelper.ResolveLocationAccess(
                    location.FullPath, null, identity, restrictions);
            }

            return;
        }

        location.User = info.Value.User ?? location.User;
        location.Group = info.Value.Group ?? location.Group;
        location.OwnerUid = info.Value.OwnerUid ?? location.OwnerUid;
        location.OwnerGid = info.Value.OwnerGid ?? location.OwnerGid;
        location.Permissions = info.Value.Permissions ?? location.Permissions;
        location.ProbedAccess = info.Value.ProbedAccess;
        location.LastAccessTime = info.Value.AccessTime ?? location.LastAccessTime;

        if (DriveHelper.HasNoAccessTime(location.FullPath))
            location.CreationTime = info.Value.AccessTime ?? location.CreationTime;

        location.ModifiedTimeWithOffset = info.Value.ModifiedTime ?? location.ModifiedTimeWithOffset;
        location.ModifiedTime = info.Value.ModifiedTime?.LocalDateTime ?? location.ModifiedTime;
        location.EffectiveAccess = ShellAccessHelper.ResolveLocationAccess(location.FullPath, info, identity, restrictions);
        Data.ActiveDevice?.RecordUnixIdentity(location.User, location.Group, location.OwnerUid, location.OwnerGid);
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Data.Settings.ShowExtensions))
        {
            OnPropertyChanged(nameof(DisplayName));
        }
    }

    public override void UpdatePath(string androidPath)
    {
        base.UpdatePath(androidPath);
        UpdateType();

        SortName = new(FullName);
    }

    public void UpdateType()
    {
        UpdateSpecialType();

        _folderViewModel?.UpdateType();

        _iconViewModel?.UpdateType();

        GetIcon();
    }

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

    public async Task UpdateExtraInfoAsync(CancellationToken cancellationToken)
    {
        var deviceId = Data.ActiveDevice;
        var path = FullPath;
        var info = await AdbService.GetFileExtraInfoAsync(deviceId, path, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
            return;

        App.SafeBeginInvoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || path != FullPath || deviceId != Data.ActiveDevice)
                return;

            IsCreationTimeResolved = true;

            if (info is null)
                return;

            User = info.Value.User;
            Group = info.Value.Group;
            OwnerUid = info.Value.OwnerUid ?? OwnerUid;
            OwnerGid = info.Value.OwnerGid ?? OwnerGid;
            LastAccessTime = info.Value.AccessTime;

            // With noatime the access time is never updated, so it stays the time the file was created.
            if (DriveHelper.HasNoAccessTime(FullPath))
                CreationTime = info.Value.AccessTime;

            ModifiedTimeWithOffset = info.Value.ModifiedTime;
            ModifiedTime = info.Value.ModifiedTime.LocalDateTime;
            Permissions = info.Value.Permissions;
            deviceId?.RecordUnixIdentity(info.Value.User, info.Value.Group, info.Value.OwnerUid, info.Value.OwnerGid);

            if (!IsDirectory && info.Value.Size is long size && size >= 0)
            {
                ShellLsSize = size;
                Size ??= size;
            }
        });
    }

    public SyncFile GetSyncFile(string? deviceId = null) => new(this, GetChildren(deviceId));

    /// <summary>
    /// What a dragged or copied item is pulled from for the shell: its tree (or that of its copy staged out of an archive),
    /// and its files' device paths in the order the shell reads them.
    /// </summary>
    public sealed record ShellPullItem(
        FileClass File,
        SyncFile Source,
        IReadOnlyList<string> StreamOrder,
        string? ArchivePath,
        string? InternalPath,
        string? StagingRoot);

    // The op this item's streams are pulled through, once the dragged items are grouped into ops
    private FileSyncOperation? _shellPull;

    public void AttachShellPull(FileSyncOperation op) => _shellPull = op;

    public ShellPullItem PrepareDescriptors(
        VirtualFileDataObject vfdo,
        bool includeContent,
        LogicalDeviceViewModel device,
        FileList source)
    {
        string name;
        if (source.Actions.IsAppDrive)
            name = source.SelectedPackages.FirstOrDefault(pkg => pkg.Path == FullPath)?.Name + ".apk";
        else
            name = FullName;

        var deviceId = device.ID;
        SyncFile pullSource;
        FolderTree[]? children;
        string descriptorParent;
        string sourcePathLabel = FullPath;
        string? stagingRoot = null;

        if (ArchivePath.TryParse(FullPath, out string? archivePath, out string? internalPath, deviceId))
        {
            // Extract selected member(s) to /data/local/tmp, then pull from the real paths.
            // Files are flattened to basename; directories keep their internal tree.
            string extractedPath;
            FolderTree[] tree;
            (stagingRoot, extractedPath, tree) = ArchiveExtract.ExtractSelectionForPull(
                deviceId,
                archivePath,
                internalPath,
                IsDirectory,
                Data.DeviceCts.Token);

            _archivePullStagingRoot = stagingRoot;
            children = tree;
            descriptorParent = FileHelper.GetParentPath(extractedPath);

            var extractedClass = new FileClass(name, extractedPath, Type, size: Size, modifiedTime: ModifiedTime);
            pullSource = new SyncFile(extractedClass, children);
            sourcePathLabel = extractedPath;
        }
        else
        {
            // The tree is only read to stream contents - never for trash items, which stay on their device
            if (includeContent)
                children = GetChildren(deviceId);
            else
                children = null;

            if (source.Actions.IsSearchMode && !string.IsNullOrEmpty(Data.SearchOriginPath))
            {
                IEnumerable<FileClass> transferFiles = source.SelectedFiles.Any() ? source.SelectedFiles : [this];
                descriptorParent = Data.SearchTransferParent ?? FileHelper.GetSearchTransferParent(transferFiles);
            }
            else
                descriptorParent = ParentPath;

            pullSource = new SyncFile(this, children);
        }

        vfdo.OperationCompleted += VFDO_OperationCompleted;

        var treeName = source.Actions.IsSearchMode ? FullPath : name;
        FolderTree[] items = [new(treeName, Size, UnixTime)];
        if (includeContent && children is not null)
        {
            items = [.. items, .. children];
        }

        // Where each item is pulled from: the selected item (or its staged archive copy), then its tree
        var devicePaths = items.Select((item, i) => i == 0 ? pullSource.FullPath : item.Name).ToArray();

        Descriptors = items.Select((item, i) =>
        {
            // Names Windows refuses get lookalikes, when names are substituted
            var relativeName = FileHelper.WindowsTargetRelativePath(FileHelper.ExtractRelativePath(item.Name, descriptorParent)).Replace('/', '\\');

            return new FileDescriptor
            {
                Name = relativeName,
                SourcePath = sourcePathLabel,
                IsDirectory = item.IsFolder,
                Length = item.Size,
                ChangeTimeUtc = item.Date.FromUnixTime(),
                Stream = () => CreateDescriptorStream(vfdo, _shellPull, devicePaths[i], item, includeContent),
            };
        });

        return new(this, pullSource, [.. devicePaths.Where((_, i) => !items[i].IsFolder)], archivePath, internalPath, stagingRoot);
    }

    private static IntPtr CreateDescriptorStream(VirtualFileDataObject vfdo, FileSyncOperation? fileOp, string devicePath, FolderTree item, bool includeContent)
    {
        if (fileOp is null || !includeContent || item.IsFolder)
            return 0;

        var isActive = App.AppDispatcher?.Invoke(() => App.Current?.MainWindow?.IsActive == true) == true;
        var operations = vfdo.Operations.Where(op => op.Status is FileOperation.OperationStatus.None);

        // When a VFDO that does not contain folders is sent to the clipboard, the shell immediately requests the file contents.
        // To prevent this, we refuse to give data when the app is focused.
        // When a legitimate request for data is made, the app can't be focused during the first file, but it can become focused again for the next files.
        if (Data.CopyPaste.IsClipboard && isActive && operations.Any())
            return 0;

#if !DEPLOY
        DebugLog.PrintLine($"Total uninitiated operations: {operations.Count()}");
#endif

        // Add all uninitiated operations to the queue.
        // For all consecutive files this list will be empty.
        List<FileSyncOperation> toQueue = [.. operations];

        // The shell may ask before vfdo.Operations is assigned
        if (fileOp.Status is FileOperation.OperationStatus.None && !toQueue.Contains(fileOp))
            toQueue.Add(fileOp);

        foreach (var op in toQueue)
        {
            App.Current.Dispatcher.Invoke(() => Data.FileOpQ.AddOperation(op));
        }

        // Wait for the queue to start the op, so its progress is ready for the pull to report to.
        // On the UI thread (clipboard path), pump the dispatcher so queued progress updates still run.
        while (fileOp.Status is FileOperation.OperationStatus.Waiting or FileOperation.OperationStatus.None
            || (fileOp.Status is FileOperation.OperationStatus.InProgress && !fileOp.IsShellStreamReady))
        {
            if (App.AppDispatcher?.CheckAccess() == true)
            {
                // Push a short-lived nested message pump that exits at Background priority
                // (i.e., after all pending Normal-priority BeginInvoke items have run).
                var frame = new DispatcherFrame();
                App.AppDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(16); // brief yield (~60 fps) before next pump to avoid busy-spinning
            }
            else
            {
                Thread.Sleep(100);
            }
        }

        return fileOp.OpenShellStream(devicePath, item.Size);
    }

    private void VFDO_OperationCompleted(object? sender, HRESULT hResult)
    {
        if (sender is not VirtualFileDataObject vfdo)
            return;

        // Clean device-side archive extract staging regardless of success.
        if (_archivePullStagingRoot is not null && vfdo.Operations?.FirstOrDefault()?.Device is { } stagingDevice)
        {
            var root = _archivePullStagingRoot;
            _archivePullStagingRoot = null;
            Task.Run(() => ArchiveExtract.CleanupStaging(stagingDevice.ID, root));
        }

        if (hResult == HRESULT.S_OK)
        {
            if (vfdo.CurrentEffect.HasFlag(DragDropEffects.Move)
                && !ArchivePath.IsArchivePath(FullPath, Data.ActiveDevice?.ID))
            {
                var device = vfdo.Operations.First().Device;

                // Delete file from device
                ShellFileOperation.SilentDelete(device, FullPath);

                // Remove file in UI if present
                if (device.ID == Data.ActiveDevice?.ID
                    && ParentPath == Data.CurrentPath)
                {
                    App.SafeInvoke(() =>
                    {
                        Data.DirList!.FileList.RemoveAll(f => f.FullPath == FullPath);
                        FileActionLogic.UpdateFileActions();
                    });
                }

                if (vfdo.Operations.All(op => op.Status is FileOperation.OperationStatus.Completed))
                    App.SafeInvoke(Data.CopyPaste.Clear); // Clipboard needs the STA thread
            }
        }

        vfdo.OperationCompleted -= VFDO_OperationCompleted!;
    }

    public void GetIcon()
    {
        if (IsApk && ApkIcon is BitmapSource apkIcon)
        {
            _icon = apkIcon;
            OnPropertyChanged(nameof(Icon));
            IconOverlay = null;
            return;
        }

        var icons = FileIconProvider.GetImage(this, 16).ToArray();

        if (icons.Length > 0 && icons[0] is BitmapSource icon)
            _icon = icon;
        else
            _icon = null;

        OnPropertyChanged(nameof(Icon));

        if (icons.Length > 1 && icons[1] is BitmapSource icon2)
            IconOverlay = icon2;
        else
            IconOverlay = null;
    }

    public override string ToString()
    {
        var timeStr = TabularDateFormatter.Format(ModifiedTime, Thread.CurrentThread.CurrentCulture);
        var sizeStr = IsDirectory ? "" : Size?.BytesToSize(true);
        var typeStr = _folderViewModel?.TypeName ?? $"{Type}";

        if (TrashIndex is null)
        {
            return $"{DisplayName} \n{timeStr} \n{typeStr} \n{sizeStr}";
        }
        else
        {
            return $"{DisplayName} \n{TrashIndex.OriginalPath} \n{TrashIndex.ModifiedTimeString} \n{typeStr} \n{sizeStr} \n{timeStr}";
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        // Refresh after the new value is stored — UpdateType reads Type / FullName / IsLink.
        if (e.PropertyName is nameof(FullName) or nameof(Type) or nameof(IsLink))
            UpdateType();
    }

    public static explicit operator SyncFile(FileClass self)
        => new(self.FullPath, self.Type);
}

public class FileNameSort(string name) : IComparable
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

        return ShlwApi.StrCmpLogicalW(Name, other.Name);
    }
}

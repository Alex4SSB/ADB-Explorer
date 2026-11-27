using Wpf.Ui.Controls;
using static ADB_Explorer.Services.FileAction;

namespace ADB_Explorer.Services;

/// <summary>The Windows app's operation: <see cref="FileOperationBase"/> plus its progress view-models, icons and locations.</summary>
public abstract class FileOperation : FileOperationBase
{
    #region Notifiable Properties

    protected override void OnOperationNameChanged() => OnPropertyChanged(nameof(OpIcon));

    private FileOpProgressViewModel _statusInfo = new WaitingOpProgressViewModel();
    public FileOpProgressViewModel StatusInfo
    {
        get => _statusInfo;
        // BeginInvoke (fire-and-forget) so background pull threads are never blocked waiting
        // for the UI thread to process the update (which would deadlock with the spin-wait).
        set => Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(_statusInfo, value) && _statusInfo is IDisposable disposable)
                disposable.Dispose();

            SetProperty(ref _statusInfo, value);
        });
    }

    #endregion

    #region Base Properties

    public Dispatcher Dispatcher { get; }

    protected override void OnTargetDeviceChanged()
    {
        if (TargetDevice is not null)
            PropertyChangedEventManager.AddHandler(TargetDevice, OnDeviceNameChanged, nameof(LogicalDeviceViewModel.Name));
    }

    #endregion

    #region Read-only Properties

    public string Time => TabularDateFormatter.Format(TimeOnly.FromDateTime(TimeStamp), Thread.CurrentThread.CurrentCulture);

    public FileOpFilter.FilterType Filter
    {
        get
        {
            if (IsValidated) return FileOpFilter.FilterType.Validated;
            if (IsPastOp) return FileOpFilter.FilterType.Previous;

            return Status switch
            {
                OperationStatus.InProgress => FileOpFilter.FilterType.Running,
                OperationStatus.Waiting or OperationStatus.None => FileOpFilter.FilterType.Pending,
                OperationStatus.Completed => FileOpFilter.FilterType.Completed,
                OperationStatus.Failed => FileOpFilter.FilterType.Failed,
                OperationStatus.Canceled => FileOpFilter.FilterType.Canceled,
                _ => throw new NotSupportedException(),
            };
        }
    }


    private string ContainingFolder(FilePath path) => IsBatch ? path.FullPath : path.ParentPath;

    public string SourcePathString
    {
        get
        {
            // Path-based AltSource (e.g. archive member) has Location=None; still prefer it over FilePath (staging).
            if (AltSource.Location is not Navigation.SpecialLocation.None || !string.IsNullOrEmpty(AltSource.Path))
                return AltSource.DisplayName;

            if (FilePath is null)
                return "";

            if (OperationName is OperationType.Rename)
                return FileHelper.ConcatPaths(FilePath.ParentPath, FilePath.DisplayName);
            
            // Display the original path instead of the temp folder for virtual items
            if (this is FileSyncOperation sync && sync.OriginalShellItem is not null)
            {
                var originalPath = sync.OriginalShellItem.GetDisplayName(Vanara.Windows.Shell.ShellItemDisplayString.DesktopAbsoluteEditing);
                if (originalPath is not null)
                {
                    originalPath = FileHelper.GetParentPath(originalPath);
                    if (originalPath.StartsWith("This PC"))
                        originalPath = originalPath[(originalPath.IndexOf('\\') + 1)..];

                    return originalPath;
                }
            }

            return ContainingFolder(FilePath);
        }
    }

    public string TargetPathString
    {
        get
        {
            if (AltTarget.Location is not Navigation.SpecialLocation.None || !string.IsNullOrEmpty(AltTarget.Path))
                return AltTarget.DisplayName;

            if (TargetPath is null)
                return "";

            return TargetFolderPath;
        }
    }


    public virtual string Tooltip => OperationName switch
    {
        OperationType.Pull => Strings.Resources.S_PULL_ACTION,
        OperationType.Push => Strings.Resources.S_BUTTON_PUSH,
        OperationType.Move => Strings.Resources.S_ACTION_MOVE,
        OperationType.Delete => Strings.Resources.S_DELETE_ACTION,
        OperationType.Recycle => Strings.Resources.S_ACTION_RECYCLE,
        OperationType.Copy => Strings.Resources.S_MENU_COPY,
        OperationType.Restore => Strings.Resources.S_RESTORE_ACTION,
        OperationType.Install => Strings.Resources.S_MENU_INSTALL,
        OperationType.Update => Strings.Resources.S_ACTION_UPDATE,
        OperationType.Rename => Strings.Resources.S_MENU_RENAME,
        OperationType.Compress => Strings.Resources.S_ACTION_COMPRESS,
        OperationType.Extract => Strings.Resources.S_ACTION_EXTRACT,
        _ => throw new NotSupportedException(),
    };

    public virtual FrameworkElement OpIcon => OperationName switch
    {
        OperationType.Pull => CreateOpIcon(new PullIcon()),
        OperationType.Push => CreateOpIcon(new PushIcon()),
        OperationType.Recycle => new RecycleIcon(),
        OperationType.Move => new FluentIcon() { Icon = AppIcon.FolderMove },
        OperationType.Delete => CreateOpIcon(new DeleteIcon()),
        OperationType.Copy => new CopyIcon(),
        OperationType.Restore => CreateOpIcon(new RestoreIcon()),
        OperationType.Update => new FluentIcon() { Icon = AppActions.Icons[FileActionType.UpdateModified] },
        OperationType.Install => null, // gets overridden
        OperationType.Rename => new RenameAIcon(),
        OperationType.Compress => CreateOpIcon(new ZipIcon()),
        OperationType.Extract => CreateOpIcon(new FolderArrowRightIcon()),
        _ => throw new NotSupportedException(),
    };

    private const double OpIconSize = 16;

    protected static UserControl CreateOpIcon(UserControl icon)
    {
        if (icon is ScaledPathIcon scaledPathIcon)
            scaledPathIcon.Size = OpIconSize;

        icon.Width = OpIconSize;
        icon.Height = OpIconSize;
        // Transparent fill so the whole icon rect is a tooltip / hit-test target.
        icon.Background ??= Brushes.Transparent;
        return icon;
    }

    public bool ValidationAllowed
    {
        get
        {
            if (OperationName is not (OperationType.Push or OperationType.Pull or OperationType.Copy or OperationType.Extract))
                return false;

            if (Status is not OperationStatus.Completed)
                return false;

            if (StatusInfo is not null
                && (StatusInfo.IsValidationInProgress || Device.Status is not DeviceStatus.Ok))
                return false;

            // The archive is unpacked into a staging folder that is gone by the time the operation completes.
            if (this is FileTransferOperation { TargetStagingRoot: not null })
                return false;

            // Files handed to the shell are wherever it put them
            if (this is FileSyncOperation { IsShellStream: true })
                return false;

            // Archive pull / extract-to-device: prefer cksum -HNPL (IEEE CRC), else MD5.
            if (TryGetArchiveValidationSource(out var archivePath, out _, out _))
            {
                var androidDest = TargetPath?.PathType is AbstractFile.FilePathType.Android;
                if (!ArchiveHelper.SupportsHashValidation(archivePath, Device.ID, androidDest))
                    return false;

                if (TargetDevice is null)
                    return true;

                var archiveMode = ArchiveHelper.UsesCrc32Validation(archivePath, Device.ID, androidDest)
                    ? ValidationHashMode.Crc32
                    : ValidationHashMode.Md5;

                return TargetDevice.Status is DeviceStatus.Ok && ShellCommands.SupportsHashMode(TargetDevice.ID, archiveMode);
            }

            if (TargetDevice is not null)
            {
                return TargetDevice.Status is DeviceStatus.Ok
                    && ShellCommands.GetSharedValidationHashMode(Device.ID, TargetDevice.ID) is not ValidationHashMode.None;
            }

            return ShellCommands.GetValidationHashMode(Device.ID) is not ValidationHashMode.None;
        }
    }

    /// <summary>Archive pull or copy-extract ops that can be validated against the original archive.</summary>
    public bool TryGetArchiveValidationSource(out string archivePath, out string internalPath, out bool isDirectory)
    {
        if (this is AbstractSyncFileOperation { IsArchivePull: true, ArchiveSourcePath: { } pullArchive } pullOp)
        {
            archivePath = pullArchive;
            internalPath = pullOp.ArchiveInternalPath ?? "";
            isDirectory = pullOp.FilePath.IsDirectory;
            return true;
        }

        if (this is FileExtractOperation extractOp)
        {
            archivePath = extractOp.ArchiveSourcePath;
            internalPath = extractOp.ArchiveInternalPath;
            isDirectory = extractOp.IsArchiveDirectory;
            return true;
        }

        archivePath = "";
        internalPath = "";
        isDirectory = false;
        return false;
    }

    // A source standing in for a special location (e.g. files from another app) can't be opened
    public bool IsSourceNavigable => AltSource.IsNoneOrNavigable
                && (FilePath?.PathType is AbstractFile.FilePathType.Windows || Device.Status is DeviceStatus.Ok);

    // A target standing in for a special location (e.g. files handed to the Windows shell) can't be opened
    public bool IsTargetNavigable => AltTarget.IsNoneOrNavigable
                && (TargetPath?.PathType is AbstractFile.FilePathType.Windows || (TargetDevice ?? Device).Status is DeviceStatus.Ok);

    #endregion

    public BaseAction SourceAction { get; private set; }
    public BaseAction TargetAction { get; private set; }

    public FileOperation(FilePath filePath, LogicalDeviceViewModel device, Dispatcher dispatcher)
        : base(filePath, device)
    {
        Dispatcher = dispatcher;

        if (device is not null)
            PropertyChangedEventManager.AddHandler(device, OnDeviceNameChanged, nameof(LogicalDeviceViewModel.Name));

        SourceAction = new(
            () => IsSourceNavigable && !Data.FileActions.ListingInProgress,
            () => OpenLocation(false));

        TargetAction = new(
            () => IsTargetNavigable && !Data.FileActions.ListingInProgress,
            () => OpenLocation(true));
    }

    private void OnDeviceNameChanged(object? sender, PropertyChangedEventArgs e)
        => OnPropertyChanged(nameof(DeviceName));

    private void OpenLocation(bool target)
    {
        object location;
        if (target)
            location = AltTarget.IsNavigable ? AltTarget : TargetPath;
        else
            location = AltSource.IsNavigable ? AltSource : FilePath;

        if (location is FilePath file)
        {
            if (file.PathType is AbstractFile.FilePathType.Windows)
            {
                if (this is FileSyncOperation sync && sync.OriginalShellItem is not null)
                    sync.OriginalShellItem.ViewInExplorer();
                else
                    Process.Start("explorer.exe", ContainingFolder(file));
            }
            else
            {
                NavigateDeviceLocation(new(ContainingFolder(file)), target);
            }
        }
        else if (location is AdbLocation loc)
        {
            NavigateDeviceLocation(loc, target);
        }
        else
            throw new NotSupportedException();
    }

    private void NavigateDeviceLocation(AdbLocation location, bool target)
    {
        var device = target ? TargetDevice ?? Device : Device;

        if (!device.IsOpen)
            Data.DevicesObject.DeviceToOpen = device;
        else if (Data.CurrentPage.Value != typeof(Views.Pages.ExplorerPage))
            Data.CurrentPage.Value = typeof(Views.Pages.ExplorerPage);

        Data.RequestNavigation(location);
    }

    public void SetValidation(bool value)
    {
        StatusInfo ??= new CompletedShellProgressViewModel();

        StatusInfo.IsValidationInProgress = value;
    }
}

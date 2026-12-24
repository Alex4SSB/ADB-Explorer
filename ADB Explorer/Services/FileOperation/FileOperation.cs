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

    #region Validation

    // Past this, a finished validation lists just the files that differ
    private const int MaxListedFiles = 1000;

    /// <summary>The operation deletes its source once it's done.</summary>
    protected virtual bool RemovesSource => OperationName is OperationType.Move;

    protected override void SetValidating(bool value)
    {
        base.SetValidating(value);

        if (Status is OperationStatus.InProgress)
        {
            StatusInfo = new InProgShellProgressViewModel { IsValidationInProgress = value };
            return;
        }

        StatusInfo ??= new CompletedShellProgressViewModel();
        StatusInfo.IsValidationInProgress = value;
    }

    protected override void ShowValidation(ValidationResult result)
    {
        ClearChildren();
        AndroidPath?.ClearAll();
        List(result.Files.Count > MaxListedFiles ? result.Failed : result.Files);

        IsValidated = result.IsPassed;
        StatusInfo = StatusOf(result);
    }

    /// <summary>Lists the files that failed the validation before completion below the operation.</summary>
    protected void ListFailedValidation() => List(Validation?.Failed ?? []);

    private void List(IEnumerable<ValidatedFile> files)
    {
        var isSource = ReferenceEquals(AndroidPath, FilePath);
        AndroidPath?.AddUpdates(files.Take(MaxListedFiles).Select(file => file.UpdateFor(isSource ? file.File.ShownPath ?? $"{file.File.Source}" : $"{file.File.Target}")));
    }

    private static FileOpProgressViewModel StatusOf(ValidationResult result, bool keepsSource = false)
    {
        var message = result.Message(keepsSource);

        return result.Failed.Any()
            ? new FailedOpProgressViewModel(message)
            : new CompletedShellProgressViewModel(message);
    }

    /// <summary>What the validation of an operation that's done gave, or <paramref name="completed"/> when it wasn't validated.</summary>
    /// <param name="isComplete">Every file was transferred, or <paramref name="completed"/> has more to tell than that the others match.</param>
    protected FileOpProgressViewModel CompletedStatus(FileOpProgressViewModel completed, bool isComplete = true)
    {
        if (Validation is not { IsEmpty: false } result)
            return completed;

        if (!result.Failed.Any() && !isComplete)
            return completed;

        if (result.IsPassed)
            Dispatcher.BeginInvoke(() => { IsValidated = true; });

        return StatusOf(result, RemovesSource);
    }

    #endregion
}

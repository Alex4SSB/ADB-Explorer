namespace ADB_Explorer.Services;

/// <summary>
/// Restores an app backup already on the device as <c>/data/local/tmp/*.tar.gz</c>:
/// extract APKs, <c>pm install</c> / install session, extract OBB, then clean up.
/// </summary>
public class AppRestoreOperation : AbstractShellFileOperation
{
    public string TempArchivePath { get; }

    public override string Tooltip => Strings.Resources.S_MENU_INSTALL;

    public override FrameworkElement OpIcon => new InstallIcon();

    public AppRestoreOperation(
        FileClass displayFile,
        string tempArchivePath,
        LogicalDeviceViewModel device,
        Dispatcher dispatcher)
        : base(displayFile, device, dispatcher)
    {
        TempArchivePath = tempArchivePath;
        OperationName = OperationType.Install;
        AltTarget = new(Navigation.SpecialLocation.PackageDrive);
    }

    public override void Start()
    {
        BeginInProgress();

        var operationTask = Task.Run(() => Restore(CancelTokenSource!.Token), CancelTokenSource!.Token);

        TrackTask(operationTask, "Restore failed",
            onCompleted: () =>
            {
                SetCompleted();
                Dispatcher.Invoke(RefreshPackagesIfNeeded);
            },
            onAborted: () => Cleanup(CancellationToken.None));
    }

    private void Restore(CancellationToken cancellationToken)
    {
        try
        {
            AppBackupHelper.Restore(Device.ID, TempArchivePath, cancellationToken,
                memberBytes => new ArchiveOpProgressSession(this, memberBytes));
        }
        finally
        {
            Cleanup(cancellationToken);
        }
    }

    private void Cleanup(CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        AppBackupHelper.DeleteTempArchive(Device.ID, TempArchivePath);
    }

    private void RefreshPackagesIfNeeded()
    {
        if (Device.ID == Data.ActiveDevice?.ID && Data.FileActions.IsAppDrive)
            FileActionLogic.UpdatePackages(true);
    }
}

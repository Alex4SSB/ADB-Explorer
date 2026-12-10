namespace ADB_Explorer.Services;

public class PackageInstallOperation : AbstractShellFileOperation
{
    public bool PushPackage;

    public string PackageName { get; }

    public bool IsUninstall => !string.IsNullOrEmpty(PackageName);

    public override string Tooltip => IsUninstall
        ? Strings.Resources.S_UNINSTALL
        : Strings.Resources.S_MENU_INSTALL;

    public override FrameworkElement OpIcon => IsUninstall ? new UninstallIcon() : new InstallIcon();

    public PackageInstallOperation(Dispatcher dispatcher,
                                   LogicalDeviceViewModel device,
                                   FileClass? path = null,
                                   string packageName = "",
                                   bool pushPackage = false)
        // Uninstall never has a real path — base() unconditionally builds a SyncFile from
        // it, so a null path (the old default) crashed. A name-only placeholder is unused
        // by Start()'s uninstall branch, which only reads PackageName.
        : base(path ?? new FileClass(packageName, packageName, AbstractFile.FileType.File), device, dispatcher)
    {
        OperationName = OperationType.Install;
        PackageName = packageName;
        PushPackage = pushPackage;

        if (IsUninstall)
        {
            AltSource = new(Navigation.SpecialLocation.PackageDrive);
            AltTarget = new(Navigation.SpecialLocation.devNull);
        }
        else
            AltTarget = new(Navigation.SpecialLocation.PackageDrive);
    }

    public override void Start()
    {
        BeginInProgress();

        var token = CancelTokenSource!.Token;
        Task<string> operationTask;
        if (IsUninstall)
            operationTask = PackageCommands.UninstallAsync(Device.ID, PackageName, token);
        else if (PushPackage)
            operationTask = PackageCommands.InstallFromHostAsync(Device.ID, FilePath.FullPath, token);
        else
            operationTask = PackageCommands.InstallAsync(Device.ID, FilePath.FullPath, token);

        TrackTask(operationTask, "Install failed", SetShellResult);
    }
}

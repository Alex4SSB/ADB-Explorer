using Vanara.Windows.Shell;

namespace ADB_Explorer.Services;

public static partial class ShellFileOperation
{
    public static string GetPackageName(LogicalDeviceViewModel device, string fullPath)
        => PackageCommands.GetPackageName(device.ID, fullPath);

    public static void InstallPackages(LogicalDeviceViewModel device, IEnumerable<FileClass> items, Dispatcher dispatcher)
    {
        foreach (var item in items)
        {
            if (AppBackupHelper.IsApkBackup(item.FullName))
            {
                RestorePackageBackup(device, item, dispatcher);
                continue;
            }

            var op = new PackageInstallOperation(dispatcher, device, item);
            op.WhenCompleted(() => OnInstallCompleted(op));

            Data.FileOpQ.AddOperation(op);
        }
    }

    public static void PushPackages(LogicalDeviceViewModel device, IEnumerable<ShellItem> items, Dispatcher dispatcher)
    {
        foreach (var item in items)
        {
            if (AppBackupHelper.IsApkBackup(item.ParsingName) || AppBackupHelper.IsApkBackup(item.Name))
            {
                RestorePackageBackup(device, item, dispatcher);
                continue;
            }

            var op = new PackageInstallOperation(dispatcher, device, new(ShellPaths.ToFilePath(item)), pushPackage: true);
            op.WhenCompleted(() => OnInstallCompleted(op));
            
            Data.FileOpQ.AddOperation(op);
        }
    }

    public static void BackupPackages(
        LogicalDeviceViewModel device,
        IEnumerable<Package> packages,
        string windowsFolder,
        Dispatcher dispatcher)
    {
        foreach (var package in packages)
        {
            var destName = FileHelper.DuplicateFile(
                Directory.Exists(windowsFolder) ? Directory.GetFiles(windowsFolder).Select(Path.GetFileName) : [],
                AppBackupHelper.WindowsBackupFileName(package.Name));
            var windowsDest = FileHelper.ConcatPaths(windowsFolder, destName, '\\');
            Directory.CreateDirectory(windowsFolder);
            var tempArchive = AppBackupHelper.DeviceTempArchivePath();
            var display = new FileClass(destName, windowsDest, AbstractFile.FileType.File);

            var op = new AppBackupOperation(display, tempArchive, windowsDest, package, device, dispatcher);
            Data.FileOpQ.AddOperation(op);
        }
    }

    public static void RestorePackageBackup(LogicalDeviceViewModel device, FileClass deviceFile, Dispatcher dispatcher)
    {
        var tempArchive = AppBackupHelper.DeviceTempArchivePath();
        if (!SilentCopy(device, deviceFile.FullPath, tempArchive, out var stderr))
        {
            DialogService.ShowMessage(
                stderr,
                Strings.Resources.S_MENU_INSTALL,
                DialogService.DialogIcon.Critical,
                copyToClipboard: true);
            return;
        }

        Data.FileOpQ.AddOperation(new AppRestoreOperation(deviceFile, tempArchive, device, dispatcher));
    }

    public static void RestorePackageBackup(LogicalDeviceViewModel device, ShellItem windowsItem, Dispatcher dispatcher)
    {
        var tempArchive = AppBackupHelper.DeviceTempArchivePath();
        var source = SyncFile.FromShell(windowsItem);
        var target = new SyncFile(tempArchive);
        var push = FileSyncOperation.PushFile(source, target, device, dispatcher);
        var display = new FileClass(windowsItem);

        push.WhenFinished(status =>
        {
            if (status is FileOperation.OperationStatus.Completed)
            {
                dispatcher.Invoke(() =>
                    Data.FileOpQ.AddOperation(new AppRestoreOperation(display, tempArchive, device, dispatcher)));
            }
            else
            {
                SilentDelete(device, tempArchive);
            }
        });

        Data.FileOpQ.AddOperation(push);
    }

    public static void UninstallPackages(LogicalDeviceViewModel device, IEnumerable<string> packages, Dispatcher dispatcher)
    {
        foreach (var item in packages)
        {
            var op = new PackageInstallOperation(dispatcher, device, packageName: item);
            op.WhenCompleted(() => OnInstallCompleted(op));

            Data.FileOpQ.AddOperation(op);
        }
    }

    private static void OnInstallCompleted(PackageInstallOperation op)
    {
        if (op.Device.ID == Data.ActiveDevice.ID
            && Data.FileActions.IsAppDrive)
        {
            // update UI when on current device and current path
            if (op.IsUninstall)
                Data.Packages.RemoveAll(pkg => pkg.Name == op.PackageName);
            else if (op.PushPackage)
                Data.FileActions.RefreshPackages = true;
        }
    }

    public static ulong? GetPackagesCount(LogicalDeviceViewModel device, bool includeSystem = true)
        => PackageCommands.CountPackages(device.ID, includeSystem);

    public static ObservableList<Package> GetPackages(LogicalDeviceViewModel device, bool includeSystem = true)
    {
        ObservableList<Package> packages = [];
        packages.AddRange(PackageCommands.ListPackages(device, includeSystem, (name, type, uid, version, path) => new Package(name, type, uid, version, path)));

        return packages;
    }
}

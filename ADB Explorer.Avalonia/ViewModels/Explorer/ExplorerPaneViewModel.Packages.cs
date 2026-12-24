using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.Input;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class ExplorerPaneViewModel
{
    /// <summary>Selected APKs on the device.</summary>
    private List<FileClassBase> SelectedApks() => [.. ActionItems.Select(i => i.File).OfType<FileClassBase>().Where(f => f.IsInstallApk)];

    private bool CanInstallPackages() => Actions.PackageActionsEnabled && Actions.InstallPackageEnabled
        && ActionItems.Count > 0 && ActionItems.All(i => i.File is { } f && (f.IsInstallApk || AppBackupHelper.IsApkBackup(f.FullName)));

    /// <summary>Apps selected in the Apps drive, or APKs whose apps are installed.</summary>
    private bool CanUninstallPackages() => Actions.UninstallPackageEnabled
        || (Actions.PackageActionsEnabled && Actions.SubmenuUninstallEnabled);

    private bool CanPushPackages() => Actions.PushPackageEnabled;

    /// <summary>Apps selected in the Apps drive, on a device with tar, as the Windows app's backup.</summary>
    private bool CanBackupPackages() => Actions.BackupPackageEnabled;

    /// <summary>
    /// Installs the selected APKs, replacing the apps and allowing downgrades, as the Windows app does.
    /// App backups are restored: their APKs installed and their OBB put back.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanInstallPackages))]
    private async Task InstallPackages()
    {
        if (ActionDevice is { } device)
            await InstallItems(device, [.. ActionItems]);
    }

    /// <summary>Installs APKs, or restores app backups, that are on the device.</summary>
    /// <param name="source">The device they're on, when it isn't the one they're installed on.</param>
    private async Task InstallItems(LogicalDeviceViewModel device, IReadOnlyList<FileItem> items, LogicalDeviceViewModel? source = null)
    {
        if (source is not null && source.ID != device.ID)
        {
            await InstallFromDevice(source, device, items);
            return;
        }

        List<FileClassBase> files = [.. items.Select(i => i.File).OfType<FileClassBase>()];
        List<FileClassBase> apks = [.. files.Where(f => f.IsInstallApk)];
        List<FileClassBase> backups = [.. files.Where(f => AppBackupHelper.IsApkBackup(f.FullName))];
        await RunDeviceOperation(device, FileOperationBase.OperationType.Install, Strings.Resources.S_MENU_INSTALL, items, ActionFolder, token =>
        {
            List<string> errors = [];
            foreach (var apk in apks)
            {
                var result = PackageCommands.InstallAsync(device.ID, apk.FullPath, token).GetAwaiter().GetResult();
                if (result != "")
                    errors.Add($"{apk.FullName}: {result.Trim()}");
            }

            foreach (var backup in backups)
            {
                try
                {
                    RestoreDeviceBackup(device, backup.FullPath, token);
                }
                catch (Exception e) when (!token.IsCancellationRequested)
                {
                    errors.Add($"{backup.FullName}: {e.Message.Trim()}");
                }
            }

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));
        });
    }

    /// <summary>Copies APKs to a staging folder on another device and installs them from there.</summary>
    private async Task InstallFromDevice(LogicalDeviceViewModel source, LogicalDeviceViewModel target, IReadOnlyList<FileItem> items)
    {
        // All go in one folder, where those of one name need another
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        items = [.. items.Select(item => item with { Name = PathHelper.PlacedName(item.Name, keepsBoth: true, names) })];

        var stagingRoot = ArchiveStaging.CreateStagingRoot(target.ID);
        try
        {
            if (!await TransferOnDevice(target, items, stagingRoot, isCut: false, [], source: source))
                return;

            List<FileItem> staged = [.. items.Select(i => new FileItem(i.Name, $"{stagingRoot}/{i.Name}", FileKind.File, AbstractFile.FileType.File, i.Size, i.Modified)
            {
                File = new(i.Name, $"{stagingRoot}/{i.Name}", AbstractFile.FileType.File),
            })];

            await InstallItems(target, staged);
        }
        finally
        {
            ArchiveStaging.CleanupStaging(target.ID, stagingRoot);
        }
    }

    /// <summary>Restores a backup on the device from a temporary copy, which the restore may extract from.</summary>
    private static void RestoreDeviceBackup(LogicalDeviceViewModel device, string path, CancellationToken token)
    {
        var temp = AppBackupHelper.DeviceTempArchivePath();
        try
        {
            if (!DeviceFileCommands.Copy(device.ID, path, temp, recursive: false, out var stderr))
                throw new IOException(stderr);

            AppBackupHelper.Restore(device.ID, temp, token);
        }
        finally
        {
            AppBackupHelper.DeleteTempArchive(device.ID, temp);
        }
    }

    /// <summary>Uninstalls the apps the selected APKs are packages of, after asking.</summary>
    [RelayCommand(CanExecute = nameof(CanUninstallPackages))]
    private async Task UninstallPackages()
    {
        if (Prompts is null || ActionDevice is not { } device)
            return;

        var packages = SelectedPackages();
        var apks = packages.Count > 0 ? [] : SelectedApks();
        var count = packages.Count + apks.Count;
        if (count == 0)
            return;

        string message;
        if (count > 1)
            message = Strings.Plurals.PackagesToRemove(count);
        else if (packages.Count == 1)
            message = string.Format(Strings.Resources.S_REM_APK, packages[0].DisplayName);
        else
            message = string.Format(Strings.Resources.S_REM_APK, apks[0].FullName);

        if (!await Prompts.ConfirmAsync(Strings.Resources.S_CONF_UNI_TITLE, message, Strings.Resources.S_UNINSTALL))
            return;

        var shown = ActionItems.ToList();
        await RunDeviceOperation(device, FileOperationBase.OperationType.Delete, Strings.Resources.S_UNINSTALL, shown, ActionFolder, token =>
        {
            List<string> errors = [];
            // An APK's app is the package id pm reads from it
            var names = packages.Count > 0
                ? packages.Select(p => p.Name)
                : apks.Select(apk => PackageCommands.GetPackageName(device.ID, apk.FullPath));

            foreach (var package in names)
            {
                var result = PackageCommands.UninstallAsync(device.ID, package, token).GetAwaiter().GetResult();
                if (result != "")
                    errors.Add($"{package}: {result.Trim()}");
            }

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));
        });
    }

    /// <summary>Installs APKs, or restores app backups, the user picks on this computer.</summary>
    [RelayCommand(CanExecute = nameof(CanPushPackages))]
    private async Task PushPackages()
    {
        if (ActionDevice is { } device)
            await PushPackagesTo(device);
    }

    /// <summary>The same for a device that needn't be the open one, from its menu.</summary>
    internal async Task PushPackagesTo(LogicalDeviceViewModel device)
    {
        if (Prompts is not null)
            await InstallLocal(device, await Prompts.PickPathsAsync(Strings.Resources.S_INSTALL_APK, files: true));
    }

    private async Task InstallLocal(LogicalDeviceViewModel device, IReadOnlyList<string> paths)
    {
        var apks = paths.Where(path => AdbExplorerConst.INSTALL_APK.Contains(Path.GetExtension(path).ToUpperInvariant())).ToList();
        var backups = paths.Where(AppBackupHelper.IsApkBackup).ToList();

        if (backups.Count > 0)
            PushBackups(device, backups);

        if (apks.Count == 0)
            return;

        List<FileItem> shown = [.. apks.Select(apk => new FileItem(Path.GetFileName(apk), apk, FileKind.File, AbstractFile.FileType.File, null, null))];
        await RunDeviceOperation(device, FileOperationBase.OperationType.Install, Strings.Resources.S_INSTALL_APK, shown, Path.GetDirectoryName(apks[0]) ?? "", token =>
        {
            List<string> errors = [];
            foreach (var apk in apks)
            {
                var result = PackageCommands.InstallFromHostAsync(device.ID, apk, token).GetAwaiter().GetResult();
                if (result != "")
                    errors.Add($"{Path.GetFileName(apk)}: {result.Trim()}");
            }

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));
        });
    }

    /// <summary>Pushes app backups from this computer to a staging folder on the device and restores them from there.</summary>
    private void PushBackups(LogicalDeviceViewModel device, IReadOnlyList<string> backups)
    {
        var stagingRoot = ArchiveStaging.CreateStagingRoot(device.ID);
        var parent = Path.GetDirectoryName(backups[0]) ?? "";
        var title = Title(Strings.Resources.S_INSTALL_APK, backups.Count, Path.GetFileName(backups[0]));

        Enqueue(new(FileOperationBase.OperationType.Push, device, title, parent, AppsLocation, _ =>
        {
            DeviceFileCommands.MakeDirs(device.ID, [stagingRoot]).GetAwaiter().GetResult();

            return BatchRoot(parent, FilePathType.Windows, backups.Select(SyncFile.FromLocal));
        })
        {
            TransferTarget = stagingRoot,
            AfterTransfer = token =>
            {
                List<string> errors = [];
                foreach (var name in backups.Select(Path.GetFileName).OfType<string>())
                {
                    try
                    {
                        // Read as a tar only by a tar name
                        var archive = $"{stagingRoot}/{Guid.NewGuid():N}.tar.gz";
                        if (!DeviceFileCommands.Move(device.ID, $"{stagingRoot}/{name}", archive, out var stderr))
                            throw new IOException(stderr);

                        AppBackupHelper.Restore(device.ID, archive, token);
                        ArchiveListing.InvalidateToc(archive);
                    }
                    catch (Exception e) when (!token.IsCancellationRequested)
                    {
                        errors.Add($"{name}: {e.Message.Trim()}");
                    }
                }

                if (errors.Count > 0)
                    throw new Exception(string.Join("; ", errors));
            },
            Cleanup = () => ArchiveStaging.CleanupStaging(device.ID, stagingRoot),
        });
    }

    /// <summary>
    /// Backs up the selected apps into a local folder the user picks, as the Windows app does:
    /// each is packed on the device into a staging folder, then pulled from there.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanBackupPackages))]
    private async Task BackupPackages()
    {
        if (Prompts is null || ActionDevice is not { } device)
            return;

        var packages = SelectedPackages();
        if (packages.Count == 0 || await Prompts.PickPathAsync(Strings.Resources.S_MENU_BACKUP_PACKAGE, file: false) is not { } folder)
            return;

        // Names taken in the folder, or by an earlier package of this batch, get a numbered copy
        List<string> taken = Directory.Exists(folder) ? [.. Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>()] : [];
        List<(PackageBase Package, string FileName)> targets = [];
        foreach (var package in packages)
        {
            var name = PathHelper.DuplicateFile(taken, AppBackupHelper.BackupFileName(package.Name));
            taken.Add(name);
            targets.Add((package, name));
        }

        var stagingRoot = ArchiveStaging.CreateStagingRoot(device.ID);
        var title = Title(Strings.Resources.S_MENU_BACKUP_PACKAGE, packages.Count, packages[0].DisplayName);

        Enqueue(new(FileOperationBase.OperationType.Pull, device, title, stagingRoot, folder, token =>
        {
            DeviceFileCommands.MakeDirs(device.ID, [stagingRoot]).GetAwaiter().GetResult();

            List<SyncFile> archives = [];
            foreach (var (package, name) in targets)
            {
                var archive = $"{stagingRoot}/{name}";
                AppBackupHelper.CreateBackup(device.ID, package.Name, package.Path, archive, token);

                var size = AdbService.TryGetFileSize(device.ID, archive, token);
                archives.Add(new(new FileClassBase(name, archive, FileType.File, size: size)));
            }

            return BatchRoot(stagingRoot, FilePathType.Android, archives);
        })
        {
            Cleanup = () => ArchiveStaging.CleanupStaging(device.ID, stagingRoot),
        });
    }
}

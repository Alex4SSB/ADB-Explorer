using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class ExplorerPaneViewModel
{
    /// <summary>Selected APKs on the device; app backups wait for the backup restore to be ported.</summary>
    private List<FileClassBase> SelectedApks() => [.. ActionItems.Select(i => i.File).OfType<FileClassBase>().Where(f => f.IsInstallApk)];

    private bool CanInstallPackages() => Actions.PackageActionsEnabled && Actions.InstallPackageEnabled
        && ActionItems.Count > 0 && ActionItems.All(i => i.File?.IsInstallApk is true);

    /// <summary>Apps selected in the Apps drive, or APKs whose apps are installed.</summary>
    private bool CanUninstallPackages() => Actions.UninstallPackageEnabled
        || (Actions.PackageActionsEnabled && Actions.SubmenuUninstallEnabled);

    private bool CanPushPackages() => Actions.PushPackageEnabled;

    /// <summary>Installs the selected APKs, replacing the apps and allowing downgrades, as the Windows app does.</summary>
    [RelayCommand(CanExecute = nameof(CanInstallPackages))]
    private async Task InstallPackages()
    {
        if (ActionDevice is not { } device)
            return;

        var apks = SelectedApks();
        await RunDeviceOperation(device, FileOperationBase.OperationType.Install, Strings.Resources.S_MENU_INSTALL, [.. ActionItems], ActionFolder, token =>
        {
            List<string> errors = [];
            foreach (var apk in apks)
            {
                var result = PackageCommands.InstallAsync(device.ID, apk.FullPath, token).GetAwaiter().GetResult();
                if (result != "")
                    errors.Add($"{apk.FullName}: {result.Trim()}");
            }

            if (errors.Count > 0)
                throw new Exception(string.Join("; ", errors));
        });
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

    /// <summary>Installs APKs the user picks on this computer.</summary>
    [RelayCommand(CanExecute = nameof(CanPushPackages))]
    private async Task PushPackages()
    {
        if (Prompts is null || ActionDevice is not { } device)
            return;

        var paths = await Prompts.PickPathsAsync(Strings.Resources.S_INSTALL_APK, files: true);
        var apks = paths.Where(path => AdbExplorerConst.INSTALL_APK.Contains(Path.GetExtension(path).ToUpperInvariant())).ToList();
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
}

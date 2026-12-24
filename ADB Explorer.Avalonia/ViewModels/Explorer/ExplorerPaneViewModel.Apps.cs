using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The Apps drive: the device's packages as rows, with the Windows app's Name, Type, UID and Version columns.</summary>
public sealed partial class ExplorerPaneViewModel
{
    /// <summary>The second details column: the date, or an app's package type.</summary>
    public string DateColumnHeader => IsAppDrive ? Strings.Resources.S_COLUMN_TYPE : Strings.Resources.S_COLUMN_DATE_MODIFIED;

    /// <summary>The third details column: the file type, or an app's user ID.</summary>
    public string TypeColumnHeader => IsAppDrive ? Strings.Resources.S_COLUMN_USER_ID : Strings.Resources.S_COLUMN_TYPE;

    /// <summary>The fourth details column: the size, or an app's version.</summary>
    public string SizeColumnHeader => IsAppDrive ? Strings.Resources.S_COLUMN_VERSION : Strings.Resources.S_COLUMN_SIZE;

    private void NotifyColumnHeaders()
    {
        OnPropertyChanged(nameof(DateColumnHeader));
        OnPropertyChanged(nameof(TypeColumnHeader));
        OnPropertyChanged(nameof(SizeColumnHeader));
        OnPropertyChanged(nameof(IsSearchCurrentFolder));
        OnPropertyChanged(nameof(IsSearchAllSubfolders));
    }

    /// <summary>Lists the packages (system ones only when the setting shows them), then counts them on the drive.</summary>
    private async Task ListPackagesAsync(LogicalDeviceViewModel device, string path)
    {
        IsBusy = true;
        Status = "";

        var includeSystem = CoreData.Settings.ShowSystemPackages;
        var packages = await Task.Run(() => PackageCommands.ListPackages(device, includeSystem, (name, type, uid, version, apk) => new PackageBase(name, type, uid, version, apk)));
        if (CurrentPath != path || SelectedDevice != device)
            return;

        device.Drives.OfType<VirtualDriveViewModel>().FirstOrDefault(d => d.Type is AbstractDrive.DriveType.Package)?.SetItemsCount(packages.Count);
        WatchPackages(packages);
        KnownPackages = packages;
        ShowListing([.. packages.Select(FileItem.From)]);

        // Cached icons and names show at once; the rest load as rows show, or all now when preloading
        ApkIconService.ApplyCacheToPackages(packages);
        if (ApkIconService.ShouldPreloadOnAppDrive)
            ApkIconService.BeginPreloadPackages(packages);
    }

    /// <summary>The apps listed in the Apps drive, which the icon service reads.</summary>
    public IReadOnlyList<PackageBase> ListedPackages { get; private set; } = [];

    /// <summary>As the Windows app's Data.Packages: the last listed apps, kept after leaving the Apps drive for APK file icons.</summary>
    public IReadOnlyList<PackageBase> KnownPackages { get; private set; } = [];

    private void WatchPackages(IReadOnlyList<PackageBase> packages)
    {
        foreach (var old in ListedPackages)
            old.PropertyChanged -= OnPackagePropertyChanged;

        ListedPackages = packages;

        foreach (var package in packages)
            package.PropertyChanged += OnPackagePropertyChanged;
    }

    /// <summary>An app's name read from its APK replaces the package id in its row.</summary>
    private void OnPackagePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(PackageBase.DisplayName) || sender is not PackageBase package)
            return;

        ADB_Explorer.Platform.PlatformServices.Dispatcher.Post(() => Rename(package));
    }

    private void Rename(PackageBase package)
    {
        var index = _listing.FindIndex(i => ReferenceEquals(i.Package, package));
        if (index < 0 || _listing[index].Name == package.DisplayName)
            return;

        var old = _listing[index];
        var renamed = old with { Name = package.DisplayName };
        _listing[index] = renamed;

        var shown = Items.IndexOf(old);
        if (shown < 0)
            return;

        var selected = SelectedItems.ToList();
        var selectedAt = selected.IndexOf(old);
        Items[shown] = renamed;

        // The list drops a replaced item from its selection
        if (selectedAt >= 0)
        {
            selected[selectedAt] = renamed;
            SetSelection(selected, scrollTo: false);
        }
    }

    /// <summary>Leaving the Apps drive drops its queued icon loads, as the Windows app does on navigation.</summary>
    private void OnAppsPathChanged()
    {
        if (IsAppDrive)
            return;

        if (ListedPackages.Count > 0)
            WatchPackages([]);

        ApkIconService.CancelPending();
    }

    /// <summary>The columns' own orders: package type, UID and version code in place of date, type and size.</summary>
    private IEnumerable<FileItem> SortPackages(IEnumerable<FileItem> items) => SortColumn switch
    {
        SortColumn.Modified => Order(items, i => i.Package!.Type),
        SortColumn.Type => Order(items, i => i.Package!.Uid ?? -1),
        SortColumn.Size => Order(items, i => i.Package!.Version ?? -1),
        _ => Order(items, i => i.Name, NameComparer),
    };

    /// <summary>Selected apps, in the Apps drive.</summary>
    private List<PackageBase> SelectedPackages() => [.. ActionItems.Select(i => i.Package).OfType<PackageBase>()];

    /// <summary>Opens the folder of the selected app's APK, as the Windows app's Open APK location.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenApkLocation))]
    private void OpenApkLocation()
    {
        if (SelectedPackages() is [var package] && ParentPath(package.Path) is { } folder)
            NavigateToPath(folder);
    }

    private bool CanOpenApkLocation() => Actions.IsOpenApkLocationEnabled;

    /// <summary>Searches the web for the selected app's package name, as the Windows app's Search on the web.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenApkLocation))]
    private void SearchApkOnWeb()
    {
        if (SelectedPackages() is [var package])
        {
            // The default browser, through xdg-open on Linux
            var url = $"https://www.google.com/search?q={Uri.EscapeDataString(package.Name)}";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
    }
}

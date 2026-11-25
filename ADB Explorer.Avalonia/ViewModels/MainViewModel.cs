using System.Collections.ObjectModel;
using System.Collections.Specialized;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.Strings;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>The location of the drives view.</summary>
    private const string DrivesLocation = "";

    private readonly Devices _devices;

    private readonly DevicePolling _polling;

    private readonly string? _startPath;

    private readonly Stack<string> _back = new();

    private readonly Stack<string> _forward = new();

    private List<FileItem> _listing = [];

    private CancellationTokenSource _listingCts = new();

    public ObservableCollection<LogicalDeviceViewModel> DeviceList { get; } = [];

    public ObservableCollection<DriveViewModel> Drives { get; } = [];

    public ObservableCollection<FileItem> Items { get; } = [];

    public ObservableCollection<FileItem> SelectedItems { get; } = [];

    public ObservableCollection<Crumb> Crumbs { get; } = [];

    [ObservableProperty]
    public partial LogicalDeviceViewModel? SelectedDevice { get; set; }

    /// <summary>The folder shown, or <see cref="DrivesLocation"/> for the drives view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDrivesView))]
    [NotifyCanExecuteChangedFor(nameof(GoUpCommand))]
    public partial string CurrentPath { get; set; } = DrivesLocation;

    public bool IsDrivesView => CurrentPath == DrivesLocation;

    [ObservableProperty]
    public partial string PathText { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial SortColumn SortColumn { get; set; } = SortColumn.Name;

    [ObservableProperty]
    public partial bool SortDescending { get; set; }

    /// <param name="startPath">A folder to open on the first device instead of its drives.</param>
    public MainViewModel(Devices devices, DevicePolling polling, AppDeviceActions actions, string? startPath = null)
    {
        _devices = devices;
        _polling = polling;
        _startPath = string.IsNullOrWhiteSpace(startPath) ? null : startPath;

        _devices.UIList.CollectionChanged += OnDeviceListChanged;
        _polling.DrivesChanged += SyncDrives;
        actions.DeviceBrowseRequested += device => SelectedDevice = device;
        actions.DriveBrowseRequested += drive => Navigate(drive.Path);
        SelectedItems.CollectionChanged += (_, _) =>
        {
            UpdateStatus();
            NotifyFileCommands();
        };

        SyncDevices();
        UpdateStatus();
    }

    private void OnDeviceListChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncDevices();

    private void SyncDevices()
    {
        var current = _devices.LogicalDeviceViewModels.Where(d => Devices.IsShown(d, _devices)).ToList();

        for (var i = DeviceList.Count - 1; i >= 0; i--)
        {
            if (!current.Contains(DeviceList[i]))
                DeviceList.RemoveAt(i);
        }

        foreach (var device in current.Where(d => !DeviceList.Contains(d)))
        {
            DeviceList.Add(device);
        }

        if (SelectedDevice is not null && !DeviceList.Contains(SelectedDevice))
            SelectedDevice = null;

        SelectedDevice ??= DeviceList.FirstOrDefault(d => d.Status is DeviceStatus.Ok);

        if (SelectedDevice is null)
            UpdateStatus();
    }

    private void SyncDrives()
    {
        Drives.Clear();
        if (SelectedDevice is null)
            return;

        foreach (var drive in SelectedDevice.Drives)
        {
            Drives.Add(drive);
        }

        if (IsDrivesView)
            UpdateStatus();
    }

    // The friendly name loads after the device appears; the first crumb follows it
    partial void OnSelectedDeviceChanged(LogicalDeviceViewModel? oldValue, LogicalDeviceViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.PropertyChanged -= OnSelectedDevicePropertyChanged;

        if (newValue is not null)
            newValue.PropertyChanged += OnSelectedDevicePropertyChanged;

        NotifyFileCommands();
    }

    partial void OnCurrentPathChanged(string value) => NotifyFileCommands();

    private void OnSelectedDevicePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LogicalDeviceViewModel.Name) or null)
            UpdateCrumbs();
    }

    partial void OnSelectedDeviceChanged(LogicalDeviceViewModel? value)
    {
        Devices.SetOpenDevice(value);
        _back.Clear();
        _forward.Clear();
        SyncDrives();

        if (value is null)
        {
            ShowLocation(DrivesLocation);
            return;
        }

        _ = _polling.PollDrivesAsync(value, CancellationToken.None);
        ShowLocation(_startPath ?? DrivesLocation);
    }

    [RelayCommand]
    private void NavigateToPathText()
    {
        var path = PathText.Trim();
        if (path.Length > 0)
            Navigate(path);
    }

    [RelayCommand]
    private void NavigateToCrumb(Crumb crumb) => Navigate(crumb.Path);

    [RelayCommand]
    private void ShowDrives() => Navigate(DrivesLocation);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack()
    {
        _forward.Push(CurrentPath);
        ShowLocation(_back.Pop());
    }

    private bool CanGoBack() => _back.Count > 0;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void GoForward()
    {
        _back.Push(CurrentPath);
        ShowLocation(_forward.Pop());
    }

    private bool CanGoForward() => _forward.Count > 0;

    /// <summary>Up from a drive's root leads to the drives view.</summary>
    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void GoUp()
    {
        var parent = ParentPath(CurrentPath);
        if (parent is null || Drives.Any(d => d.Path == CurrentPath))
            parent = DrivesLocation;

        Navigate(parent);
    }

    private bool CanGoUp() => !IsDrivesView;

    [RelayCommand]
    private void Refresh()
    {
        if (IsDrivesView)
            _ = _polling.PollDrivesAsync(SelectedDevice, CancellationToken.None);
        else
            ShowLocation(CurrentPath);
    }

    [RelayCommand]
    private void SortBy(SortColumn column)
    {
        if (SortColumn == column)
            SortDescending = !SortDescending;
        else
        {
            SortColumn = column;
            SortDescending = false;
        }

        ApplySort();
    }

    /// <summary>Opens a folder or a link to one; files have nothing to open yet.</summary>
    public void Open(FileItem? item)
    {
        if (item is { IsFolderLike: true })
            Navigate(item.FullPath);
    }

    public void OpenDrive(DriveViewModel? drive)
    {
        if (drive is not null)
            Navigate(drive.Path);
    }

    /// <summary>Goes to a location as a new history step.</summary>
    private void Navigate(string path)
    {
        if (path == CurrentPath)
        {
            ShowLocation(path);
            return;
        }

        _back.Push(CurrentPath);
        _forward.Clear();
        ShowLocation(path);
    }

    private void ShowLocation(string path)
    {
        _listingCts.Cancel();
        _listingCts = new();

        CurrentPath = path;
        PathText = path;
        UpdateCrumbs();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
        Items.Clear();
        SelectedItems.Clear();

        if (path == DrivesLocation || SelectedDevice is not { } device)
        {
            UpdateStatus();
            return;
        }

        _ = ListAsync(device, path, _listingCts.Token);
    }

    private async Task ListAsync(LogicalDeviceViewModel device, string path, CancellationToken cancellationToken)
    {
        IsBusy = true;
        Status = "";
        try
        {
            var items = await Task.Run(() => AdbService.ListDirectoryEntries(device.ID, path, cancellationToken)
                .Where(s => s.FullName is not ("." or ".."))
                .Select(FileItem.From)
                .ToList(), cancellationToken);

            if (cancellationToken.IsCancellationRequested)
                return;

            _listing = items;
            ApplySort();
            UpdateStatus();

            if (_pendingError is not null)
            {
                Status = _pendingError;
                _pendingError = null;
            }
        }
        catch (OperationCanceledException)
        { }
        catch (Exception e)
        {
            if (!cancellationToken.IsCancellationRequested)
                Status = e.Message;
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
                IsBusy = false;
        }
    }

    private void ApplySort()
    {
        IEnumerable<FileItem> sorted = SortColumn switch
        {
            SortColumn.Size => Order(_listing, i => i.Size ?? -1),
            SortColumn.Modified => Order(_listing, i => i.Modified ?? DateTime.MinValue),
            _ => Order(_listing, i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };

        Items.Clear();
        foreach (var item in sorted)
        {
            Items.Add(item);
        }
    }

    /// <summary>Folders stay first in either direction.</summary>
    private IEnumerable<FileItem> Order<TKey>(IEnumerable<FileItem> items, Func<FileItem, TKey> key, IComparer<TKey>? comparer = null)
    {
        var folders = items.OrderByDescending(i => i.IsFolderLike);

        return SortDescending ? folders.ThenByDescending(key, comparer) : folders.ThenBy(key, comparer);
    }

    private void UpdateCrumbs()
    {
        Crumbs.Clear();
        if (SelectedDevice is null)
            return;

        Crumbs.Add(new(SelectedDevice.Name, DrivesLocation));
        if (IsDrivesView)
            return;

        // Start from the deepest drive containing the path, shown by its name
        var drive = Drives.Where(d => IsUnder(CurrentPath, d.Path)).MaxBy(d => d.Path.Length);
        var prefix = drive?.Path.TrimEnd('/') ?? "";
        if (drive is not null)
            Crumbs.Add(new(drive.DisplayName, drive.Path));
        else
            Crumbs.Add(new("/", "/"));

        var built = prefix;
        foreach (var part in CurrentPath[prefix.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            built = $"{built}/{part}";
            Crumbs.Add(new(part, built));
        }
    }

    private static bool IsUnder(string path, string root)
    {
        var trimmed = root.TrimEnd('/');

        return path == root || path == trimmed || path.StartsWith(trimmed + "/", StringComparison.Ordinal);
    }

    private static string? ParentPath(string path)
    {
        var trimmed = path.TrimEnd('/');
        if (trimmed.Length == 0)
            return null;

        var slash = trimmed.LastIndexOf('/');

        return slash <= 0 ? "/" : trimmed[..slash];
    }

    private void UpdateStatus()
    {
        if (SelectedDevice is null)
        {
            Status = DeviceList.Count == 0
                ? "No device. Connect one with USB debugging allowed."
                : "Select a device.";
            return;
        }

        if (IsDrivesView)
        {
            Status = "";
            return;
        }

        Status = SelectedItems.Count > 0
            ? $"{Plurals.Items(Items.Count)}, {SelectedItems.Count} selected"
            : Plurals.Items(Items.Count);
    }
}

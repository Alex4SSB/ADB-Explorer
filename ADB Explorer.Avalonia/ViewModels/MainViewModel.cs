using System.Collections.ObjectModel;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;
using ADB_Explorer.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly DeviceBrowser _browser = new();

    private readonly string _startPath;

    private bool _serverStarted;

    // Ignores a listing that finishes after a newer navigation started
    private int _navigationId;

    public ObservableCollection<DeviceItem> Devices { get; } = [];

    public ObservableCollection<FileItem> Items { get; } = [];

    [ObservableProperty]
    public partial DeviceItem? SelectedDevice { get; set; }

    [ObservableProperty]
    public partial FileItem? SelectedItem { get; set; }

    /// <summary>The folder shown in the list.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoUpCommand))]
    public partial string CurrentPath { get; set; } = "";

    /// <summary>The path box's text, which may differ from <see cref="CurrentPath"/> while being edited.</summary>
    [ObservableProperty]
    public partial string PathText { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <param name="startPath">The folder to open on each device; defaults to internal storage.</param>
    public MainViewModel(string? startPath = null)
    {
        _startPath = string.IsNullOrWhiteSpace(startPath) ? AdbExplorerConst.DEFAULT_PATH : startPath;
        _ = RefreshDevicesAsync();
    }

    [RelayCommand]
    private async Task RefreshDevicesAsync()
    {
        IsBusy = true;
        try
        {
            var selected = SelectedDevice?.Data.Serial;
            var devices = await Task.Run(() =>
            {
                if (!_serverStarted)
                {
                    _browser.StartServer();
                    _serverStarted = true;
                }

                return _browser.GetDevices();
            });

            Devices.Clear();
            foreach (var device in devices)
            {
                Devices.Add(device);
            }

            SelectedDevice = Devices.FirstOrDefault(d => d.Data.Serial == selected) ?? Devices.FirstOrDefault();
            if (SelectedDevice is null)
            {
                Items.Clear();
                Status = "No authorized device. Connect a device with USB debugging allowed, then refresh.";
            }
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSelectedDeviceChanged(DeviceItem? value)
    {
        if (value is not null)
            _ = NavigateAsync(_startPath);
    }

    [RelayCommand]
    private Task NavigateToPathTextAsync() => NavigateAsync(PathText.Trim());

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private Task GoUpAsync() => NavigateAsync(DeviceBrowser.Parent(CurrentPath) ?? "/");

    private bool CanGoUp() => DeviceBrowser.Parent(CurrentPath) is not null;

    [RelayCommand]
    private Task ReloadAsync() => NavigateAsync(CurrentPath);

    /// <summary>Opens a folder or a link to one; files have nothing to open in this proof of concept.</summary>
    public Task OpenAsync(FileItem? item)
    {
        if (item is not { IsFolderLike: true })
            return Task.CompletedTask;

        return NavigateAsync(item.FullPath);
    }

    private async Task NavigateAsync(string path)
    {
        if (SelectedDevice is not { } device || string.IsNullOrEmpty(path))
            return;

        var id = ++_navigationId;
        IsBusy = true;
        PathText = path;
        try
        {
            var items = await Task.Run(() => _browser.List(device.Data, path));
            if (id != _navigationId)
                return;

            Items.Clear();
            foreach (var item in items)
            {
                Items.Add(item);
            }

            CurrentPath = path;
            Status = Plurals.Items(items.Count);
        }
        catch (Exception e)
        {
            if (id != _navigationId)
                return;

            // Keep showing the previous folder; restore its path in the box
            PathText = CurrentPath;
            Status = $"Couldn't open {path}: {e.Message}";
        }
        finally
        {
            if (id == _navigationId)
                IsBusy = false;
        }
    }
}

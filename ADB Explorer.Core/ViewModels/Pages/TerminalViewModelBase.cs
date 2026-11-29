using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using ADB_Explorer.Platform;

namespace ADB_Explorer.ViewModels.Pages;

/// <summary>
/// The Terminal page: a command run on a target (an online device's shell, or adb itself), its stdout and stderr.
/// The targets follow the devices list once <see cref="AttachToDevices"/> is called.
/// </summary>
public partial class TerminalViewModelBase : ObservableObject
{
    private Devices? _devices;

    /// <summary>adb itself, always the first target.</summary>
    public AdbTerminalDevice AdbEntry { get; } = new();

    /// <summary>adb, then the online devices.</summary>
    public ObservableCollection<object> DevicesView { get; } = [];

    [ObservableProperty]
    public partial DeviceViewModel? SelectedDevice { get; set; }

    public TerminalViewModelBase() => DevicesView.Add(AdbEntry);

    /// <summary>Runs <paramref name="input"/> on the selected target; null when nothing is selected.</summary>
    public (string StdOut, string StdErr)? Execute(string input)
    {
        string stdout, stderr;

        if (SelectedDevice is LogicalDeviceViewModel selectedDevice)
            AdbService.ExecuteDeviceAdbShellCommand(selectedDevice.ID, "", out stdout, out stderr, CancellationToken.None, input);
        else if (SelectedDevice is AdbTerminalDevice)
            AdbService.ExecuteAdbCommand("", out stdout, out stderr, CancellationToken.None, input);
        else
            return null;

        return (stdout, stderr);
    }

    /// <summary>Follows <paramref name="devices"/> from now on; a second call does nothing.</summary>
    public void AttachToDevices(Devices devices)
    {
        if (_devices is not null)
            return;

        _devices = devices;

        foreach (var item in devices.UIList)
            item.PropertyChanged += DeviceItem_PropertyChanged;

        devices.UIList.CollectionChanged += UIList_CollectionChanged;

        RefreshDeviceList();
    }

    /// <summary>Selects the first online device, or adb when none is.</summary>
    public void SelectDefault()
    {
        SelectedDevice = DevicesView.OfType<LogicalDeviceViewModel>().FirstOrDefault();
        SelectedDevice ??= AdbEntry;
    }

    private void UIList_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (DeviceViewModel item in e.NewItems)
                item.PropertyChanged += DeviceItem_PropertyChanged;
        }

        if (e.OldItems is not null)
        {
            foreach (DeviceViewModel item in e.OldItems)
                item.PropertyChanged -= DeviceItem_PropertyChanged;
        }

        PlatformServices.Dispatcher.Invoke(RefreshDeviceList);
    }

    private void DeviceItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceViewModel.Status))
            PlatformServices.Dispatcher.Invoke(RefreshDeviceList);
    }

    private void RefreshDeviceList()
    {
        if (_devices?.UIList is null)
            return;

        var activeDevices = _devices.UIList
            .OfType<LogicalDeviceViewModel>()
            .Where(d => d.Status is DeviceStatus.Ok)
            .ToList();

        for (int i = DevicesView.Count - 1; i >= 0; i--)
        {
            if (DevicesView[i] is LogicalDeviceViewModel d && !activeDevices.Contains(d))
                DevicesView.RemoveAt(i);
        }

        foreach (var device in activeDevices.Where(d => !DevicesView.Contains(d)))
            DevicesView.Add(device);

        if (SelectedDevice is not LogicalDeviceViewModel { Status: DeviceStatus.Ok })
            SelectDefault();
    }
}

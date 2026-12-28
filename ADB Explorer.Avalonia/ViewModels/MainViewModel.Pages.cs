using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using ADB_Explorer.ViewModels.Pages;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>The page shown; <see cref="Navigation.SpecialLocation.None"/> is the explorer. The app starts on Devices, as the Windows app.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExplorerPage), nameof(IsSettingsPage), nameof(IsDevicesPage), nameof(IsTerminalPage), nameof(IsOperationsPage), nameof(IsLogPage), nameof(IsPlaceholderPage), nameof(ActivePageTitle))]
    public partial Navigation.SpecialLocation ActivePage { get; set; } = Navigation.SpecialLocation.Devices;

    // The first device selected on its own opens in the explorer only with AutoOpen, once
    private bool _autoOpenDone;

    public bool IsExplorerPage => ActivePage is Navigation.SpecialLocation.None;

    public bool IsSettingsPage => ActivePage is Navigation.SpecialLocation.Settings;

    public bool IsDevicesPage => ActivePage is Navigation.SpecialLocation.Devices;

    public bool IsTerminalPage => ActivePage is Navigation.SpecialLocation.Terminal;

    public bool IsOperationsPage => ActivePage is Navigation.SpecialLocation.Operations;

    public bool IsLogPage => ActivePage is Navigation.SpecialLocation.Log;

    /// <summary>Pages with no view here yet, which show their title instead.</summary>
    public bool IsPlaceholderPage => !IsExplorerPage && !IsSettingsPage && !IsDevicesPage && !IsTerminalPage && !IsOperationsPage && !IsLogPage;

    /// <summary>The Terminal page; its targets follow the devices list.</summary>
    public TerminalViewModelBase Terminal { get; } = new();

    private OperationsPageViewModel? _operationsPage;

    public OperationsPageViewModel OperationsPage => _operationsPage ??= new(Queue) { OpenOnDevice = OpenOperationFolder };

    /// <summary>An operation's device folder, from the Operations page: in this tab, on its device.</summary>
    private void OpenOperationFolder(LogicalDeviceViewModel device, string path)
    {
        if (ReferenceEquals(SelectedDevice, device))
        {
            NavigateTo(ExplorerPaneViewModel.LocationOf(path));
            return;
        }

        ShowExplorer();
        SetPendingPath(path);
        SelectedDevice = device;
    }

    /// <summary>The Devices page's phones and tablets (USB, Wi-Fi, recovery), as the Windows app's first column.</summary>
    public ObservableCollection<LogicalDeviceViewModel> PhoneDevices { get; } = [];

    /// <summary>The Devices page's running emulators, in a column of their own.</summary>
    public ObservableCollection<LogicalDeviceViewModel> EmulatorDevices { get; } = [];

    /// <summary>The SDK's AVDs that aren't running, to launch, under the running emulators.</summary>
    public ObservableCollection<EmulatorPackageDeviceViewModel> EmulatorPackages { get; } = [];

    public bool HasEmulatorDevices => EmulatorDevices.Count > 0 || EmulatorPackages.Count > 0;

    /// <summary>The card to type an address into, to connect or pair over Wi-Fi.</summary>
    public NewDeviceViewModel NewDevice => _devices.UIList.OfType<NewDeviceViewModel>().First(d => d is not HistoryDeviceViewModel);

    /// <summary>adb's mDNS discovery and this PC's pairing QR code.</summary>
    public MdnsService? Mdns
    {
        get;
        init
        {
            // Set after the constructor's first sync, and with device polling off nothing syncs again
            field = value;
            SyncSecondaryCards();
            CoreData.Settings.PropertyChanged += OnMdnsSettingChanged;
        }
    }

    /// <summary>Phones offering to pair by code, found by mDNS.</summary>
    public ObservableCollection<ServiceDeviceViewModel> ServiceDevices { get; } = [];

    /// <summary>The mDNS card's way to Google's adb, when the one in use has no mDNS.</summary>
    public PlatformToolsSetupViewModel PlatformTools => field ??= new(WebClient, PickPathAsync);

    /// <summary>The snap's card for turning on its access to USB.</summary>
    private SnapUsbViewModel SnapUsb => field ??= new(text => Prompts?.CopyTextAsync(text) ?? Task.CompletedTask);

    /// <summary>The mDNS setting shows or hides the card at once; turned on, discovery is checked again.</summary>
    private void OnMdnsSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppSettingsBase.EnableMdns))
            return;

        SyncSecondaryCards();
        if (Settings.EnableMdns && !AdbService.IsMdnsDisabledByUser && IsAdbValid)
            Mdns?.Restart();
    }

    /// <summary>Restarts adb so discovery is checked again; as the Windows app, it runs on the UI thread.</summary>
    [RelayCommand]
    private void RestartMdns() => Mdns?.Restart();

    [RelayCommand]
    private void ToggleMdnsTips()
    {
        if (Mdns is { } mdns)
            mdns.ShowTips = !mdns.ShowTips;
    }

    [RelayCommand]
    private async Task CopyMdnsDiagnosticsAsync()
    {
        if (Mdns is not { } mdns || Prompts is not { } prompts)
            return;

        var savedDevices = _devices.HistoryDeviceViewModels.Count();
        var report = await Task.Run(() => WifiDiagnostics.GetReport(mdns, savedDevices));

        await prompts.CopyTextAsync(report);
    }

    /// <summary>As the Windows app's: restarts adb with a new QR code, and forgets the saved devices if asked to.</summary>
    [RelayCommand]
    private async Task ResetMdnsAsync()
    {
        if (Mdns is not { } mdns)
            return;

        var choice = await ChooseAsync(Strings.Resources.S_RESET_WIFI,
                                       Strings.Resources.S_RESET_WIFI_INFO,
                                       Strings.Resources.S_RESET_WIFI_BUTTON,
                                       _devices.HistoryDeviceViewModels.Any() ? Strings.Resources.S_RESET_WIFI_FORGET : null);

        if (choice is Services.PromptChoice.Cancel)
            return;

        if (choice is Services.PromptChoice.Secondary)
            _devices.ClearHistoryDevices();

        await mdns.Restart();
    }

    /// <summary>The app's settings, for the Devices page's polling ring and refresh button.</summary>
    public AppSettingsBase Settings => CoreData.Settings;

    /// <summary>Lists devices once, for when device polling is off.</summary>
    [RelayCommand]
    private Task RefreshDevicesAsync() => Task.Run(() => Polling.RefreshDevicesAsync(CancellationToken.None));

    /// <summary>Saved Wi-Fi devices not connected now, under the new-device card.</summary>
    public ObservableCollection<HistoryDeviceViewModel> HistoryDevices { get; } = [];

    /// <summary>A manual connect or pair runs; the cards show progress and their buttons wait.</summary>
    public bool IsManualConnectInProgress => _devices.IsManualPairingInProgress;

    private void OnDevicesPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Devices.IsManualPairingInProgress))
            return;

        OnPropertyChanged(nameof(IsManualConnectInProgress));

        foreach (var device in _devices.UIList.OfType<NewDeviceViewModel>())
            device.ConnectCommand.NotifyIsEnabledChanged();
    }

    // A saved device is hidden while a listed one has its IP, which is read after the device is listed
    private void OnListedDevicePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DeviceViewModel.IpAddress))
            SyncDevicePage();
    }

    private void SyncDevicePage()
    {
        // Sorted by type, as the Windows app's page
        var shown = DeviceList.OrderBy(d => d.Type).ToList();
        SyncCards(PhoneDevices, [.. shown.Where(d => d.Type is not DeviceType.Emulator)]);
        SyncCards(EmulatorDevices, [.. shown.Where(d => d.Type is DeviceType.Emulator)]);
        SyncCards(HistoryDevices, [.. _devices.HistoryDeviceViewModels.Where(d => Devices.IsShown(d, _devices))]);
        SyncCards(ServiceDevices, [.. _devices.ServiceDeviceViewModels.Where(d => Devices.IsShown(d, _devices))]);
        SyncCards(EmulatorPackages, [.. _devices.UIList.OfType<EmulatorPackageDeviceViewModel>().Where(d => Devices.IsShown(d, _devices))]);
        OnPropertyChanged(nameof(HasEmulatorDevices));
        SyncSecondaryCards();
    }

    /// <summary>
    /// The last column's cards in one list, as the Windows app's: mDNS (this view-model), its phones,
    /// the new-device card, then saved devices. A snap that can't reach USB says so above them.
    /// </summary>
    public ObservableCollection<object> SecondaryCards { get; } = [];

    /// <summary>As the Windows app: the last column splits in two when no phone is connected, unless it holds one card.</summary>
    public int SecondaryColumns => PhoneDevices.Count == 0 && SecondaryCards.Count != 1 ? 2 : 1;

    private void SyncSecondaryCards()
    {
        List<object> wanted = [];
        SnapUsb.Missing = Polling.MissingSnapUsb;
        if (SnapUsb.Missing.Count > 0 && !PhoneDevices.Any(d => d.HasUsbConnection))
            wanted.Add(SnapUsb);

        if (Mdns is not null && Settings.EnableMdns)
            wanted.Add(this);

        wanted.AddRange(ServiceDevices);
        wanted.Add(NewDevice);
        wanted.AddRange(HistoryDevices);

        SyncCards(SecondaryCards, wanted);
        OnPropertyChanged(nameof(SecondaryColumns));
    }

    private static void SyncCards<T>(ObservableCollection<T> cards, List<T> wanted)
    {
        for (var i = cards.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(cards[i]))
                cards.RemoveAt(i);
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var at = cards.IndexOf(wanted[i]);
            if (at < 0)
                cards.Insert(i, wanted[i]);
            else if (at != i)
                cards.Move(at, i);
        }
    }

    private SettingsPageViewModel? _settingsPage;

    /// <summary>Created on first use, after the window can show pickers.</summary>
    public SettingsPageViewModel SettingsPage => _settingsPage ??= new(PickPathAsync, ChooseAsync);

    private Task<string?> PickPathAsync(string title, bool file)
        => Prompts?.PickPathAsync(title, file) ?? Task.FromResult<string?>(null);

    private Task<Services.PromptChoice> ChooseAsync(string title, string message, string primary, string? secondary)
        => Prompts?.ChooseAsync(title, message, primary, secondary) ?? Task.FromResult(Services.PromptChoice.Cancel);

    public string ActivePageTitle => Sidebar.FooterItems.FirstOrDefault(i => i.Page == ActivePage)?.Title ?? "";

    private bool _isFooterHovered;

    /// <summary>Set while the pointer is over the pages below the tree, which expands them on the explorer page.</summary>
    public bool IsFooterHovered
    {
        get => _isFooterHovered;
        set
        {
            if (!SetProperty(ref _isFooterHovered, value))
                return;

            UpdateSidebar();
        }
    }

    /// <summary>Set while the page follows the tab's history, so showing it isn't recorded again.</summary>
    private bool _syncingPage;

    /// <summary>Shows the page a history step or tab stands for, the explorer for a folder, without a new step.</summary>
    internal void ShowPageOf(AdbLocation? location)
    {
        _syncingPage = true;

        try
        {
            ActivePage = location is { IsPage: true } ? location.Location : Navigation.SpecialLocation.None;
        }
        finally
        {
            _syncingPage = false;
        }
    }

    partial void OnActivePageChanged(Navigation.SpecialLocation value)
    {
        // As the Windows app's TabPageSync: a page is a step in the tab's history, which names the tab
        if (!_syncingPage)
        {
            if (AdbLocation.PageLocations.Contains(value))
                Pane.RecordPage(value);
            else if (Pane.History.Current is { IsPage: true })
                Pane.LeavePage();
        }

        Polling.IsDevicesPage = value is Navigation.SpecialLocation.Devices;

        // As the Windows app: the terminal picks the first online device each time it opens
        if (value is Navigation.SpecialLocation.Terminal)
            Terminal.SelectDefault();

        UpdateSidebar();
        Pane.UpdateCrumbs();
        SyncTree();
    }

    private void UpdateSidebar() => Sidebar.Update(IsNavigationEnabled, IsExplorerPage, IsFooterHovered);

    /// <summary>Whether adb passed its checks; true until it's first checked, so the window doesn't flash to Settings.</summary>
    [ObservableProperty]
    public partial bool IsNavigationEnabled { get; set; } = true;

    /// <summary>While adb's server swaps for another adb's; devices drop meanwhile, so the window waits under a fog.</summary>
    [ObservableProperty]
    public partial bool IsSwitchingAdb { get; set; }

    /// <summary>As the Windows app: without a usable adb only Settings shows, open on Working Directories.</summary>
    public void ApplyAdbStatus()
    {
        IsNavigationEnabled = AdbState.Current.Status is AdbStatus.Valid;
        IsAdbValid = IsNavigationEnabled;
        if (!IsNavigationEnabled)
        {
            SettingsPage.ShowWorkingDirectoriesGroup();
            ActivePage = Navigation.SpecialLocation.Settings;
        }

        UpdateSidebar();
    }

    [RelayCommand]
    private void OpenSidebarItem(SidebarItem? item)
    {
        if (item is null)
            return;

        if (item.Kind is SidebarItemKind.More)
            IsFooterHovered = true;
        else if (item.Kind is SidebarItemKind.Page)
            ActivePage = item.Page;
    }

    /// <summary>Returns to the explorer, as picking a tree item does.</summary>
    public void ShowExplorer() => ActivePage = Navigation.SpecialLocation.None;
}

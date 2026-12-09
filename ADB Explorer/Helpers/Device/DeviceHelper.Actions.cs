namespace ADB_Explorer.Helpers;

public static partial class DeviceHelper
{
    public static void BrowseDeviceAction(LogicalDeviceViewModel device)
    {
        // Opening runs from DeviceToOpen's change handler, which doesn't fire for the same device -
        // e.g. browsing the device the selected tab already shows must still return to Explorer.
        if (Data.DevicesObject.DeviceToOpen?.ID == device.ID)
            OpenDevice(device);
        else
            Data.DevicesObject.DeviceToOpen = device;
    }

    public static void SideloadDeviceAction(LogicalDeviceViewModel device)
    {
        OpenFileDialog dialog = new()
        {
            Title = Strings.Resources.S_SIDELOAD_ROM_TITLE,
            Filter = $"{Strings.Resources.S_ROM_FILE}|*.zip",
            Multiselect = false,
        };

        if (dialog.ShowDialog() is not true)
            return;

        var res = AdbService.ExecuteDeviceAdbCommand(device.ID, "sideload", out string stdout, out string stderr, CancellationToken.None, AdbService.EscapeAdbString(dialog.FileName));
        DialogService.ShowMessage(string.Join('\n', stdout, stderr),
                                  Strings.Resources.S_REBOOT_SIDELOAD,
                                  res == 0 ? DialogService.DialogIcon.Informational
                                           : DialogService.DialogIcon.Critical,
                                  error: res == 0 ? null : DialogError.SideloadFailed);
    }

    private static async void RemoveDeviceAction(DeviceViewModel device)
    {
        var message = device.Type is DeviceType.Emulator
            ? Strings.Resources.S_KILL_EMULATOR
            : Strings.Resources.S_REM_DEVICE;

        var name = device switch
        {
            HistoryDeviceViewModel dev when string.IsNullOrEmpty(dev.DeviceName) => dev.IpAddress,
            HistoryDeviceViewModel dev => dev.DeviceName,
            LogicalDeviceViewModel dev => dev.Name,
            _ => throw new NotImplementedException(),
        };

        var title = device.Type is DeviceType.Emulator
            ? Strings.Resources.S_KILL_EMULATOR_TITLE
            : Strings.Resources.S_REM_DEVICE_TITLE;

        var dialogTask = await DialogService.ShowConfirmation(message, string.Format(title, name));
        if (dialogTask.Item1 is not Wpf.Ui.Controls.ContentDialogResult.Primary)
            return;

        if (device.Type is DeviceType.Emulator)
        {
            try
            {
                AdbService.KillEmulator(device.ID);
            }
            catch (Exception ex)
            {
                DialogService.ShowMessage(ex.Message,
                                          Strings.Resources.S_DISCONN_FAILED_TITLE,
                                          DialogService.DialogIcon.Critical,
                                          copyToClipboard: true,
                                          error: DialogError.DisconnectFailed);
                return;
            }
        }
        else if (device is LogicalDeviceViewModel logical && logical.Connections.Any(c => c.Type is DeviceType.Remote))
        {
            try
            {
                logical.ForgetWifi();

                foreach (var connection in logical.Connections.Where(c => c.Type is DeviceType.Remote))
                    AdbService.DisconnectNetworkDevice(connection.ID, CancellationToken.None);
            }
            catch (Exception ex)
            {
                DialogService.ShowMessage(ex.Message,
                                          Strings.Resources.S_DISCONN_FAILED_TITLE,
                                          DialogService.DialogIcon.Critical,
                                          copyToClipboard: true,
                                          error: DialogError.DisconnectFailed);
                return;
            }
        }
        else if (device.Type is DeviceType.History)
        { } // No additional action is required
        else
        {
            throw new NotImplementedException();
        }

        // Still reachable over USB or mDNS - only its IP connections were dropped.
        if (device is LogicalDeviceViewModel { Connections: var connections } && connections.Any(c => c.Type is not DeviceType.Remote))
        {
            DeviceListSetup();
            return;
        }

        RemoveDevice(device);
    }

    public static DeviceAction RemoveDeviceCommand(DeviceViewModel device) => new(
            () => device.Type is DeviceType.History
                || !Data.DevicesObject.IsManualPairingInProgress && IsRemovable(device),
            () => RemoveDeviceAction(device),
            device.Type switch
            {
                DeviceType.Emulator => Strings.Resources.S_REM_EMU,
                DeviceType.History => Strings.Resources.S_REM_HIST_DEV,
                _ when device is LogicalDeviceViewModel => Strings.Resources.S_REM_DEV,
                _ => "",
            });

    private static bool IsRemovable(DeviceViewModel device)
    {
        if (device.Type is DeviceType.Emulator)
            return true;

        return device is LogicalDeviceViewModel logical && logical.Connections.Any(c => c.Type is DeviceType.Remote);
    }

    public static DeviceAction ToggleRootDeviceCommand(LogicalDeviceViewModel device) => new(
        () => device.Root is not RootStatus.Forbidden
            && device.Status is DeviceStatus.Ok
            && device.Type is not DeviceType.Sideload and not DeviceType.Recovery,
        () => ToggleRootAction(device));

    private static async void ToggleRootAction(LogicalDeviceViewModel device)
    {
        bool rootEnabled = device.Root is RootStatus.Enabled;

        await Task.Run(() => device.EnableRoot(!rootEnabled));

        if (device.Root is RootStatus.Forbidden)
        {
            App.SafeInvoke(() => DialogService.ShowMessage(Strings.Resources.S_ROOT_FORBID,
                                                           Strings.Resources.S_ROOT_FORBID_TITLE,
                                                           DialogService.DialogIcon.Critical,
                                                           copyToClipboard: true,
                                                           error: DialogError.RootForbidden));
        }
    }

    public static DeviceAction ConnectDeviceCommand(NewDeviceViewModel device) => new(
        () => ManualDeviceConnect.CanConnect(device),
        () => Data.DevicesObject.DeviceToConnect = device);

    public static DeviceAction LaunchWsa(WsaPkgDeviceViewModel device) => new(
        () => device.Status is DeviceStatus.Ok,
        async () =>
        {
            if (Data.Settings.ShowLaunchWsaMessage)
            {
                var result = await DialogService.ShowConfirmation(Strings.Resources.S_WSA_LAUNCH,
                                                                  Strings.Resources.S_WSA_DIALOG_TITLE,
                                                                  primaryText: Strings.Resources.S_BUTTON_LAUNCH,
                                                                  checkBoxText: Strings.Resources.S_DONT_SHOW_AGAIN,
                                                                  icon: DialogService.DialogIcon.Exclamation,
                                                                  censorContent: false);

                Data.Settings.ShowLaunchWsaMessage = !result.Item2;

                if (result.Item1 is not Wpf.Ui.Controls.ContentDialogResult.Primary)
                    return;
            }

            try
            {
                device.SetLastLaunch();
                device.SetStatus(DeviceStatus.Unauthorized);
                Process.Start($"{AdbExplorerConst.WSA_PROCESS_NAME}.exe");
            }
            catch (Exception ex)
            {
                device.SetStatus(DeviceStatus.Ok);
                DialogService.ShowMessage(ex.Message,
                                          Strings.Resources.S_WSA_DIALOG_TITLE,
                                          DialogService.DialogIcon.Critical,
                                          copyToClipboard: true,
                                          error: DialogError.WsaLaunchFailed);
            }
        });

    public static DeviceAction LaunchEmulator(EmulatorPackageDeviceViewModel device) => new(
        () => device.Status is DeviceStatus.Ok,
        () =>
        {
            try
            {
                device.SetLastLaunch();
                device.SetStatus(DeviceStatus.Unauthorized);
                EmulatorHelper.LaunchAvd(device.AvdName);
            }
            catch (Exception ex)
            {
                device.SetStatus(DeviceStatus.Ok);
                DialogService.ShowMessage(ex.Message,
                                          Strings.Resources.S_EMULATOR_DIALOG_TITLE,
                                          DialogService.DialogIcon.Critical,
                                          copyToClipboard: true,
                                          error: DialogError.EmulatorLaunchFailed);
            }
        });

    public static async void ConnectDevice(NewDeviceViewModel device)
    {
        var result = await ManualDeviceConnect.RunAsync(Data.DevicesObject, device);

        if (result.Success)
        {
            DeviceListSetup(result.ConnectedAddress);
            return;
        }

        if (result.ErrorTitle is null)
            return;

        var error = result.Failed is ManualDeviceConnect.Failure.Pairing
            ? DialogError.PairingFailed
            : DialogError.ConnectionFailed;

        DialogService.ShowMessage(result.Error ?? "",
                                  result.ErrorTitle,
                                  DialogService.DialogIcon.Critical,
                                  copyToClipboard: true,
                                  error: error);
    }

    public static void RemoveDevice(DeviceViewModel device)
    {
        switch (device)
        {
            case LogicalDeviceViewModel logical:
                if (logical.IsOpen)
                {
                    Data.DeviceCts.Cancel();
                    Data.DeviceCts.Dispose();
                    Data.DeviceCts = new();

                    ThumbnailService.StopLoading();
                    ApkIconService.CancelPending();
                    DriveHelper.ClearDrives();
                    FileActionLogic.ClearExplorer();
                    Data.FileActions.IsExplorerVisible = false;
                    Data.DirList = null!;
                    Data.DevicesObject.DeviceToOpen = null;
                }

                Data.DevicesObject.UIList.Remove(device);
                DeviceListSetup();

                break;
            case HistoryDeviceViewModel hist:
                Data.DevicesObject.RemoveHistoryDevice(hist);

                break;
            default:
                throw new NotSupportedException();
        }
    }

    /// <summary>
    /// Browses <paramref name="device"/> in the focused pane, which keeps its history - the way the
    /// Devices page's Browse button and the navigation tree's device nodes work.
    /// </summary>
    public static void OpenDevice(LogicalDeviceViewModel device)
        => SwitchTabToDevice(device);

    /// <inheritdoc cref="OpenDevice"/>
    public static void SwitchTabToDevice(LogicalDeviceViewModel device)
    {
        var instance = App.Services.GetService<ExplorerTabsViewModel>()?.EnsureFocusedPane();
        if (instance is null)
            return;

        NavigateTabToDevice(instance, device);
    }

    /// <summary>True while a tab is being pointed at a device - the tree's own selection callbacks must not start another switch.</summary>
    internal static bool IsSwitchingTabDevice { get; private set; }

    /// <summary>Points <paramref name="instance"/> (the active tab) at <paramref name="device"/> and opens it there.</summary>
    public static void NavigateTabToDevice(ExplorerInstance instance, LogicalDeviceViewModel device)
    {
        if (IsSwitchingTabDevice)
            return;

        IsSwitchingTabDevice = true;

        try
        {
            instance.Device = device;
            instance.TracksAppWideCurrentDevice = false;
            instance.FileList.DirList?.Stop();

            OpenDeviceCore(instance, device);
        }
        finally
        {
            IsSwitchingTabDevice = false;
        }
    }

    /// <summary>
    /// Opens <paramref name="device"/> in a new tab, at <paramref name="location"/> (or its drive view). As in a browser,
    /// the tab opens in the background right after the active one, its device only once it's switched to. A tab dropped
    /// onto the strip at <paramref name="dropIndex"/> opens there instead, switched to.
    /// </summary>
    public static void OpenDeviceInNewTab(LogicalDeviceViewModel device, AdbLocation? location = null, int? dropIndex = null)
    {
        var tabs = App.Services.GetService<ExplorerTabsViewModel>();
        if (tabs is null)
            return;

        if (dropIndex is null)
        {
            tabs.AddDeviceTab(device, activate: false).DeferredLocation = location ?? new(Navigation.SpecialLocation.DriveView);
            return;
        }

        IsSwitchingTabDevice = true;

        try
        {
            var instance = tabs.AddDeviceTab(device, index: dropIndex);
            Data.RuntimeSettings.PendingLocationAfterDeviceOpen = location;

            OpenDeviceCore(instance, device);
        }
        finally
        {
            IsSwitchingTabDevice = false;
        }
    }

    /// <summary>Opens the device of a tab opened in the background, now that it's shown, where it was opened to.</summary>
    public static void OpenDeferredTab(ExplorerInstance instance)
    {
        // A device gone meanwhile leaves the tab as it is, to open when switched to again once the device is back
        if (instance.DeferredLocation is not { } location || instance.Device is not { Status: DeviceStatus.Ok } device)
            return;

        instance.DeferredLocation = null;
        IsSwitchingTabDevice = true;

        try
        {
            Data.RuntimeSettings.PendingLocationAfterDeviceOpen = location;

            OpenDeviceCore(instance, device);
        }
        finally
        {
            IsSwitchingTabDevice = false;
        }
    }

    private static void OpenDeviceCore(ExplorerInstance? instance, LogicalDeviceViewModel device)
    {
        if (instance is null)
            return;

        Data.DeviceCts.Cancel();
        Data.DeviceCts.Dispose();
        Data.DeviceCts = new();
        ApkIconService.CancelPending();

        Devices.SetOpenDevice(device);
        Data.Files.Device = device;

        Data.CurrentPage.Value = typeof(ExplorerPage);
        Data.RequestExplorer(ExplorerRequest.InitLister);

        FileActionLogic.ClearExplorer();
        Data.FileActions.NotifyAppDriveThumbsLocked();

        InitDevice(instance);
    }
}

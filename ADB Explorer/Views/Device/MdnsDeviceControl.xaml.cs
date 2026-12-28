namespace ADB_Explorer.Views;

/// <summary>
/// Interaction logic for MdnsDeviceControl.xaml
/// </summary>
public partial class MdnsDeviceControl : UserControl
{
    public MdnsDeviceControl()
    {
        InitializeComponent();
    }

    private void RestartAdbButton_Click(object sender, RoutedEventArgs e)
    {
        Data.MdnsService.Restart();
    }

    private void TroubleButton_Click(object sender, RoutedEventArgs e)
        => Data.MdnsService.ShowTips = !Data.MdnsService.ShowTips;

    private async void CopyDiagnosticsButton_Click(object sender, RoutedEventArgs e)
    {
        var savedDevices = Data.DevicesObject.HistoryDeviceViewModels.Count();
        var report = await Task.Run(() => WifiDiagnostics.GetReport(Data.MdnsService, savedDevices));

        DialogService.ShowMessage(report, Strings.Resources.S_COPY_DIAGNOSTICS, DialogService.DialogIcon.Informational, censorContent: false, copyToClipboard: true);
    }

    private async void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        var hasSaved = Data.DevicesObject.HistoryDeviceViewModels.Any();
        var (result, forget) = await DialogService.ShowConfirmation(Strings.Resources.S_RESET_WIFI_INFO,
                                                                    Strings.Resources.S_RESET_WIFI,
                                                                    primaryText: Strings.Resources.S_RESET_WIFI_BUTTON,
                                                                    checkBoxText: hasSaved ? Strings.Resources.S_RESET_WIFI_FORGET : "",
                                                                    icon: DialogService.DialogIcon.Exclamation,
                                                                    censorContent: false);

        if (result is not Wpf.Ui.Controls.ContentDialogResult.Primary)
            return;

        if (forget)
            Data.DevicesObject.ClearHistoryDevices();

        await Data.MdnsService.Restart();
    }
}

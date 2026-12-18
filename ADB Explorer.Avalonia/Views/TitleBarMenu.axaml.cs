using ADB_Explorer.AvaloniaUI.ViewModels;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class TitleBarMenu : UserControl
{
    public TitleBarMenu()
    {
        InitializeComponent();
    }

    // The kill menu exists only while the server doesn't answer, as the Windows app's
    private void OnTransferClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control button && DataContext is MainViewModel { ServerUnresponsive: true })
            FlyoutBase.ShowAttachedFlyout(button);
    }
}

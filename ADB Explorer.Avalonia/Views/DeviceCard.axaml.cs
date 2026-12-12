using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>A device on the Devices page, as the Windows app's LogicalDeviceControl.</summary>
/// <remarks>
/// Menus are filled before they open: one filled in its Opening event keeps the size it had empty on X11.
/// </remarks>
public partial class DeviceCard : UserControl
{
    private readonly MenuFlyout _contextMenu = new() { Placement = PlacementMode.Pointer };

    private readonly MenuFlyout _actionMenu = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };

    public DeviceCard()
    {
        InitializeComponent();

        // The same menu as the device's navigation tree node (ContextMenu opens empty on X11)
        Card.ContextFlyout = _contextMenu;
        Card.AddHandler(PointerPressedEvent, OnCardPointerPressed, RoutingStrategies.Tunnel);

        NameBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && NameBox.IsVisible)
                Dispatcher.UIThread.Post(() => { NameBox.Focus(); NameBox.SelectAll(); }, DispatcherPriority.Input);
        };
    }

    private LogicalDeviceViewModel? Device => DataContext as LogicalDeviceViewModel;

    /// <summary>Fills the context menu on the right press; it opens on the release.</summary>
    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(Card).Properties.IsRightButtonPressed
            || Device is not { } device
            || this.FindAncestorOfType<Window>()?.DataContext is not MainViewModel viewModel)
        {
            return;
        }

        FileContextMenu.FillDevice(_contextMenu, device, () => viewModel.OpenDevice(device));
    }

    private void OnNameBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (Device is not { } device)
            return;

        if (e.Key is Key.Enter)
        {
            device.EditNameCommand.Execute();
            e.Handled = true;
        }
        else if (e.Key is Key.Escape)
        {
            // Leaves the name as it was
            device.EditedName = device.Name;
            device.EditNameCommand.Execute();
            e.Handled = true;
        }
    }

    /// <summary>Root status (with recovery mode), then enable / disable, as the Windows app's root menu.</summary>
    private void OnRootClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control button || Device is not { } device)
            return;

        _actionMenu.Items.Clear();

        var status = string.Format(Strings.Resources.S_ROOT_STATUS_TITLE, device.RootString);
        if (device.Type is DeviceType.Recovery)
            status += $" - {Strings.Resources.S_RECOVERY_MODE}";

        _actionMenu.Items.Add(Title(status));

        if (device.Root is not RootStatus.Forbidden && device.Type is not DeviceType.Recovery)
        {
            _actionMenu.Items.Add(new Separator());
            _actionMenu.Items.Add(new MenuItem
            {
                Header = device.Root is RootStatus.Enabled ? Strings.Resources.S_BUTTON_DISABLE : Strings.Resources.S_BUTTON_ENABLE,
                Command = device.ToggleRootCommand.Command,
            });
        }

        _actionMenu.ShowAt(button);
    }

    private void OnRebootClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control button || Device is not { } device)
            return;

        _actionMenu.Items.Clear();
        _actionMenu.Items.Add(Title(Strings.Resources.S_DEVICE_REBOOT_TITLE));
        _actionMenu.Items.Add(new Separator());

        foreach (var command in device.RebootCommands)
            _actionMenu.Items.Add(new MenuItem { Header = command.Description, Command = command.Command });

        _actionMenu.ShowAt(button);
    }

    private static MenuItem Title(string text) => new() { Header = text, IsEnabled = false, FontWeight = Avalonia.Media.FontWeight.Bold };
}

using Avalonia.Input;
using Avalonia.Interactivity;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The mouse's back and forward buttons navigate the focused pane, as in the Windows app.</summary>
public partial class MainWindow
{
    private void InitializeMouseButtons()
        => AddHandler(PointerPressedEvent, OnWindowXButtonPressed, RoutingStrategies.Tunnel, handledEventsToo: true);

    private void OnWindowXButtonPressed(object? sender, PointerPressedEventArgs e)
    {
        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (kind is not (PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton2Pressed) || ViewModel is not { } viewModel)
            return;

        e.Handled = true;

        var command = kind is PointerUpdateKind.XButton1Pressed ? viewModel.Pane.GoBackCommand : viewModel.Pane.GoForwardCommand;
        if (!command.CanExecute(null))
            return;

        command.Execute(null);
        Controls.ActionAnimation.NotifyRan(command);
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>Presses anywhere in the window, as in the Windows app: the back and forward buttons navigate, others end a path edit.</summary>
public partial class MainWindow
{
    private void InitializeMouseButtons()
    {
        AddHandler(PointerPressedEvent, OnWindowPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, OnWindowXButtonPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnUnfocusedKeyDown, RoutingStrategies.Bubble);
        AddHandler(TextInputEvent, OnUnfocusedTextInput, RoutingStrategies.Bubble);
    }

    /// <summary>A press outside the path or search box takes focus from it, also where nothing else takes focus.</summary>
    private void OnWindowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is { } viewModel)
            viewModel.IsShiftHeld = e.KeyModifiers is KeyModifiers.Shift;

        // The boxes' own menus are other top levels, whose events come through here too
        if (e.Source is not Visual pressed || !ReferenceEquals(TopLevel.GetTopLevel(pressed), this))
            return;

        NavBox.EndEditOnPressOutside(pressed);

        if (SearchBox.IsKeyboardFocusWithin && !IsWithin(SearchBox, pressed))
            FocusedPaneView.FocusFileList();
    }

    internal static bool IsWithin(Visual box, Visual pressed) => ReferenceEquals(box, pressed) || box.IsVisualAncestorOf(pressed);

    /// <summary>The list's keys work while nothing else uses them, wherever focus is but in a text box, dialog or the side bar.</summary>
    private void OnUnfocusedKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.Handled && IsListKeyTarget())
            e.Handled = FocusedPaneView.HandleUnfocusedKey(e.Key, e.KeyModifiers);
    }

    private void OnUnfocusedTextInput(object? sender, TextInputEventArgs e)
    {
        if (!e.Handled && IsListKeyTarget())
            e.Handled = FocusedPaneView.SelectByText(e.Text);
    }

    private bool IsListKeyTarget()
    {
        if (ViewModel is not { IsExplorerPage: true } || IsKeyboardInTextOrDialog())
            return false;

        // An open menu has its own window, and Terminal and the like their own keys
        if (FocusManager?.GetFocusedElement() is not Visual focused)
            return true;

        return ReferenceEquals(TopLevel.GetTopLevel(focused), this) && !IsWithin(Sidebar, focused) && !IsWithin(DetailsPaneHost, focused);
    }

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

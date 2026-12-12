using ADB_Explorer.ViewModels.Pages;
using Avalonia.Controls;
using Avalonia.Input;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class TerminalView : UserControl
{
    public TerminalView() => InitializeComponent();

    private TerminalViewModelBase? ViewModel => DataContext as TerminalViewModelBase;

    /// <summary>Enter runs the command, off the UI thread, as adb may take a while.</summary>
    private async void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not Key.Enter || ViewModel is not { } viewModel)
            return;

        e.Handled = true;
        var input = Input.Text ?? "";

        if (await Task.Run(() => viewModel.Execute(input)) is not { } result)
            return;

        StdOut.Text = result.StdOut;
        StdErr.Text = result.StdErr;
    }
}

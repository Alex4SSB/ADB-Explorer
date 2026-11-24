using ADB_Explorer.AvaloniaUI.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void OnFileListDoubleTapped(object? sender, TappedEventArgs e) => _ = ViewModel?.OpenAsync(ViewModel.SelectedItem);

    private void OnFileListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        if (e.Key == Key.Enter)
        {
            _ = viewModel.OpenAsync(viewModel.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Back && viewModel.GoUpCommand.CanExecute(null))
        {
            viewModel.GoUpCommand.Execute(null);
            e.Handled = true;
        }
    }
}

using ADB_Explorer.AvaloniaUI.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using System.Windows.Input;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class MainWindow
{
    private MainViewModel? _keysViewModel;

    private void InitializeKeyGuard() => DataContextChanged += (_, _) =>
    {
        if (_keysViewModel is not null)
            _keysViewModel.PaneChanged -= OnPaneChangedForKeys;

        _keysViewModel = ViewModel;

        if (_keysViewModel is not null)
            _keysViewModel.PaneChanged += OnPaneChangedForKeys;

        BindWindowKeys();
    };

    /// <summary>The shortcuts act on the focused pane.</summary>
    private void OnPaneChangedForKeys(ExplorerPaneViewModel? old, ExplorerPaneViewModel current) => BindWindowKeys();

    /// <summary>
    /// The window's and the list's shortcuts, which stay out of text boxes and open dialogs, as in the Windows app:
    /// Alt+Up or Delete while renaming, searching or answering a dialog must not navigate or delete.
    /// </summary>
    private void BindWindowKeys()
    {
        if (ViewModel is not { } viewModel)
        {
            KeyBindings.Clear();
            return;
        }

        Bind(this,
        [
            ("Alt+Left", viewModel.Pane.GoBackCommand),
            ("Alt+Right", viewModel.Pane.GoForwardCommand),
            ("Alt+Up", viewModel.Pane.GoUpCommand),
            ("Back", viewModel.Pane.GoBackCommand),
            ("F6", new CommunityToolkit.Mvvm.Input.RelayCommand(() => NavBox.FocusPath())),
            ("Alt+F6", new CommunityToolkit.Mvvm.Input.RelayCommand(NavBox.CopyPath)),
            ("F5", viewModel.Pane.RefreshCommand),
            ("Ctrl+Shift+N", viewModel.Pane.NewFolderCommand),
            ("Alt+C", viewModel.Pane.PullCommand),
            ("Alt+V", viewModel.Pane.PushFilesCommand),
            ("Ctrl+T", viewModel.NewTabCommand),
            ("Ctrl+W", viewModel.CloseTabCommand),
            ("Ctrl+Tab", viewModel.NextTabCommand),
            ("Ctrl+Shift+Tab", viewModel.PreviousTabCommand),
        ]);

    }

    private void Bind(InputElement target, (string Gesture, ICommand Command)[] keys)
    {
        target.KeyBindings.Clear();

        foreach (var (gesture, command) in keys)
        {
            target.KeyBindings.Add(new KeyBinding { Gesture = KeyGesture.Parse(gesture), Command = new WindowKeyCommand(command) });
        }
    }

    internal bool IsKeyboardInTextOrDialog()
    {
        if (this.GetVisualDescendants().OfType<FAContentDialog>().Any(d => d.IsEffectivelyVisible))
            return true;

        var focused = FocusManager?.GetFocusedElement() as Visual;

        return focused is TextBox || focused?.FindAncestorOfType<TextBox>() is not null;
    }

    /// <summary>A shortcut's command, unavailable while typing or in a dialog; the key then stays with the text box.</summary>
    internal sealed class WindowKeyCommand(ICommand inner) : ICommand
    {
        private static MainWindow? Window
            => (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow;

        public event EventHandler? CanExecuteChanged
        {
            add => inner.CanExecuteChanged += value;
            remove => inner.CanExecuteChanged -= value;
        }

        public bool CanExecute(object? parameter) => Window?.IsKeyboardInTextOrDialog() != true && inner.CanExecute(parameter);

        public void Execute(object? parameter)
        {
            if (!CanExecute(parameter))
                return;

            inner.Execute(parameter);
            Controls.ActionAnimation.NotifyRan(inner);
        }
    }
}

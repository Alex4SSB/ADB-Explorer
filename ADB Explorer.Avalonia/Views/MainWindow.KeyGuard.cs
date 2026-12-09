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
    private void InitializeKeyGuard() => DataContextChanged += (_, _) => BindWindowKeys();

    /// <summary>
    /// The window's and the list's shortcuts, which stay out of text boxes and open dialogs, as in the Windows app:
    /// Alt+Up or Delete while renaming, searching or answering a dialog must not navigate or delete.
    /// </summary>
    private void BindWindowKeys()
    {
        if (ViewModel is not { } viewModel)
        {
            KeyBindings.Clear();
            FileList.KeyBindings.Clear();
            return;
        }

        Bind(this,
        [
            ("Alt+Left", viewModel.GoBackCommand),
            ("Alt+Right", viewModel.GoForwardCommand),
            ("Alt+Up", viewModel.GoUpCommand),
            ("F5", viewModel.RefreshCommand),
            ("Ctrl+Shift+N", viewModel.NewFolderCommand),
            ("Alt+C", viewModel.PullCommand),
            ("Alt+V", viewModel.PushFilesCommand),
        ]);

        Bind(FileList,
        [
            ("Delete", viewModel.DeleteCommand),
            ("Ctrl+C", viewModel.CopyCommand),
            ("Ctrl+X", viewModel.CutCommand),
            ("Ctrl+V", viewModel.PasteCommand),
            ("Ctrl+Shift+C", viewModel.CopyItemPathCommand),
        ]);
    }

    private void Bind(InputElement target, (string Gesture, ICommand Command)[] keys)
    {
        target.KeyBindings.Clear();

        foreach (var (gesture, command) in keys)
        {
            target.KeyBindings.Add(new KeyBinding { Gesture = KeyGesture.Parse(gesture), Command = new WindowKeyCommand(this, command) });
        }
    }

    private bool IsKeyboardInTextOrDialog()
    {
        if (this.GetVisualDescendants().OfType<FAContentDialog>().Any(d => d.IsEffectivelyVisible))
            return true;

        var focused = FocusManager?.GetFocusedElement() as Visual;

        return focused is TextBox || focused?.FindAncestorOfType<TextBox>() is not null;
    }

    /// <summary>A shortcut's command, unavailable while typing or in a dialog; the key then stays with the text box.</summary>
    private sealed class WindowKeyCommand(MainWindow window, ICommand inner) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add => inner.CanExecuteChanged += value;
            remove => inner.CanExecuteChanged -= value;
        }

        public bool CanExecute(object? parameter) => !window.IsKeyboardInTextOrDialog() && inner.CanExecute(parameter);

        public void Execute(object? parameter)
        {
            if (CanExecute(parameter))
                inner.Execute(parameter);
        }
    }
}

using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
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

        var pane = viewModel.Pane;

        // These act on the drive view's selected drive too
        ICommand OnDrive(ICommand command) => new DriveKeyCommand(viewModel, pane, command);

        Bind(this,
        [
            ("Alt+Left", viewModel.Pane.GoBackCommand),
            ("Alt+Right", viewModel.Pane.GoForwardCommand),
            ("Alt+Up", viewModel.Pane.GoUpCommand),
            ("Back", viewModel.Pane.GoBackCommand),
            ("F6", new CommunityToolkit.Mvvm.Input.RelayCommand(() => NavBox.FocusPath())),
            ("Alt+F6", new CommunityToolkit.Mvvm.Input.RelayCommand(NavBox.CopyPath)),
            ("F5", viewModel.Pane.RefreshCommand),
            ("Ctrl+R", viewModel.Pane.RefreshCommand),
            ("Ctrl+Shift+N", viewModel.Pane.NewFolderCommand),
            ("Alt+C", OnDrive(pane.PullCommand)),
            ("Alt+V", OnDrive(pane.PushFilesCommand)),
            ("Alt+I", viewModel.Pane.PushPackagesCommand),
            ("Ctrl+C", OnDrive(pane.CopyCommand)),
            ("Ctrl+X", OnDrive(pane.CutCommand)),
            ("Ctrl+V", OnDrive(pane.PasteByKeyboardCommand)),
            ("Ctrl+Shift+C", OnDrive(pane.CopyItemPathCommand)),
            ("Ctrl+Shift+L", OnDrive(pane.CopyLinkCommand)),
            ("Ctrl+L", OnDrive(pane.PasteLinkCommand)),
            ("Shift+Enter", pane.FollowLinkCommand),
            ("Shift+F10", pane.InstallPackagesCommand),
            ("Shift+F11", pane.UninstallPackagesCommand),
            ("Ctrl+O", pane.SearchApkOnWebCommand),
            ("Ctrl+T", viewModel.NewTabCommand),
            ("Ctrl+W", viewModel.CloseTabCommand),
            ("Ctrl+Tab", viewModel.NextTabCommand),
            ("Ctrl+Shift+Tab", viewModel.PreviousTabCommand),
        ]);
    }

    /// <summary>
    /// A shortcut that acts on the drive view's selected drive, by the rules of its menu, as the Windows app's do;
    /// elsewhere it's the pane's own command.
    /// </summary>
    private sealed class DriveKeyCommand(MainViewModel viewModel, ExplorerPaneViewModel pane, ICommand inner) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add => inner.CanExecuteChanged += value;
            remove => inner.CanExecuteChanged -= value;
        }

        /// <summary>The selected drive's tree node; the recycle bin's card has its own delete.</summary>
        private NavigationTreeNode? DriveNode
        {
            get
            {
                if (!pane.IsDrivesView || pane.SelectedDrive is not { Type: not AbstractDrive.DriveType.Trash } drive)
                    return null;

                return viewModel.Tree.FindDriveNode(drive);
            }
        }

        public bool CanExecute(object? parameter) => DriveNode is not null || inner.CanExecute(parameter);

        public void Execute(object? parameter)
        {
            if (DriveNode is not { } node || !pane.BeginActionScope(node, forbidNew: true))
            {
                inner.Execute(parameter);
                return;
            }

            if (inner.CanExecute(parameter))
                inner.Execute(parameter);

            // The command has read the scope by then, as with the tree's menu
            Dispatcher.UIThread.Post(pane.EndActionScope, DispatcherPriority.Background);
        }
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

#if DEBUG
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.AvaloniaUI.Views;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using System.IO.Pipes;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// Debug builds only: a named pipe (<c>adbx-debug-&lt;pid&gt;</c>, a Unix socket on Linux) through which tests drive the app,
/// as the Windows app's DebugControl. One command per line; each gets one reply line, <c>ok</c> or <c>error: ...</c>.
/// Keys come from real input (xdotool on the test's display), not from here.
/// </summary>
public static class DebugControl
{
    private static MainWindow _window = null!;
    private static MainViewModel _viewModel = null!;
    private static string _lastKey = "none";

    public static void Start(MainWindow window, MainViewModel viewModel)
    {
        _window = window;
        _viewModel = viewModel;
        window.AddHandler(InputElement.KeyDownEvent, (_, e) => _lastKey = $"{e.KeyModifiers}+{e.Key} on {e.Source?.GetType().Name}",
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        _ = Task.Run(ServeAsync);
    }

    private static async Task ServeAsync()
    {
        var name = $"adbx-debug-{Environment.ProcessId}";

        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync();

                using var reader = new StreamReader(pipe);
                using var writer = new StreamWriter(pipe) { AutoFlush = true };

                while (await reader.ReadLineAsync() is { } line)
                {
                    await writer.WriteLineAsync(await RunAsync(line));
                }
            }
            catch (IOException)
            {
                // The client went away mid-reply
            }
        }
    }

    private static async Task<string> RunAsync(string line)
    {
        var split = line.IndexOf(' ');
        var command = split < 0 ? line : line[..split];
        var arg = split < 0 ? "" : line[(split + 1)..];

        try
        {
            var result = await Dispatcher.UIThread.InvokeAsync(() => command switch
            {
                // Opens a device by its shown name or ID, as its navigation tree node does
                "device" => Task.FromResult(OpenDevice(arg)),
                // Navigates, as the path box does
                "path" => Task.FromResult(Navigate(arg)),
                // The page, device, location and listed and selected item counts
                "state" => Task.FromResult(State()),
                // back, forward or up, as the navigation buttons
                "nav" => Task.FromResult(Step(arg)),
                // Selects listed items by name, separated by |, as clicking them would
                "select" => Task.FromResult(Select(arg)),
                // The names of the file action flags that are on
                "actions" => Task.FromResult(EnabledActions()),
                // Searches all subfolders of the current folder, as typing in the search box
                "search" => Task.FromResult(Search(arg)),
                // Pulls the selection into a local folder, as Pull after picking that folder
                "pull" => PullAsync(arg),
                // Each device as name=its connection types
                "devices" => Task.FromResult(DescribeDevices()),
                // Gives keyboard focus to list, search or path
                "focus" => Task.FromResult(Focus(arg)),
                // Where keyboard focus is: dialog, rename, search, path, list, or the focused element's type
                "focused" => Task.FromResult(DescribeFocus()),
                // The open content dialog's title, or none
                "dialog" => Task.FromResult(DescribeDialog()),
                // The breadcrumb texts as drawn, separated by |
                "crumbs" => Task.FromResult(DescribeCrumbs()),
                // The last key the window saw, with its modifiers and the element it went to
                "lastkey" => Task.FromResult(_lastKey),
                // Renders the main window to a PNG
                "shot" => Task.FromResult(Shot(arg)),
                _ => Task.FromResult($"error: unknown command {command}"),
            });

            // One line per reply, whatever a name or message holds
            return result.ReplaceLineEndings(" ");
        }
        catch (Exception e)
        {
            return $"error: {e.Message}".ReplaceLineEndings(" ");
        }
    }

    private static string OpenDevice(string name)
    {
        var device = CoreData.Devices?.LogicalDeviceViewModels?.FirstOrDefault(d => d.Name == name || d.ID == name);
        if (device is null)
            return $"error: no device named {name}";

        _viewModel.OpenDevice(device);

        return "ok";
    }

    private static string Navigate(string path)
    {
        _viewModel.NavigateToPath(path);

        return "ok";
    }

    private static string State()
    {
        var vm = _viewModel;

        return $"page={vm.ActivePage} device={vm.SelectedDevice?.Name} location=:{vm.CurrentPath} drivesView={vm.IsDrivesView} "
            + $"search={vm.IsSearchMode} listing={vm.IsBusy} selected={vm.SelectedItems.Count} items={vm.Items.Count} "
            + $"renaming={vm.Items.Any(i => i.Rename.IsActive)} status={vm.Status.Replace(' ', '_')} "
            + $"first={vm.Items.FirstOrDefault()?.FullPath}";
    }

    private static string Step(string direction)
    {
        var command = direction switch
        {
            "back" => _viewModel.GoBackCommand,
            "forward" => _viewModel.GoForwardCommand,
            "up" => _viewModel.GoUpCommand,
            _ => null,
        };

        if (command is null)
            return $"error: no step {direction}";

        if (!command.CanExecute(null))
            return $"error: {direction} isn't available";

        command.Execute(null);

        return "ok";
    }

    private static string Select(string names)
    {
        var wanted = names.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var missing = wanted.Except(_viewModel.Items.Select(i => i.Name)).ToList();
        if (missing.Count > 0)
            return $"error: not listed: {string.Join('|', missing)}";

        var list = FileList();
        list.SelectedItems?.Clear();

        foreach (var item in _viewModel.Items.Where(i => wanted.Contains(i.Name)))
        {
            list.SelectedItems?.Add(item);
        }

        return "ok";
    }

    private static string EnabledActions()
        => string.Join(' ', typeof(FileActionsEnableBase).GetProperties()
            .Where(p => p.PropertyType == typeof(bool) && p.GetValue(_viewModel.Actions) is true)
            .Select(p => p.Name)
            .Order());

    private static string Search(string text)
    {
        _viewModel.IsSearchAllSubfolders = true;
        _viewModel.SearchText = text;

        return "ok";
    }

    private static async Task<string> PullAsync(string folder)
    {
        if (!Directory.Exists(folder))
            return $"error: no folder {folder}";

        if (_viewModel.Prompts is not { } prompts)
            return "error: no prompts";

        if (!_viewModel.PullCommand.CanExecute(null))
            return "error: pull isn't available";

        _viewModel.Prompts = new FixedFolderPrompts(prompts, folder);

        try
        {
            await _viewModel.PullCommand.ExecuteAsync(null);
        }
        finally
        {
            _viewModel.Prompts = prompts;
        }

        return "ok";
    }

    private static string DescribeDevices()
        => string.Join(';', CoreData.Devices?.LogicalDeviceViewModels?
            .Select(d => $"{d.Name}={string.Join(',', d.Connections.Select(c => $"{c.Type}:{c.Status}").Order())}") ?? []);

    private static string Focus(string target)
    {
        Control? control = target switch
        {
            "list" => ListFocusTarget(),
            "search" => Named("SearchBox"),
            "path" => PathFocusTarget(),
            _ => null,
        };

        if (control is null)
            return $"error: no focus target {target}";

        _window.Activate();
        control.Focus(NavigationMethod.Pointer);

        return control.IsKeyboardFocusWithin
            ? "ok"
            : $"error: {target} didn't take focus ({FocusedElement()?.GetType().Name}; visible={control.IsEffectivelyVisible} active={_window.IsActive})";
    }

    // A click on the selected row puts focus there, where the list's own keys are handled
    private static Control ListFocusTarget()
    {
        var list = FileList();

        var item = list.SelectedItem ?? list.Items.Cast<object>().FirstOrDefault();

        return item is not null && list.ContainerFromItem(item) is { } row ? row : list;
    }

    // As a click on the breadcrumbs does: the path box replaces them and takes focus
    private static Control? PathFocusTarget()
    {
        if (Named("PathBox") is not TextBox box || Named("CrumbRow") is not { } crumbs)
            return null;

        box.Text = _viewModel.CurrentPath;
        box.IsVisible = true;
        crumbs.IsVisible = false;

        return box;
    }

    private static string DescribeFocus()
    {
        if (FocusedElement() is not Visual focused)
            return "none";

        bool Within(Visual? owner) => owner is not null && (ReferenceEquals(owner, focused) || focused.GetVisualAncestors().Contains(owner));

        if (OpenDialog() is { } dialog && Within(dialog))
            return "dialog";

        if (focused is TextBox && Within(FileList()))
            return "rename";

        if (Within(Named("SearchBox")))
            return "search";

        if (Within(Named("PathBox")) || Within(Named("CrumbRow")))
            return "path";

        return Within(FileList()) ? "list" : focused.GetType().Name;
    }

    private static string DescribeDialog()
        => OpenDialog() is { } dialog ? $"{dialog.Title}" : "none";

    private static string DescribeCrumbs()
    {
        if (Named("CrumbPanel") is not { } panel)
            return "error: no crumbs";

        return string.Join('|', panel.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text));
    }

    private static string Shot(string file)
    {
        var scale = _window.RenderScaling;
        var size = new PixelSize((int)(_window.Bounds.Width * scale), (int)(_window.Bounds.Height * scale));

        using var bitmap = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
        bitmap.Render(_window);
        bitmap.Save(file);

        return "ok";
    }

    private static ListBox FileList() => (ListBox)Named("FileList")!;

    private static Control? Named(string name)
        => _window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);

    private static IInputElement? FocusedElement() => TopLevel.GetTopLevel(_window)?.FocusManager?.GetFocusedElement();

    private static FAContentDialog? OpenDialog()
        => _window.GetVisualDescendants().OfType<FAContentDialog>().FirstOrDefault(d => d.IsEffectivelyVisible);

    /// <summary>The window's prompts, except that a folder picker answers with <paramref name="folder"/> at once.</summary>
    private sealed class FixedFolderPrompts(IUserPrompts inner, string folder) : IUserPrompts
    {
        public Task<string?> AskTextAsync(string title, string initialText, string confirmText) => inner.AskTextAsync(title, initialText, confirmText);

        public Task<bool> ConfirmAsync(string title, string message, string confirmText) => inner.ConfirmAsync(title, message, confirmText);

        public Task ShowMessageAsync(string title, string message) => inner.ShowMessageAsync(title, message);

        public Task<string?> PickPathAsync(string title, bool file) => Task.FromResult<string?>(folder);

        public Task<IReadOnlyList<string>> PickPathsAsync(string title, bool files) => inner.PickPathsAsync(title, files);

        public Task CopyTextAsync(string text) => inner.CopyTextAsync(text);

        public void ChangeSelection(SelectionChange change) => inner.ChangeSelection(change);

        public void SelectOnly(FileItem item) => inner.SelectOnly(item);
    }
}
#endif

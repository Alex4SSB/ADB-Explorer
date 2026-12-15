using ADB_Explorer.Helpers;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using FluentAvalonia.UI.Controls;

namespace ADB_Explorer.AvaloniaUI.Views;

public partial class MainWindow : Window, IUserPrompts
{
    public MainWindow()
    {
        InitializeComponent();
        InitializeSidebar();
        InitializeHeaderBar();
        InitializeTreeMenu();
        InitializeDrags();
        InitializeDragDrop();
        InitializeSearch();
        InitializeMouseButtons();
        InitializeKeyGuard();
        InitializeDetailsPane();
        InitializeSplit();
        InitializeMotion();

        Activated += (_, _) => _ = ReadSystemClipboardAsync();

        // Copies in other apps update Paste right away, not only when the window is activated
        X11ClipboardWatcher.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = ReadSystemClipboardAsync());
        X11ClipboardWatcher.Start();

        if (OperatingSystem.IsLinux())
            Opened += (_, _) => SetIconSizes();

        ExecutableIcon.Apply();

        Opened += (_, _) => _ = CheckForUpdatesAsync();
    }

    private static readonly HttpClient ReleasesClient = CreateReleasesClient();

    private static HttpClient CreateReleasesClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ADB-Explorer");
        return client;
    }

    /// <summary>Offers the release page of a newer version, as the Windows app does; packages are updated by their package manager.</summary>
    private async Task CheckForUpdatesAsync()
    {
        if (AppInstall.IsPackaged || CoreData.Settings.CheckForUpdates is AppSettingsBase.UpdatesMode.Off)
            return;

        var release = await AppReleases.LatestAsync(ReleasesClient, AppReleases.Platform.Linux);
        if (release is not { } latest || typeof(App).Assembly.GetName().Version is not { } current || latest.Version <= current)
            return;

        if (!await ConfirmAsync(Strings.Resources.S_NEW_VERSION_TITLE, string.Format(Strings.Resources.S_NEW_VERSION, "ADB Explorer", latest.Version), Strings.Resources.S_GO_TO_VERSION_PAGE))
            return;

        // The default browser, through xdg-open on Linux
        var url = $"https://github.com/Alex4SSB/ADB-Explorer/releases/tag/v{latest.Version}";
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>Every size of the app icon on the X11 window, for the taskbar to pick from, instead of Avalonia's one bitmap.</summary>
    private void SetIconSizes()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://adb-explorer/Assets/app_icon.ico"));
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);

        var (frames, _) = Platform.Linux.IcoFrames.Read(bytes.ToArray());
        X11FrameExtents.SetIcon(TryGetPlatformHandle()?.Handle ?? 0, Platform.Linux.IcoFrames.NetWmIcon(frames));
    }

    /// <summary>Files copied in another app while this window was in the background become what Paste pushes.</summary>
    private async Task ReadSystemClipboardAsync()
    {
        if (Clipboard is not { } clipboard || ViewModel is not { } viewModel)
            return;

        try
        {
            var files = await clipboard.TryGetFilesAsync();
            List<string> paths = [.. (files ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()];
            viewModel.OnSystemClipboardRead(paths);
        }
        catch
        {
            // Another app's clipboard data that can't be read is no files
        }
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void OnTreeChevronClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NavigationTreeNode node })
            node.IsExpanded = !node.IsExpanded;

        e.Handled = true;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        AttachSidebar(ViewModel);

        if (ViewModel is { } viewModel)
            viewModel.Prompts = this;
    }

    public async Task<string?> AskTextAsync(string title, string initialText, string confirmText)
    {
        var box = new TextBox { Text = initialText, MinWidth = 320 };
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = box,
            PrimaryButtonText = confirmText,
            CloseButtonText = Strings.Resources.S_CANCEL,
            DefaultButton = FAContentDialogButton.Primary,
        };

        // Select the name without a file's extension, as file managers do
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            var dot = initialText.LastIndexOf('.');
            box.SelectionStart = 0;
            box.SelectionEnd = dot > 0 ? dot : initialText.Length;
        };

        var result = await dialog.ShowAsync(this);
        if (result is not FAContentDialogResult.Primary)
            return null;

        return box.Text;
    }

    public async Task CopyTextAsync(string text)
    {
        if (Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    public async Task<bool> CopyImageAsync(Stream image)
    {
        if (Clipboard is not { } clipboard)
            return false;

        Avalonia.Media.Imaging.Bitmap bitmap;
        try
        {
            bitmap = new(image);
        }
        catch
        {
            return false;
        }

        await clipboard.SetBitmapAsync(bitmap);
        return true;
    }

    public void ChangeSelection(SelectionChange change) => FocusedPaneView.ChangeSelection(change);

    public void SelectOnly(FileItem item) => FocusedPaneView.SelectOnly(item);

    public async Task<string?> PickPathAsync(string title, bool file)
    {
        if (file)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = title, AllowMultiple = false });

            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = title, AllowMultiple = false });

        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<IReadOnlyList<string>> PickPathsAsync(string title, bool files)
    {
        IEnumerable<Avalonia.Platform.Storage.IStorageItem> picked;
        if (files)
            picked = await StorageProvider.OpenFilePickerAsync(new() { Title = title, AllowMultiple = true });
        else
            picked = await StorageProvider.OpenFolderPickerAsync(new() { Title = title, AllowMultiple = true });

        return [.. picked.Select(item => item.TryGetLocalPath()).OfType<string>()];
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 400 },
            PrimaryButtonText = confirmText,
            CloseButtonText = Strings.Resources.S_CANCEL,
            DefaultButton = FAContentDialogButton.Close,
        };

        return await dialog.ShowAsync(this) is FAContentDialogResult.Primary;
    }

    public async Task<PromptChoice> ChooseAsync(string title, string message, string primaryText, string? secondaryText)
    {
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 400 },
            PrimaryButtonText = primaryText,
            SecondaryButtonText = secondaryText ?? "",
            CloseButtonText = Strings.Resources.S_CANCEL,
            DefaultButton = FAContentDialogButton.Close,
        };

        return await dialog.ShowAsync(this) switch
        {
            FAContentDialogResult.Primary => PromptChoice.Primary,
            FAContentDialogResult.Secondary => PromptChoice.Secondary,
            _ => PromptChoice.Cancel,
        };
    }

    public async Task<IReadOnlySet<string>?> ResolveConflictsAsync(string sourcePath, string destinationPath, IReadOnlyList<ConflictComparisonInfo> conflicts)
    {
        var folderName = destinationPath.TrimEnd('/', '\\').Split('/', '\\').LastOrDefault(s => s.Length > 0) ?? destinationPath;
        var options = new ConflictResolutionView(Strings.Plurals.ConflictingItemsIn(conflicts.Count, folderName), conflicts.Count);
        var dialog = new FAContentDialog
        {
            Title = Strings.Plurals.ReplaceOrSkipFiles(conflicts.Count),
            Content = options,
            CloseButtonText = Strings.Resources.S_CANCEL,
            DefaultButton = FAContentDialogButton.Close,
        };

        options.Host = dialog;
        if (await dialog.ShowAsync(this) is not FAContentDialogResult.Primary)
            return null;

        if (options.Choice is ConflictResolutionView.Resolution.Replace)
            return conflicts.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);

        if (options.Choice is ConflictResolutionView.Resolution.Skip)
            return new HashSet<string>(StringComparer.Ordinal);

        var perFile = new ConflictPerFileView(conflicts, sourcePath, destinationPath);
        var perFileDialog = new FAContentDialog
        {
            Title = Strings.Plurals.ResolveConflicts(conflicts.Count),
            Content = perFile,
            PrimaryButtonText = Strings.Resources.S_CONFIRM,
            CloseButtonText = Strings.Resources.S_CANCEL,
            DefaultButton = FAContentDialogButton.Primary,
        };

        // Wider than a plain dialog, for the two columns of cards
        perFileDialog.Resources["ContentDialogMaxWidth"] = 680d;

        if (await perFileDialog.ShowAsync(this) is not FAContentDialogResult.Primary)
            return null;

        return perFile.NamesToReplace();
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 400 },
            CloseButtonText = Strings.Resources.S_BUTTON_OK,
            DefaultButton = FAContentDialogButton.Close,
        };

        await dialog.ShowAsync(this);
    }

    // Filled before it opens: a menu with no items yet doesn't open at all
    private void OnHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control button || ViewModel is not { } viewModel)
            return;

        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var (name, location) in viewModel.Pane.HistoryEntries())
        {
            var item = new MenuItem { Header = name, Icon = viewModel.Pane.IconOf(location) };
            item.Click += (_, _) => viewModel.Pane.OpenHistoryEntry(location);
            flyout.Items.Add(item);
        }

        if (flyout.Items.Count > 0)
            flyout.ShowAt(button);
    }
}

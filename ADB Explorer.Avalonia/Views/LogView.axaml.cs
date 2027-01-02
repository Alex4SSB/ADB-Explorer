using System.Collections.Specialized;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Services;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The command log, as the Windows app's Log page.</summary>
public partial class LogView : UserControl
{
    private readonly Queue<string> _shown = new();

    /// <summary>How many of the log's entries were already shown, or skipped as too old.</summary>
    private int _readCount;

    private volatile bool _rebuild;

    private int _updatePosted;

    public LogView()
    {
        InitializeComponent();

        CoreData.CommandLog.CollectionChanged += (_, e) => RequestUpdate(e.Action is not NotifyCollectionChangedAction.Add);
        CoreData.IsLogPaused.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(UpdateControls);
        CoreData.LogFile.Changed += () =>
        {
            Dispatcher.UIThread.Post(UpdateControls);
            RequestUpdate(true);
        };
        CoreData.LogFile.Failed += e => Dispatcher.UIThread.Post(() => ShowFileError(e));
        CoreData.Settings.PropertyChanged += (_, e) =>
        {
            // Turning the log off drops what it held
            if (e.PropertyName is not nameof(CoreData.Settings.EnableLog) || CoreData.Settings.EnableLog)
                return;

            CoreData.LogFile.Stop();
            CoreData.CommandLog.Clear();
        };

        // Shown again, the page catches up on what came while it was hidden
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                RequestUpdate(true);
        };

        // Another size fits another number of entries
        LogText.SizeChanged += (_, _) =>
        {
            if (CoreData.LogFile.IsActive)
                RequestUpdate(true);
        };

        UpdateControls();
    }

    /// <summary>
    /// One update shows however many entries come before it runs, so a transfer logging every file doesn't redraw per file.
    /// Called from any thread.
    /// </summary>
    private void RequestUpdate(bool rebuild)
    {
        if (rebuild)
            _rebuild = true;

        if (Interlocked.Exchange(ref _updatePosted, 1) == 0)
            Dispatcher.UIThread.Post(ShowEntries, DispatcherPriority.Background);
    }

    private void ShowEntries()
    {
        Interlocked.Exchange(ref _updatePosted, 0);

        // Hidden, the page is built again when shown
        if (!IsVisible)
            return;

        // While the log goes to a file, only what fits without scrolling is shown
        var isFitted = CoreData.LogFile.IsActive;
        SetFitted(isFitted);

        // More than can fit, as a line is taller than its font
        var limit = isFitted ? Math.Max(1, (int)(LogText.Bounds.Height / LogText.FontSize)) : LogCollection.MaxShownEntries;

        if (_rebuild)
        {
            _rebuild = false;
            _readCount = 0;
            _shown.Clear();
        }

        foreach (var entry in CoreData.CommandLog.ReadNew(ref _readCount, limit))
            _shown.Enqueue(Log.Printable(entry.ToString()));

        while (_shown.Count > limit)
            _shown.Dequeue();

        ShowText();

        if (isFitted)
            RemoveOverflow();

        LogText.CaretIndex = LogText.Text?.Length ?? 0;
        UpdateControls();
    }

    /// <summary>Without scroll bars, long entries wrap so that all of them can be read.</summary>
    private void SetFitted(bool isFitted)
    {
        LogText.TextWrapping = isFitted ? TextWrapping.Wrap : TextWrapping.NoWrap;
        ScrollViewer.SetHorizontalScrollBarVisibility(LogText, isFitted ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(LogText, isFitted ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto);
    }

    private ScrollViewer? Scroller => LogText.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();

    /// <summary>Drops the oldest entries until the rest fit. The newest always stays.</summary>
    private void RemoveOverflow()
    {
        LogText.UpdateLayout();

        while (_shown.Count > 1 && Scroller is { } scroller && scroller.Extent.Height > scroller.Viewport.Height)
        {
            _shown.Dequeue();
            ShowText();
            LogText.UpdateLayout();
        }
    }

    private void ShowText() => LogText.Text = string.Join(Environment.NewLine, _shown);

    private void UpdateControls()
    {
        var paused = CoreData.IsLogPaused.Value;
        PauseIcon.Icon = paused ? AppIcon.Play : AppIcon.Pause;
        ToolTip.SetTip(PauseButton, paused ? Strings.Resources.S_LOG_UPDATES_PAUSE : Strings.Resources.S_LOG_UPDATES_ALT);
        ClearButton.IsEnabled = CoreData.CommandLog.Count > 0;

        var file = CoreData.LogFile.FilePath;
        FileButton.IsChecked = file is not null;
        ToolTip.SetTip(FileButton, file is null ? $"{Strings.Resources.S_LOG_TO_FILE}…" : string.Format(Strings.Resources.S_LOG_TO_FILE_ON, file));
    }

    private void OnPauseClick(object? sender, RoutedEventArgs e) => CoreData.IsLogPaused.Value ^= true;

    private async void OnFileClick(object? sender, RoutedEventArgs e)
    {
        // The click checked the button; it stays on only once a file is being written
        UpdateControls();

        if (CoreData.LogFile.IsActive)
        {
            CoreData.LogFile.Stop();
            return;
        }

        try
        {
            if (DataContext is MainViewModel { Prompts: { } prompts }
                && await prompts.PickSavePathAsync(Strings.Resources.S_LOG_TO_FILE, CommandLogFile.DefaultFileName) is { } path)
                CoreData.LogFile.Start(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ShowFileError(ex);
        }
    }

    private void ShowFileError(Exception e)
        => _ = (DataContext as MainViewModel)?.Prompts?.ShowMessageAsync(Strings.Resources.S_WRITE_FILE_ERROR_TITLE, e.Message);

    private void OnClearClick(object? sender, RoutedEventArgs e)
    {
        // The collection's Reset rebuilds the page empty
        CoreData.CommandLog.Clear();
    }

#if DEBUG
    /// <summary>What the page shows, for the debug pipe.</summary>
    public string Describe()
    {
        var scroller = Scroller;

        return FormattableString.Invariant($"switch={FileButton.IsChecked};tooltip={ToolTip.GetTip(FileButton)};log={CoreData.CommandLog.Count};shown={_shown.Count};extent={scroller?.Extent.Height:0};viewport={scroller?.Viewport.Height:0};offset={scroller?.Offset.Y:0};file={CoreData.LogFile.FilePath};last={_shown.LastOrDefault()}");
    }

    /// <summary>Presses the write to file button, as clicking it.</summary>
    public void PressFileButton() => FileButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
#endif
}

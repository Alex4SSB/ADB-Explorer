using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Text;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The command log, as the Windows app's Log page.</summary>
public partial class LogView : UserControl
{
    // Commands are logged from worker threads too: entries wait here, and the UI thread shows them in batches
    private readonly ConcurrentQueue<Log> _pending = new();

    private readonly StringBuilder _shown = new();

    private int _flushPosted;

    public LogView()
    {
        InitializeComponent();

        CoreData.CommandLog.CollectionChanged += OnLogChanged;
        CoreData.IsLogPaused.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(UpdateControls);
        CoreData.Settings.PropertyChanged += (_, e) =>
        {
            // Turning the log off drops what it held
            if (e.PropertyName is nameof(CoreData.Settings.EnableLog) && !CoreData.Settings.EnableLog)
                Dispatcher.UIThread.Post(CoreData.CommandLog.Clear);
        };

        // Shown again, the page catches up on what came while it was hidden or paused
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                Rebuild();
        };

        UpdateControls();
    }

    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action is not NotifyCollectionChangedAction.Add)
        {
            Dispatcher.UIThread.Post(Rebuild);
            return;
        }

        // As the Windows app: an entry added while paused isn't shown until the page is opened again
        if (e.NewItems is null || CoreData.IsLogPaused)
            return;

        foreach (Log entry in e.NewItems)
            _pending.Enqueue(entry);

        // One flush for however many entries arrive before it runs, so a transfer logging every file doesn't redraw per file
        if (Interlocked.Exchange(ref _flushPosted, 1) == 0)
            Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
    }

    private void Flush()
    {
        Interlocked.Exchange(ref _flushPosted, 0);

        var any = false;
        while (_pending.TryDequeue(out var entry))
        {
            // Hidden, the page rebuilds from the log when shown
            if (IsVisible)
                _shown.AppendLine(Log.Printable(entry.ToString()));

            any = true;
        }

        if (any && IsVisible)
            ShowText();
    }

    /// <summary>
    /// The whole log again. Read by index up to the count taken first, as the Windows app does,
    /// since commands can be logged from other threads meanwhile.
    /// </summary>
    private void Rebuild()
    {
        _pending.Clear();
        _shown.Clear();

        var log = CoreData.CommandLog;
        var count = log.Count;
        for (var i = 0; i < count && i < log.Count; i++)
            _shown.AppendLine(Log.Printable(log[i].ToString()));

        ShowText();
    }

    private void ShowText()
    {
        LogText.Text = _shown.ToString();
        LogText.CaretIndex = LogText.Text.Length;
        UpdateControls();
    }

    private void UpdateControls()
    {
        var paused = CoreData.IsLogPaused.Value;
        PauseIcon.Icon = paused ? AppIcon.Play : AppIcon.Pause;
        ToolTip.SetTip(PauseButton, paused ? Strings.Resources.S_LOG_UPDATES_PAUSE : Strings.Resources.S_LOG_UPDATES_ALT);
        ClearButton.IsEnabled = CoreData.CommandLog.Count > 0;
    }

    private void OnPauseClick(object? sender, RoutedEventArgs e)
    {
        // As the Windows app, what's logged while paused shows only once the page is opened again
        CoreData.IsLogPaused.Value ^= true;
    }

    private void OnClearClick(object? sender, RoutedEventArgs e)
    {
        // The collection's Reset rebuilds the page empty
        CoreData.CommandLog.Clear();
    }
}

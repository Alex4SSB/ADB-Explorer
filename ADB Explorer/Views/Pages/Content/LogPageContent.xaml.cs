using System.Windows.Documents;

namespace ADB_Explorer.Views.Pages;

public partial class LogPageContent : UserControl
{
    private LogViewModel? _viewModel;

    /// <summary>How many of the log's entries were already shown, or skipped as too old.</summary>
    private int _readCount;

    private volatile bool _rebuild;

    private int _updatePosted;

    public LogPageContent()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        LogTextBox.SizeChanged += OnTextBoxSizeChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come twice in a row
        Unsubscribe();

        _viewModel = DataContext as LogViewModel;
        if (_viewModel is null)
            return;

        _viewModel.LogChanged += OnLogChanged;
        _viewModel.RefreshControls += RefreshControls;

        RefreshControls();
        OnLogChanged(true);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Unsubscribe();

    private void Unsubscribe()
    {
        if (_viewModel is null)
            return;

        _viewModel.LogChanged -= OnLogChanged;
        _viewModel.RefreshControls -= RefreshControls;
        _viewModel = null;
    }

    // Another size fits another number of entries
    private void OnTextBoxSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (CoreData.LogFile.IsActive)
            OnLogChanged(true);
    }

    /// <summary>One update shows however many entries come before it runs, and lets input and drawing go first.</summary>
    private void OnLogChanged(bool rebuild)
    {
        if (rebuild)
            _rebuild = true;

        if (Interlocked.Exchange(ref _updatePosted, 1) == 0)
            App.SafeBeginInvoke(ShowEntries, DispatcherPriority.Background);
    }

    private void ShowEntries()
    {
        Interlocked.Exchange(ref _updatePosted, 0);

        if (!IsLoaded)
            return;

        // While the log goes to a file, only what fits without scrolling is shown
        var isFitted = CoreData.LogFile.IsActive;
        var limit = isFitted ? CountFittingLines() : LogCollection.MaxShownEntries;
        var blocks = LogTextBox.Document.Blocks;

        LogTextBox.VerticalScrollBarVisibility = isFitted ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;

        LogTextBox.BeginChange();
        try
        {
            if (_rebuild)
            {
                _rebuild = false;
                _readCount = 0;
                blocks.Clear();
            }

            var entries = Data.CommandLog.ReadNew(ref _readCount, limit);

            // Removing entries one by one is slow, so a full set of new ones clears the old at once
            if (entries.Count == limit)
                blocks.Clear();

            while (blocks.Count > 0 && blocks.Count + entries.Count > limit)
                blocks.Remove(blocks.FirstBlock);

            foreach (var entry in entries)
                blocks.Add(new Paragraph(new Run(Log.Printable(entry.ToString()))));
        }
        finally
        {
            LogTextBox.EndChange();
        }

        if (isFitted)
            RemoveOverflow(blocks);

        LogTextBox.ScrollToEnd();
    }

    private int CountFittingLines()
        => Math.Max(1, (int)(LogTextBox.ActualHeight / (LogTextBox.FontSize * LogTextBox.FontFamily.LineSpacing)));

    /// <summary>Long entries wrap, so fewer of them fit than lines do. The newest entry always stays.</summary>
    private void RemoveOverflow(BlockCollection blocks)
    {
        LogTextBox.UpdateLayout();

        while (blocks.Count > 1 && LogTextBox.ExtentHeight > LogTextBox.ViewportHeight)
        {
            blocks.Remove(blocks.FirstBlock);
            LogTextBox.UpdateLayout();
        }
    }

    private void RefreshControls() =>
        App.SafeBeginInvoke(() =>
        {
            if (IsLoaded)
                LogControlsPanel.Items.Refresh();
        });

#if DEBUG
    /// <summary>What the page shows, for the debug pipe.</summary>
    public string Describe()
    {
        var blocks = LogTextBox.Document.Blocks;
        var last = blocks.LastBlock is null ? "" : new TextRange(blocks.LastBlock.ContentStart, blocks.LastBlock.ContentEnd).Text;

        var toggle = AppActions.ToggleActions.Find(a => a.FileAction.Name is FileAction.FileActionType.LogToFile);

        return FormattableString.Invariant($"switch={toggle?.Button.IsChecked};tooltip={toggle?.Button.Tooltip};log={Data.CommandLog.Count};shown={blocks.Count};extent={LogTextBox.ExtentHeight:0};viewport={LogTextBox.ViewportHeight:0};offset={LogTextBox.VerticalOffset:0};file={CoreData.LogFile.FilePath};last={last}");
    }
#endif
}

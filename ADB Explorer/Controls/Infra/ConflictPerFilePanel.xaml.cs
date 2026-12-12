namespace ADB_Explorer.Controls;

public partial class ConflictPerFilePanel : UserControl
{
    public static readonly DependencyProperty SourcePathProperty =
        DependencyProperty.Register(nameof(SourcePath), typeof(string), typeof(ConflictPerFilePanel), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DestinationPathProperty =
        DependencyProperty.Register(nameof(DestinationPath), typeof(string), typeof(ConflictPerFilePanel), new PropertyMetadata(string.Empty));

    public ObservableCollection<ConflictItemDecision> Items { get; } = [];

    public string SourcePath
    {
        get => (string)GetValue(SourcePathProperty);
        set => SetValue(SourcePathProperty, value);
    }

    public string DestinationPath
    {
        get => (string)GetValue(DestinationPathProperty);
        set => SetValue(DestinationPathProperty, value);
    }

    public ConflictPerFilePanel()
    {
        InitializeComponent();
    }

    public void SetConflicts(
        IEnumerable<ConflictComparisonInfo> comparisons,
        string sourcePath,
        string destinationPath)
    {
        SourcePath = sourcePath ?? string.Empty;
        DestinationPath = destinationPath ?? string.Empty;

        Items.Clear();
        foreach (var item in ConflictItemDecision.ListOf(comparisons))
            Items.Add(item);
    }

    public IReadOnlyList<string> GetNamesToReplace()
        => [.. Items.Where(i => i.Replace).Select(i => i.Name)];

    public IReadOnlyList<string> GetNamesToSkip()
        => [.. Items.Where(i => i.Skip).Select(i => i.Name)];

    private void SourceCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ConflictItemDecision item })
            item.Replace = true;
    }

    private void DestCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ConflictItemDecision item })
            item.Skip = true;
    }
}

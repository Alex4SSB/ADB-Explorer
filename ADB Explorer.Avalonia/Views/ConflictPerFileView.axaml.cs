using ADB_Explorer.Helpers;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ADB_Explorer.AvaloniaUI.Views;

/// <summary>The Windows app's per-file conflict list: each file is replaced or skipped.</summary>
public partial class ConflictPerFileView : UserControl
{
    public string SourcePath { get; }
    public string DestinationPath { get; }
    public IReadOnlyList<ConflictItemDecision> Items { get; }

    public ConflictPerFileView() : this([], "", "")
    {
    }

    public ConflictPerFileView(IEnumerable<ConflictComparisonInfo> conflicts, string sourcePath, string destinationPath)
    {
        Items = ConflictItemDecision.ListOf(conflicts);
        SourcePath = ConflictItemDecision.HeaderSource(Items, sourcePath);
        DestinationPath = destinationPath;
        DataContext = this;
        InitializeComponent();
    }

    /// <summary>The <see cref="ConflictItemDecision.Key"/>s of the rows to replace.</summary>
    public IReadOnlySet<string> KeysToReplace() => Items.Where(i => i.Replace).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);

    private void OnSourceCard(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ConflictItemDecision item })
            item.Replace = true;
    }

    private void OnDestCard(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ConflictItemDecision item })
            item.Skip = true;
    }
}

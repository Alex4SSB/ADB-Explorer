using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.Helpers;

/// <summary>
/// Side-by-side source/destination metadata for the per-file conflict grid.
/// <see cref="Name"/> is relative to the transfer target (may include nested path segments).
/// </summary>
public readonly record struct ConflictComparisonInfo(
    string Name,
    bool IsDirectory,
    long? SourceSize,
    DateTime? SourceMtimeUtc,
    long? DestSize,
    DateTime? DestMtimeUtc,
    bool IsIdentical);

/// <summary>One row of the per-file conflict dialog, in both apps: replace or skip, with the newer side picked first.</summary>
public partial class ConflictItemDecision : ObservableObject
{
    private const string EmptyFolderMarker = "—";

    public string Name { get; }
    public string SourceSizeText { get; }
    public string SourceModifiedText { get; }
    public string DestSizeText { get; }
    public string DestModifiedText { get; }

    public string? SourceSizeComparison { get; }
    public string? DestSizeComparison { get; }
    public string? SourceDateComparison { get; }
    public string? DestDateComparison { get; }

    public string Index { get; }

    public bool IsLast { get; }

    private bool _replace = true;
    public bool Replace
    {
        get => _replace;
        set
        {
            if (SetProperty(ref _replace, value) && value)
                Skip = false;
        }
    }

    private bool _skip;
    public bool Skip
    {
        get => _skip;
        set
        {
            if (SetProperty(ref _skip, value) && value)
                Replace = false;
        }
    }

    public ConflictItemDecision(ConflictComparisonInfo info, int index, bool isLast = false)
    {
        Name = info.Name;
        IsLast = isLast;
        SourceSizeText = FormatSize(info.SourceSize, info.IsDirectory);
        SourceModifiedText = FormatModified(info.SourceMtimeUtc, info.IsDirectory);
        DestSizeText = FormatSize(info.DestSize, info.IsDirectory);
        DestModifiedText = FormatModified(info.DestMtimeUtc, info.IsDirectory);
        Index = $"{index + 1}.";

        if (info.IsIdentical)
        {
            // Prefer keeping the destination when size and date already match.
            _replace = false;
            _skip = true;
            return;
        }

        if (info.SourceSize < info.DestSize)
        {
            DestSizeComparison = Strings.Resources.S_BIGGER;
        }
        else if (info.SourceSize > info.DestSize)
        {
            SourceSizeComparison = Strings.Resources.S_BIGGER;
        }

        if (info.SourceMtimeUtc < info.DestMtimeUtc)
        {
            DestDateComparison = Strings.Resources.S_NEWER;
            // Prefer the newer (destination).
            _replace = false;
            _skip = true;
        }
        else if (info.SourceMtimeUtc > info.DestMtimeUtc)
        {
            SourceDateComparison = Strings.Resources.S_NEWER;
            // Prefer the newer (source).
            _replace = true;
            _skip = false;
        }
    }

    /// <summary>Rows for the given conflicts, numbered in order.</summary>
    public static List<ConflictItemDecision> ListOf(IEnumerable<ConflictComparisonInfo> comparisons)
    {
        var list = comparisons.ToList();

        return [.. list.Select((info, i) => new ConflictItemDecision(info, i, isLast: i == list.Count - 1))];
    }

    private static string FormatSize(long? size, bool isDirectory)
    {
        if (isDirectory)
            return EmptyFolderMarker;

        if (size is null)
            return string.Empty;

        return size.Value.BytesToSize(true);
    }

    private static string FormatModified(DateTime? mtimeUtc, bool isDirectory)
    {
        if (isDirectory)
            return EmptyFolderMarker;

        if (mtimeUtc is null)
            return string.Empty;

        // Local time only — do not append a UTC offset suffix.
        var local = DateTime.SpecifyKind(mtimeUtc.Value, DateTimeKind.Utc).ToLocalTime();
        return TabularDateFormatter.Format(local, CoreData.Settings.ActualFormatCulture);
    }
}

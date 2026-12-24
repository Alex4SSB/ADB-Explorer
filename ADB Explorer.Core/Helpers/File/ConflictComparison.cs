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
    bool IsIdentical)
{
    /// <summary>What an answer names the row by; its name, unless items of one name are asked about.</summary>
    public string Key { get => field ?? Name; init; }

    /// <summary>Rows of one group want the same place in the target, which one of them can take.</summary>
    public string Group { get => field ?? Name; init; }

    /// <summary>The folder the item is in.</summary>
    public string? SourceFolder { get; init; }

    /// <summary>The folder of the item it's compared with, when that is another transferred one and not the target's.</summary>
    public string? DestFolder { get; init; }
}

/// <summary>One row of the per-file conflict dialog, in both apps: replace or skip, with the newer side picked first.</summary>
public partial class ConflictItemDecision : ObservableObject
{
    private const string EmptyFolderMarker = "—";

    public string Name { get; }

    /// <inheritdoc cref="ConflictComparisonInfo.Key"/>
    public string Key { get; }

    /// <summary>Each side's folder, starting from the one that holds them all, when the dialog's header doesn't tell it for all rows.</summary>
    public string? SourceFolder { get; private set; }
    public string? DestFolder { get; private set; }

    /// <summary>The folder that holds all the rows' folders.</summary>
    private string? _commonFolder;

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
            if (!SetProperty(ref _replace, value) || !value)
                return;

            Skip = false;
            _rivals.ForEach(row => row.Skip = true);
        }
    }

    /// <summary>The rows that want the same place.</summary>
    private List<ConflictItemDecision> _rivals = [];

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
        Key = info.Key;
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
        List<ConflictItemDecision> rows = [.. list.Select((info, i) => new ConflictItemDecision(info, i, isLast: i == list.Count - 1))];

        var isPerRow = list.Any(info => info.DestFolder is not null) || list.Select(info => info.SourceFolder).Distinct().Count() > 1;
        if (isPerRow)
        {
            var folders = list.SelectMany(info => new[] { info.SourceFolder, info.DestFolder }).OfType<string>().Distinct().ToList();
            var common = folders.Aggregate((a, b) => PathHelper.GetLowestCommonParent([a, b]));
            foreach (var (row, info) in rows.Zip(list))
            {
                row._commonFolder = common;
                row.SourceFolder = ShortFolder(info.SourceFolder, common);
                row.DestFolder = ShortFolder(info.DestFolder, common);
            }
        }

        foreach (var group in rows.Zip(list).GroupBy(r => r.Second.Group).Where(g => g.Count() > 1))
        {
            List<ConflictItemDecision> rivals = [.. group.Select(r => r.First)];
            rivals.ForEach(row => row._rivals = [.. rivals.Where(other => other != row)]);

            // Of those that would replace, the newest is picked, or the last of the same date
            if (group.Where(r => r.First.Replace).OrderBy(r => r.Second.SourceMtimeUtc).LastOrDefault().First is { } picked)
                picked._rivals.ForEach(row => row.Skip = true);
        }

        return rows;
    }

    /// <summary>"one" and "two/deep" of a common "/sdcard/files" are "files/one" and "files/two/deep", as a card has room for the end only.</summary>
    private static string? ShortFolder(string? folder, string common)
    {
        if (folder is null || !folder.StartsWith(common, StringComparison.Ordinal))
            return folder;

        return PathHelper.GetFullName(common) + folder[common.Length..];
    }

    /// <summary>The source folder the dialog's header shows: the one that holds them all when the rows tell their own.</summary>
    public static string HeaderSource(IEnumerable<ConflictItemDecision> rows, string sourcePath)
        => rows.Select(row => row._commonFolder).FirstOrDefault(folder => folder is not null) ?? sourcePath;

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

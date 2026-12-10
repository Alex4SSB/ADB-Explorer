using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>
/// The search box, as the Windows app's: it filters the open folder, or (with All subfolders)
/// searches it and every folder below, through the shared lister.
/// </summary>
public sealed partial class MainViewModel
{
    private static readonly string SearchLocation = AdbLocation.StringFromLocation(Navigation.SpecialLocation.SearchMode);

    private DispatcherTimer? _searchDebounce;

    /// <summary>The folder a search of all subfolders started from; its results show their folder relative to it.</summary>
    private string? _searchOrigin;

    // Set while the box is cleared by code, which must not search again
    private bool _isSettingSearchText;

    private CancellationTokenSource? _searchCts;

    /// <summary>Files in the open folder whose contents match, when File contents is on.</summary>
    private HashSet<string>? _contentMatches;

    private CancellationTokenSource? _contentSearchCts;

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>Search results of all subfolders are shown instead of a folder.</summary>
    [ObservableProperty]
    public partial bool IsSearchMode { get; private set; }

    public bool IsSearchCurrentFolder
    {
        get => CoreData.Settings.SearchBox is SearchBoxMode.CurrentFolder;
        set => SetSearchScope(value ? SearchBoxMode.CurrentFolder : SearchBoxMode.AllSubfolders);
    }

    public bool IsSearchAllSubfolders
    {
        get => CoreData.Settings.SearchBox is SearchBoxMode.AllSubfolders;
        set => SetSearchScope(value ? SearchBoxMode.AllSubfolders : SearchBoxMode.CurrentFolder);
    }

    public bool SearchCaseSensitive
    {
        get => CoreData.Settings.SearchCaseSensitive;
        set
        {
            CoreData.Settings.SearchCaseSensitive = value;
            OnPropertyChanged();
            ApplySearch();
            NotifyHighlight();
        }
    }

    public bool SearchContents
    {
        get => CoreData.Settings.SearchContents;
        set
        {
            CoreData.Settings.SearchContents = value;
            OnPropertyChanged();
            ApplySearch();
        }
    }

    public bool SearchArchives
    {
        get => CoreData.Settings.SearchArchives;
        set
        {
            CoreData.Settings.SearchArchives = value;
            OnPropertyChanged();
            ApplySearch();
        }
    }

    private string SearchQueryText => SearchText.Trim();

    /// <summary>What the names mark as matches: the query while it filters the folder or its results show, else nothing.</summary>
    public string HighlightQuery => IsSearchMode || (IsSearchCurrentFolder && !IsDrivesView) ? SearchQueryText : "";

    private void NotifyHighlight() => OnPropertyChanged(nameof(HighlightQuery));

    private void SetSearchScope(SearchBoxMode mode)
    {
        CoreData.Settings.SearchBox = mode;
        OnPropertyChanged(nameof(IsSearchCurrentFolder));
        OnPropertyChanged(nameof(IsSearchAllSubfolders));
        ApplySearch();
        NotifyHighlight();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (_isSettingSearchText)
            return;

        if (_searchDebounce is null)
        {
            _searchDebounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
            _searchDebounce.Tick += (_, _) =>
            {
                _searchDebounce.Stop();
                ApplySearch();
            };
        }

        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    /// <summary>Runs the query as the scope says: a search of all subfolders, or a filter of the listed folder.</summary>
    private void ApplySearch()
    {
        var query = SearchQueryText;
        NotifyHighlight();

        if (IsSearchAllSubfolders && query.Length > 0)
        {
            StartSearch(query);
            return;
        }

        if (IsSearchMode)
        {
            ExitSearch();
            return;
        }

        RefreshContentMatches(query);
        ApplySort();
        UpdateStatus();
    }

    private void StartSearch(string query)
    {
        if (SelectedDevice is null || _lister is null)
            return;

        if (!IsSearchMode)
        {
            // As the Windows app: drives, the recycle bin and pages have nothing to search below
            if (!IsExplorerPage || IsDrivesView || IsRecycleBin)
                return;

            _searchOrigin = CurrentPath;
        }

        // As the Windows app: a search is a history step, and refining it replaces that step
        _tab.History.NavigateSearch(AdbLocation.ForSearch(query, _searchOrigin!), SelectedDevice);
        RunSearch(query);
    }

    private void RunSearch(string query)
    {
        _searchCts?.Cancel();
        _searchCts = new();

        IsSearchMode = true;
        IsBusy = true;
        Status = "";
        _listing = [];
        Items.Clear();
        SelectedItems.Clear();
        UpdateCrumbs();
        NotifyHighlight();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();

        _lister!.Search(_searchOrigin!, query, _searchCts.Token);
        StartLiveResults();
        UpdateFileActions();
    }

    /// <summary>Back or forward landed on a search: its query goes back in the box and it runs again from its folder.</summary>
    private void RestoreSearch(AdbLocation location)
    {
        if (location.SearchQuery is not { Length: > 0 } query || location.SearchOrigin is not { Length: > 0 } origin
            || SelectedDevice is null || _lister is null)
            return;

        _searchCts?.Cancel();
        SetSearchTextSilently(query);

        CurrentPath = origin;
        PathText = origin;
        UpdateTabState(origin);
        _searchOrigin = origin;
        RunSearch(query);
    }

    private void SetSearchTextSilently(string text)
    {
        _searchDebounce?.Stop();
        if (SearchText == text)
            return;

        _isSettingSearchText = true;

        try
        {
            SearchText = text;
        }
        finally
        {
            _isSettingSearchText = false;
        }
    }

    private DispatcherTimer? _liveResults;

    private int _liveCount;

    /// <summary>Results show as they're found, not only when the search ends.</summary>
    private void StartLiveResults()
    {
        _liveCount = 0;

        if (_liveResults is null)
        {
            _liveResults = new() { Interval = TimeSpan.FromMilliseconds(500) };
            _liveResults.Tick += (_, _) => ShowLiveResults();
        }

        _liveResults.Start();
    }

    private void ShowLiveResults()
    {
        if (!IsSearchMode || _lister is not { InProgress: true } lister || lister.CurrentPath != SearchLocation)
        {
            _liveResults?.Stop();
            return;
        }

        if (lister.FileList.Count == _liveCount)
            return;

        _liveCount = lister.FileList.Count;
        _listing = [.. lister.FileList.Select(FileItem.From).Select(WithSearchPath)];
        ApplySort();
        UpdateStatus();
    }

    /// <summary>Back to the folder the search started from; a filter of it stays if the box still has text.</summary>
    private void ExitSearch()
    {
        if (!IsSearchMode)
            return;

        var origin = _searchOrigin;
        _searchCts?.Cancel();
        LeaveSearchMode();

        if (origin is not null)
            Navigate(origin);
    }

    private void LeaveSearchMode()
    {
        _liveResults?.Stop();
        IsSearchMode = false;
        _searchOrigin = null;
        NotifyHighlight();
    }

    /// <summary>Going somewhere else ends a search and clears the box, as the Windows app does.</summary>
    private void ResetSearchOnNavigate(bool keepSearchText)
    {
        if (IsSearchMode)
        {
            _searchCts?.Cancel();
            LeaveSearchMode();
        }

        if (keepSearchText)
        {
            RefreshContentMatches(SearchQueryText);
            return;
        }

        _contentSearchCts?.Cancel();
        _contentMatches = null;
        SetSearchTextSilently("");
        NotifyHighlight();
    }

    /// <summary>Clears the box, as Escape in it does.</summary>
    public void ClearSearch()
    {
        _searchDebounce?.Stop();
        SearchText = "";
        _searchDebounce?.Stop();
        ApplySearch();
    }

    /// <summary>Whether a row of the listed folder passes the box's filter (never in search results, which already match).</summary>
    private bool PassesFilter(FileItem item)
    {
        var query = SearchQueryText;
        if (IsSearchMode || query.Length == 0 || !IsSearchCurrentFolder)
            return true;

        return SearchQuery.Matches(item.Name, query, SearchCaseSensitive)
            || _contentMatches?.Contains(item.FullPath) is true;
    }

    /// <summary>A search result's folder, relative to where the search started unless the setting says absolute.</summary>
    private FileItem WithSearchPath(FileItem item)
    {
        if (!IsSearchMode || _searchOrigin is null)
            return item;

        var deviceId = SelectedDevice?.ID;
        var parent = ArchivePath.GetParent(item.FullPath, deviceId);
        string folder;
        if (CoreData.Settings.SearchDisplayPathRelative)
            folder = RelativeTo(parent, _searchOrigin);
        else
            folder = parent;

        // Inside an archive: the archive, then the folder within it after an arrow, as the Windows app shows it
        if (ArchivePath.TryParse(parent, out var archive, out var inside, deviceId))
        {
            var archiveShown = CoreData.Settings.SearchDisplayPathRelative ? RelativeTo(archive, _searchOrigin) : archive;
            folder = inside.Length > 0 ? $"{archiveShown} \u2192 {inside}" : archiveShown;
        }

        // Files right in the starting folder have no folder to show
        return item with { SearchFolder = folder.Length > 0 ? folder : null };
    }

    private static string RelativeTo(string path, string origin)
    {
        var root = origin.TrimEnd('/');
        if (path.TrimEnd('/') == root)
            return "";

        return path.StartsWith(root + "/", StringComparison.Ordinal) ? path[(root.Length + 1)..] : path;
    }

    /// <summary>As the Windows app: with File contents on, the open folder's files are grepped on the device too.</summary>
    private void RefreshContentMatches(string query)
    {
        _contentSearchCts?.Cancel();
        _contentSearchCts = null;

        if (!SearchContents || !IsSearchCurrentFolder || query.Length == 0
            || SelectedDevice is not { } device || IsDrivesView)
        {
            _contentMatches = null;
            return;
        }

        var cts = new CancellationTokenSource();
        _contentSearchCts = cts;
        var path = CurrentPath;
        var caseSensitive = SearchCaseSensitive;

        _ = Task.Run(() =>
        {
            HashSet<string> matches = [];

            try
            {
                foreach (var stat in AdbService.SearchContentsStreaming(device.ID, path, query, recursive: false, cts.Token, caseSensitive))
                    matches.Add(stat.FullPath);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (cts.IsCancellationRequested || CurrentPath != path)
                    return;

                _contentMatches = matches;
                ApplySort();
                UpdateStatus();
            });
        }, cts.Token);
    }
}

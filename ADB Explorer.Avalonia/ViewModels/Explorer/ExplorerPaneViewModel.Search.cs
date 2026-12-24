using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>
/// The search box, as the Windows app's: it filters the open folder, or (with All subfolders)
/// searches it and every folder below, through the shared lister.
/// </summary>
public sealed partial class ExplorerPaneViewModel
{
    private static readonly string SearchLocation = AdbLocation.StringFromLocation(Navigation.SpecialLocation.SearchMode);

    private DispatcherTimer? _searchDebounce;

    /// <summary>The folder a search of all subfolders started from; its results show their folder relative to it.</summary>
    private string? SearchOrigin => Files.SearchOriginPath;

    // Set while the box is cleared by code, which must not search again
    private bool _isSettingSearchText;

    private CancellationTokenSource? _searchCts;

    /// <summary>Files in the open folder whose contents match, when File contents is on.</summary>
    private HashSet<string>? _contentMatches;

    private CancellationTokenSource? _contentSearchCts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearchOptionsVisible), nameof(IsCloseSearchVisible))]
    public partial string SearchText { get; set; } = "";

    /// <summary>The search box is open, per pane as in the Windows app.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearchOptionsVisible))]
    public partial bool IsSearchExpanded { get; set; }

    /// <summary>The toolbar's search options show while the box is open or a query is set.</summary>
    public bool IsSearchOptionsVisible => IsSearchExpanded || SearchText.Length > 0;

    public bool IsCloseSearchVisible => SearchText.Length > 0;

    /// <summary>Search results of all subfolders are shown instead of a folder.</summary>
    [ObservableProperty]
    public partial bool IsSearchMode { get; private set; }

    // The app list is flat: it's always searched as one folder, without changing the setting, as in the Windows app
    public bool IsSearchCurrentFolder
    {
        get => IsAppDrive || CoreData.Settings.SearchBox is SearchBoxMode.CurrentFolder;
        set => SetSearchScope(value ? SearchBoxMode.CurrentFolder : SearchBoxMode.AllSubfolders);
    }

    public bool IsSearchAllSubfolders
    {
        get => !IsAppDrive && CoreData.Settings.SearchBox is SearchBoxMode.AllSubfolders;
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

    /// <summary>
    /// The listed folder filtered by the query, the current-folder scope's search. A search mode too: its menus and the
    /// Content view, as a search of all subfolders; but the folder keeps its icon, as all the results are in it.
    /// </summary>
    public bool IsFolderFilter => !IsSearchMode && IsSearchCurrentFolder && SearchQueryText.Length > 0
        && SelectedDevice is not null && !IsDrivesView && !IsRecycleBin && _host.IsExplorerPage;

    /// <summary>Either search: of all subfolders, or of the folder.</summary>
    public bool IsSearchLike => IsSearchMode || IsFolderFilter;

    private bool _wasFolderFilter;

    /// <summary>Applies a start or end of the folder's search to the view, menus, crumbs and tab.</summary>
    private void RefreshFolderFilter()
    {
        var filter = IsFolderFilter;
        if (filter == _wasFolderFilter)
            return;

        _wasFolderFilter = filter;
        OnPropertyChanged(nameof(IsFolderFilter));
        OnPropertyChanged(nameof(IsSearchLike));
        ApplyLocationThumbSize();
        UpdateFileActions();
        UpdateCrumbs();
        NotifyTabChanged();
    }

    protected override string? OwnLabelOverride
        => IsFolderFilter ? AdbLocation.ForSearch(SearchQueryText, CurrentPath).GetBreadcrumbLabel(SelectedDevice) : null;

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
        RefreshFolderFilter();
    }

    private void StartSearch(string query)
    {
        if (SelectedDevice is null || _lister is null)
            return;

        if (!IsSearchMode && !ExplorerSearch.CanSearchFrom(_host.IsExplorerPage && !IsDrivesView, IsAppDrive, IsRecycleBin))
            return;

        if (ExplorerSearch.Begin(this, query, CurrentPath, IsSearchMode, IsListedFolderWritable, SelectedDevice) is null)
            return;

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
        NotifyNavigationChanged();

        _lister!.Search(SearchOrigin!, query, _searchCts.Token);
        StartLiveResults();
        UpdateFileActions();

        // The tab names the search and shows its icon, as the Windows app's
        NotifyTabChanged();
    }

    /// <summary>The path of the result selected once its folder lists, after Open file location.</summary>
    private string? _selectAfterListing;

    /// <summary>Opens a search result's folder with the result selected, as the Windows app's Open file location.</summary>
    public void OpenItemLocation(FileItem item) => OpenPathLocation(item.FullPath);

    /// <summary>Opens the folder of <paramref name="path"/>, with it selected.</summary>
    private void OpenPathLocation(string path)
    {
        if (ParentPath(path) is not { } parent)
            return;

        _selectAfterListing = path;
        NavigateToPath(parent);
    }

    /// <summary>Opens the folder a symbolic link points into, with its target selected, as the Windows app's Follow link.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanFollowLink))]
    private void FollowLink()
    {
        if (ActionItems is [{ File.LinkTarget: { Length: > 0 } target }])
            OpenPathLocation(target);
    }

    private bool CanFollowLink() => Actions.IsFollowLinkEnabled;

    private void SelectAfterListing()
    {
        if (_selectAfterListing is not { } path)
            return;

        _selectAfterListing = null;
        if (InstanceNavHistory.FindBackItem(Items, i => i.FullPath, path, CurrentPath, SelectedDevice?.ID) is not { } item)
            return;

        SetSelection([item], scrollTo: true);
    }

    /// <summary>Back or forward landed on a search: its query goes back in the box and it runs again from its folder.</summary>
    private void RestoreSearch(AdbLocation location)
    {
        if (location.SearchQuery is not { Length: > 0 } query || location.SearchOrigin is not { Length: > 0 } origin
            || SelectedDevice is null || _lister is null)
            return;

        ForgetOpening();
        _searchCts?.Cancel();
        SetSearchTextSilently(query);

        CurrentPath = origin;
        PathText = origin;
        UpdateTabState(origin);
        if (ExplorerSearch.Restore(this, location, IsListedFolderWritable, SelectedDevice) is null)
            return;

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

    /// <summary>Drops the results that are gone, and those that were in them.</summary>
    internal void RemoveResults(IReadOnlySet<string> gone)
    {
        if (_lister is not { } lister || lister.CurrentPath != SearchLocation)
            return;

        var deviceId = SelectedDevice?.ID;
        if (lister.FileList.RemoveAll(file => gone.Any(path => file.FullPath == path || NavigationTreeNode.PathBelow(file.FullPath, path, deviceId) is not null)))
            ShowResults();
    }

    /// <summary>Applies a change of one result, such as its new name; one that no longer matches the search goes, as in the Windows app.</summary>
    internal void UpdateResult(string path, Action<FileClassBase> change)
    {
        if (_lister is not { } lister || lister.CurrentPath != SearchLocation || lister.FileList.FirstOrDefault(f => f.FullPath == path) is not { } file)
            return;

        change(file);
        var mayMatchContents = SearchContents && file.Type is AbstractFile.FileType.File;
        if (!mayMatchContents && !SearchQuery.Matches(file.FullName, SearchQueryText, SearchCaseSensitive))
            lister.FileList.Remove(file);

        ShowResults();
    }

    /// <summary>Shows the lister's results as they are now.</summary>
    private void ShowResults()
    {
        _listing = [.. _lister!.FileList.Where(f => f.FullName is not ("." or "..")).Select(FileItem.From).Select(WithSearchPath)];
        ApplySort();
        UpdateStatus();
    }

    /// <summary>Stops a running search and its timers, as when the pane closes.</summary>
    private void CancelSearchWork()
    {
        _searchDebounce?.Stop();
        _liveResults?.Stop();
        _searchCts?.Cancel();
        _contentSearchCts?.Cancel();
    }

    /// <summary>Back to the folder the search started from; a filter of it stays if the box still has text.</summary>
    private void ExitSearch()
    {
        if (!IsSearchMode)
            return;

        var origin = SearchOrigin;
        _searchCts?.Cancel();
        LeaveSearchMode();

        if (origin is not null)
            Navigate(origin);
    }

    private void LeaveSearchMode()
    {
        _liveResults?.Stop();
        IsSearchMode = false;
        ExplorerSearch.End(Files);
        NotifyHighlight();
        NotifyTabChanged();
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
    /// <summary>The toolbar's Exit search: clears the query and closes the box.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void CloseSearch()
    {
        ClearSearch();
        IsSearchExpanded = false;
    }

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
        if (!IsSearchMode || SearchOrigin is not { } origin)
            return item;

        var deviceId = SelectedDevice?.ID;
        var parent = ArchivePath.GetParent(item.FullPath, deviceId);
        string folder;
        if (CoreData.Settings.SearchDisplayPathRelative)
            folder = RelativeTo(parent, origin);
        else
            folder = parent;

        // Inside an archive: the archive, then the folder within it after an arrow, as the Windows app shows it
        if (ArchivePath.TryParse(parent, out var archive, out var inside, deviceId))
        {
            var archiveShown = CoreData.Settings.SearchDisplayPathRelative ? RelativeTo(archive, origin) : archive;
            folder = inside.Length > 0 ? $"{archiveShown} \u2192 {inside}" : archiveShown;
        }

        // Files right in the starting folder have no folder to show
        return item with { SearchFolder = folder.Length > 0 ? folder : null };
    }

    /// <summary>Whether the listed folder is the open one and can be changed.</summary>
    private bool IsListedFolderWritable => _lister?.CurrentPath == CurrentPath && _lister.CurrentLocation?.CanWriteLocation == true;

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
            HashSet<string> matches;

            try
            {
                matches = ExplorerSearch.FindFolderContentMatches(device.ID, path, query, caseSensitive, cts.Token);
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

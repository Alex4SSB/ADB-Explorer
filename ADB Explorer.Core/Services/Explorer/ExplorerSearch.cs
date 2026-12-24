namespace ADB_Explorer.Services;

/// <summary>
/// The search steps both apps share: where a search of all subfolders starts, its history step, its end,
/// and the File contents search of the open folder. Each app shows the results in its own view.
/// </summary>
public static class ExplorerSearch
{
    /// <summary>Drives, the recycle bin, the Apps drive and pages have no folders below to search.</summary>
    public static bool CanSearchFrom(bool isFolderOpen, bool isAppDrive, bool isRecycleBin)
        => isFolderOpen && !isAppDrive && !isRecycleBin;

    /// <summary>
    /// Starts or refines a search of all subfolders from <paramref name="currentPath"/> and makes it a history step;
    /// refining keeps the first search's folder. Returns that folder, or null when it can't be searched.
    /// </summary>
    public static string? Begin(ExplorerTabState tab, string query, string currentPath, bool isSearching, bool listedFolderCanWrite, LogicalDeviceViewModel? device)
    {
        if (!isSearching)
            SetOrigin(tab.Files, currentPath, listedFolderCanWrite, device);

        return Navigate(tab, query, device);
    }

    /// <summary>Back or forward landed on a search: its folder becomes the origin again, and the step is kept.</summary>
    public static string? Restore(ExplorerTabState tab, AdbLocation location, bool listedFolderCanWrite, LogicalDeviceViewModel? device)
    {
        if (location.SearchQuery is not { Length: > 0 } query || location.SearchOrigin is not { Length: > 0 } origin)
            return null;

        SetOrigin(tab.Files, origin, listedFolderCanWrite, device);
        return Navigate(tab, query, device);
    }

    private static string? Navigate(ExplorerTabState tab, string query, LogicalDeviceViewModel? device)
    {
        var origin = tab.Files.SearchOriginPath;
        if (string.IsNullOrEmpty(origin) || AdbLocation.LocationFromString(origin) is not Navigation.SpecialLocation.None)
            return null;

        // Refining a search replaces its step
        tab.History.NavigateSearch(AdbLocation.ForSearch(query, origin), device);
        return origin;
    }

    /// <summary>Whether the results can be changed in place follows the folder the search started from.</summary>
    private static void SetOrigin(FileListBase files, string origin, bool listedFolderCanWrite, LogicalDeviceViewModel? device)
    {
        files.SearchOriginPath = origin;
        files.SearchOriginCanWrite = listedFolderCanWrite || device is not null && CanWriteAt(origin, device);
    }

    // Inside an archive only a tar can change, by extracting and repacking it
    private static bool CanWriteAt(string path, LogicalDeviceViewModel device)
    {
        if (!ArchivePath.IsArchivePath(path, device.ID))
            return !DrivePaths.GetRestrictions(path, device).ReadOnly;

        return ArchiveEditing.CanEditInside(path, device.ID)
            && !DrivePaths.GetRestrictions(ArchivePath.GetArchivePath(path, device.ID), device).ReadOnly;
    }

    /// <summary>Refresh's name while a search runs, which it stops: the folder searched, or the query without one.</summary>
    public static string StopDescription(string? origin, string? query, string? deviceId)
    {
        var target = string.IsNullOrEmpty(origin) ? query ?? "" : DisplayNames.Of(origin, deviceId);

        return string.Format(Strings.Resources.S_MENU_STOP_LOADING, target);
    }

    /// <summary>Ends a search; returns the folder it started from, to go back to.</summary>
    public static string? End(FileListBase files)
    {
        var origin = files.SearchOriginPath;
        files.SearchOriginPath = null;
        files.SearchOriginCanWrite = false;
        files.SearchTransferParent = null;

        return origin;
    }

    /// <summary>The files right in <paramref name="path"/> whose contents match, for File contents; also inside an archive.</summary>
    public static HashSet<string> FindFolderContentMatches(string deviceId,
                                                           string path,
                                                           string query,
                                                           bool caseSensitive,
                                                           CancellationToken cancellationToken)
    {
        if (ArchivePath.IsArchivePath(path, deviceId))
            return ArchiveContentSearch.SearchFolder(deviceId, path, query, caseSensitive, cancellationToken);

        HashSet<string> matches = [];
        foreach (var stat in AdbService.SearchContentsStreaming(deviceId, path, query, recursive: false, cancellationToken, caseSensitive))
            matches.Add(stat.FullPath);

        return matches;
    }
}

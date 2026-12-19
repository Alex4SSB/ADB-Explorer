namespace ADB_Explorer.Services;

/// <summary>
/// Which file actions apply to a listing's selection and location, shared by every UI.
/// <see cref="FileActionRules"/> fills it; each app adds its own icons and platform-only state.
/// </summary>
public partial class FileActionsEnableBase : ObservableObject
{
    #region booleans

    public bool PushFilesFoldersEnabled { get; set; } = false;

    public bool PushPackageEnabled { get; set; } = false;

    public bool ContextPushPackagesEnabled { get; set; }

    private bool _isCurrentLocationReadOnly;
    public bool IsCurrentLocationReadOnly
    {
        get => _isCurrentLocationReadOnly;
        set => SetProperty(ref _isCurrentLocationReadOnly, value);
    }

    private bool _isSelectionFuseProtectedAndroidRoot;
    public bool IsSelectionFuseProtectedAndroidRoot
    {
        get => _isSelectionFuseProtectedAndroidRoot;
        set => SetProperty(ref _isSelectionFuseProtectedAndroidRoot, value);
    }

    public bool IsCopyItemPathEnabled { get; set; }

    public bool IsCopyAsImageEnabled { get; set; }

    /// <summary>Tree context target is a folder or drive whose path isn't saved yet.</summary>
    public bool AddSavedLocationEnabled { get; set; }

    /// <summary>Tree context target is a saved-location node.</summary>
    public bool RemoveSavedLocationEnabled { get; set; }

    public bool PackageActionsEnabled { get; set; }

    public bool InstallPackageEnabled { get; set; }

    public bool UninstallPackageEnabled { get; set; }

    public bool BackupPackageEnabled { get; set; }

    public bool SubmenuUninstallEnabled { get; set; }

    public bool CutEnabled { get; set; }

    public bool CopyEnabled { get; set; }

    public bool PasteEnabled { get; set; }

    public bool IsKeyboardPasteEnabled { get; set; }

    public bool RenameEnabled { get; set; }

    public bool RestoreEnabled { get; set; }

    public bool DeleteEnabled { get; set; }

    public bool NewEnabled { get; set; }

    public bool ContextNewEnabled { get; set; }

    /// <summary>The context menu's Sort and View submenus apply to the listing itself, so only with nothing selected.</summary>
    public bool IsContextSortViewEnabled { get; set; }

    private bool _isRegularItem;
    public bool IsRegularItem
    {
        get => _isRegularItem;
        set => SetProperty(ref _isRegularItem, value);
    }

    public bool IsSingleFolder { get; set; }

    public bool IsOpenInNewTabEnabled { get; set; }

    public bool IsOpenInWindowsExplorerEnabled { get; set; }

    public bool PullEnabled { get; set; }

    public bool ContextPushEnabled { get; set; }

    private bool _isRecycleBin;
    public bool IsRecycleBin
    {
        get => _isRecycleBin;
        set
        {
            if (SetProperty(ref _isRecycleBin, value))
            {
                UpdateNewMenuVisible();
                IsRestoreMenuVisible.Value = value;
                IsPullCopyVisible.Value = !value;
                IsPasteVisible.Value = !IsAppDrive && !value;
            }
        }
    }

    private bool _isAppDrive;
    public bool IsAppDrive
    {
        get => _isAppDrive;
        set
        {
            if (SetProperty(ref _isAppDrive, value))
            {
                UpdateNewMenuVisible();
                IsCutPasteDeleteVisible.Value = !value;
                IsPasteVisible.Value = !value && !IsRecycleBin;
                OnIsAppDriveChanged();
            }
        }
    }

    /// <summary>For state an app derives from <see cref="IsAppDrive"/>.</summary>
    protected virtual void OnIsAppDriveChanged() { }

    private bool _isArchive;
    public bool IsArchive
    {
        get => _isArchive;
        set
        {
            if (FieldHelper.TrySet(ref _isArchive, value))
                UpdateNewMenuVisible();
        }
    }

    private void UpdateNewMenuVisible()
        => IsNewMenuVisible.Value = !IsExplorerVisible || (!IsRecycleBin && !IsAppDrive && !IsArchive);

    public bool WasInAppDrive { get; set; } = false;

    private bool _isTemp;
    public bool IsTemp
    {
        get => _isTemp;
        set => SetProperty(ref _isTemp, value);
    }

    public bool IsSearchMode { get; set; } = false;

    private bool _isExplorerVisible = false;
    public bool IsExplorerVisible
    {
        get => _isExplorerVisible;
        set
        {
            if (SetProperty(ref _isExplorerVisible, value))
                UpdateNewMenuVisible();
        }
    }

    private bool _isDriveViewVisible = false;
    public bool IsDriveViewVisible
    {
        get => _isDriveViewVisible;
        set => SetProperty(ref _isDriveViewVisible, value);
    }

    public bool ParentEnabled { get; set; }

    public bool RefreshPackages { get; set; } = false;

    private bool _listingInProgress = false;
    public bool ListingInProgress
    {
        get => _listingInProgress;
        set
        {
            if (SetProperty(ref _listingInProgress, value))
                _ = UpdateEmptyFolderNoticeAsync(value);
        }
    }

    private bool _isEmptyFolderNoticeAllowed = true;
    /// <summary>Lags behind the end of a listing, so the empty folder notice doesn't flicker while the last items are still being added.</summary>
    public bool IsEmptyFolderNoticeAllowed
    {
        get => _isEmptyFolderNoticeAllowed;
        private set => SetProperty(ref _isEmptyFolderNoticeAllowed, value);
    }

    private int _emptyFolderNoticeVersion;

    private async Task UpdateEmptyFolderNoticeAsync(bool listingInProgress)
    {
        var version = Interlocked.Increment(ref _emptyFolderNoticeVersion);
        if (listingInProgress)
        {
            IsEmptyFolderNoticeAllowed = false;
            return;
        }

        await Task.Delay(AdbExplorerConst.EMPTY_FOLDER_NOTICE_DELAY);

        // A newer listing started meanwhile
        if (version == Volatile.Read(ref _emptyFolderNoticeVersion))
            IsEmptyFolderNoticeAllowed = true;
    }

    public bool UpdateModifiedEnabled { get; set; }

    private bool _homeEnabled;
    public bool HomeEnabled
    {
        get => _homeEnabled;
        set => SetProperty(ref _homeEnabled, value);
    }

    public bool IsRefreshEnabled { get; set; } = false;

    public bool IsCopyCurrentPathEnabled { get; set; } = false;

    #endregion

    private string _explorerFilter = "";
    public string ExplorerFilter
    {
        get => _explorerFilter;
        set => SetProperty(ref _explorerFilter, value);
    }

    private bool _isExplorerEditing = false;
    public bool IsExplorerEditing
    {
        get => _isExplorerEditing;
        set => SetProperty(ref _isExplorerEditing, value);
    }

    public bool IsFollowLinkEnabled { get; set; } = false;

    /// <summary>
    /// Search mode's "open item location" - navigates to the selected item's own parent folder
    /// (as opposed to <see cref="IsFollowLinkEnabled"/>, which follows a link to its target).
    /// </summary>
    public bool IsOpenItemLocationEnabled { get; set; } = false;

    public bool IsPasteLinkEnabled { get; set; } = false;

    public bool IsCopyLinkEnabled { get; set; } = false;

    public bool IsCopyContentsEnabled { get; set; }

    public bool IsExtractHereEnabled { get; set; }

    public ObservableProperty<bool> IsCompressToEnabled = new();

    /// <summary>Compress-to formats the acted-on device's <c>tar</c> can create.
    /// Static: the Compress-to menus are shared or built before their tab is active.</summary>
    public static ObservableProperty<bool> IsTarGzSupported { get; } = new() { Value = true };

    public static ObservableProperty<bool> IsTarBz2Supported { get; } = new() { Value = true };

    public static ObservableProperty<bool> IsTarXzSupported { get; } = new() { Value = true };

    public static ObservableProperty<bool> IsTarZstSupported { get; } = new() { Value = true };

    public ObservableProperty<bool> IsContextNewFileVisible = new() { Value = true };

    public ObservableProperty<bool> IsContextNewArchiveVisible = new() { Value = true };

    public bool IsCompressToContextEnabled { get; set; }

    public bool IsApkWebSearchEnabled { get; set; } = false;

    public bool IsOpenApkLocationEnabled { get; set; } = false;

    private int _selectedFilesCount = 0;
    public int SelectedItemsCount
    {
        get => _selectedFilesCount;
        set => SetProperty(ref _selectedFilesCount, value);
    }

    private bool _isPastingIllegalNaming = false;
    public bool IsPastingIllegalNaming
    {
        get => _isPastingIllegalNaming;
        set => SetProperty(ref _isPastingIllegalNaming, value);
    }

    private bool _isSelectionIllegalOnWindows = false;
    public bool IsSelectionIllegalOnWindows
    {
        get => _isSelectionIllegalOnWindows;
        set => SetProperty(ref _isSelectionIllegalOnWindows, value);
    }

    private bool _isSelectionIllegalNaming = false;
    public bool IsSelectionIllegalNaming
    {
        get => _isSelectionIllegalNaming;
        set => SetProperty(ref _isSelectionIllegalNaming, value);
    }

    private bool _isPastingRenamed = false;
    /// <summary>Copied items have names the paste target refuses, which get lookalikes there (names are substituted).</summary>
    public bool IsPastingRenamed
    {
        get => _isPastingRenamed;
        set => SetProperty(ref _isPastingRenamed, value);
    }

    private bool _isSelectionRenamedOnTarget = false;
    /// <summary>Selected items have names Windows or a restricted drive refuses, which get lookalikes there (names are substituted).</summary>
    public bool IsSelectionRenamedOnTarget
    {
        get => _isSelectionRenamedOnTarget;
        set => SetProperty(ref _isSelectionRenamedOnTarget, value);
    }

    private bool _isSelectionIllegalOnWinRoot = false;
    public bool IsSelectionIllegalOnWinRoot
    {
        get => _isSelectionIllegalOnWinRoot;
        set => SetProperty(ref _isSelectionIllegalOnWinRoot, value);
    }

    private bool _isSelectionConflictingNames = false;
    public bool IsSelectionConflictingNames
    {
        get => _isSelectionConflictingNames;
        set => SetProperty(ref _isSelectionConflictingNames, value);
    }

    private bool _isPastingConflictingNames = false;
    public bool IsPastingConflictingNames
    {
        get => _isPastingConflictingNames;
        set => SetProperty(ref _isPastingConflictingNames, value);
    }

    public bool IsPastingInDescendant { get; set; } = false;

    #region Observable properties

    public ObservableProperty<bool> IsCutState = new();

    public ObservableProperty<bool> IsCopyState = new();

    public ObservableProperty<bool> IsNewMenuVisible = new() { Value = true };

    public ObservableProperty<bool> IsRestoreMenuVisible = new() { Value = false };

    public ObservableProperty<bool> IsUninstallVisible = new() { Value = false };

    public ObservableProperty<bool> IsCutPasteDeleteVisible = new() { Value = true };

    public ObservableProperty<bool> IsPullCopyVisible = new() { Value = true };

    public ObservableProperty<bool> IsPasteVisible = new() { Value = true };

    public ObservableProperty<bool> IsApkActionsVisible = new();

    public ObservableProperty<bool> IsPushMenuVisible = new() { Value = true };

    public ObservableProperty<string> CopyPathDescription = new();

    public ObservableProperty<string> DeleteDescription = new();

    public ObservableProperty<string> ContextDeleteDescription = new();

    public ObservableProperty<string> RestoreDescription = new();

    public ObservableProperty<string> PasteDescription = new();

    public ObservableProperty<string> CutItemsCount = new();

    public ObservableProperty<string> PullDescription = new();

    public ObservableProperty<string> PushDescription = new() { Value = Strings.Resources.S_BUTTON_PUSH };

    /// <summary>The context menu's pull text: that of the list it was opened on (a tree node or drive, too).</summary>
    public ObservableProperty<string> ContextPullDescription = new() { Value = Strings.Resources.S_PULL_ACTION };

    /// <summary>The context menu's push text, from the same list as <see cref="ContextPullDescription"/>.</summary>
    public ObservableProperty<string> ContextPushDescription = new() { Value = Strings.Resources.S_BUTTON_PUSH };

    public ObservableProperty<string> NavRefreshDescription = new() { Value = Strings.Resources.S_MENU_REFRESH };

    #endregion

    #region read only

    public bool InstallUninstallEnabled => PackageActionsEnabled && InstallPackageEnabled;
    public bool PushEnabled => PushFilesFoldersEnabled || PushPackageEnabled;
    public bool NameReadOnly => !RenameEnabled;
    public bool EmptyTrash => IsRecycleBin && !DeleteEnabled && !RestoreEnabled;
    /// <summary>The preview pane serves a regular file listing only.</summary>
    public bool IsPreviewAllowed => !IsRecycleBin && !IsAppDrive && IsExplorerVisible;

    #endregion

    /// <summary>
    /// The plain flags don't notify one by one; a UI that binds to them calls this after an update.
    /// </summary>
    public void NotifyAllChanged() => OnPropertyChanged(string.Empty);
}

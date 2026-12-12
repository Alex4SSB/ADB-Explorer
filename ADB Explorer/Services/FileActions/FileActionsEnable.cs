namespace ADB_Explorer.Services;

/// <summary>The Windows app's file action state: the shared flags plus its icons and Windows-only state.</summary>
public partial class FileActionsEnable : FileActionsEnableBase
{
    /// <summary>
    /// App drive locks the thumbs-size control unless the device has <c>unzip</c>
    /// (required to load package icons for icon view).
    /// </summary>
    public bool IsAppDriveThumbsLocked =>
        IsAppDrive
        && (Data.ActiveDevice is not { } device || !ShellCommands.UnzipExists(device.ID));

    protected override void OnIsAppDriveChanged() => NotifyAppDriveThumbsLocked();

    /// <summary>
    /// Re-raise <see cref="IsAppDriveThumbsLocked"/> when the open device or its
    /// <c>unzip</c> probe changes without <see cref="FileActionsEnableBase.IsAppDrive"/> flipping.
    /// </summary>
    public void NotifyAppDriveThumbsLocked() => OnPropertyChanged(nameof(IsAppDriveThumbsLocked));

    /// <summary>
    /// The listed folder filtered by the search box, its current-folder scope. A search mode too, for the menus
    /// and the Content view, though the listing and paths stay the folder's.
    /// </summary>
    public bool IsFolderFilter => !IsSearchMode
        && Data.Settings.SearchBox is SearchBoxMode.CurrentFolder
        && !string.IsNullOrWhiteSpace(ExplorerFilter)
        && IsExplorerVisible
        && !IsDriveViewVisible
        && !IsRecycleBin;

    public ObservableProperty<BaseIcon> NavRefreshIcon = new() { Value = new BaseIcon(AppIcon.Refresh, 16) };

    public ObservableProperty<BaseIcon> PasteIcon = new() { Value = new BaseIcon(() => new PasteIcon(), 18) };

    public ObservableProperty<BaseIcon> ContextPasteIcon = new() { Value = new BaseIcon(() => new PasteIcon(), 16) };

    public bool IsPasteStateVisible => IsExplorerVisible && Data.CopyPaste.PasteSource is not CopyPasteService.DataSource.None;
}

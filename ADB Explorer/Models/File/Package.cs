namespace ADB_Explorer.Models;

public partial class Package : PackageBase, IBrowserItem
{
    public Package(string name, PackageType type, long? uid, long? version, string path)
        : base(name, type, uid, version, path)
    {
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName is nameof(IconBitmap))
            OnPropertyChanged(nameof(Icon));

        if (e.PropertyName is nameof(IconBitmap) or nameof(IconLoadCompleted))
            _iconViewModel?.OnIconChanged();

        switch (e.PropertyName)
        {
            case nameof(Label):
                OnPropertyChanged(nameof(NameFlowDirection));
                _iconViewModel?.OnDisplayNameChanged();
                NeedsLiveSortCatchUp = true;
                break;
            case nameof(Type):
                OnPropertyChanged(nameof(ContentViewTypeText));
                break;
            case nameof(Version) or nameof(VersionName):
                OnPropertyChanged(nameof(ContentViewVersionText));
                break;
            case nameof(LastUpdateTime):
                OnPropertyChanged(nameof(ContentViewModifiedTimeText));
                break;
        }
    }

    /// <summary>
    /// Set when <see cref="PackageBase.Label"/> changes; cleared after a live-sort catch-up nudge.
    /// </summary>
    public bool NeedsLiveSortCatchUp { get; private set; }

    /// <summary>
    /// Re-raises <see cref="PackageBase.DisplayName"/> so <see cref="ListCollectionView"/> live sorting can
    /// catch up after it was paused (label updates during the pause do not reorder).
    /// </summary>
    public void NotifyDisplayNameForSort()
    {
        NeedsLiveSortCatchUp = false;
        OnPropertyChanged(nameof(DisplayName));
    }

    public FolderViewModel FolderViewModel => null;

    private PackageIconViewModel? _iconViewModel;
    public PackageIconViewModel IconViewModel => _iconViewModel ??= new PackageIconViewModel(this);

    /// <summary>Unused for packages; kept so <see cref="Views.FileIconView"/> bindings resolve.</summary>
    public bool IsIconPlaceholder => false;

    /// <summary>Unused for packages; kept so <see cref="Views.FileIconView"/> bindings resolve.</summary>
    public DragDropEffects CutState => DragDropEffects.None;

    /// <summary>Unused for packages; kept so <see cref="Views.FileIconView"/> bindings resolve.</summary>
    public bool IsLink => false;

    /// <summary>Packages are not renamed from icon view.</summary>
    public bool SupportsIconRename => false;

    public FlowDirection NameFlowDirection =>
        TextHelper.ContainsRtl(DisplayName) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>Set once the version name and update time were asked for by a Content view row, so it asks only once.</summary>
    public bool IsInfoRequested { get; set; }

    /// <summary>"Type: {Type}", for the Content view's type column.</summary>
    public string ContentViewTypeText => FileViewModelBase.FormatLabeledValue(Strings.Resources.S_COLUMN_TYPE, $"{Type}", false);

    /// <summary>"Date modified: {LastUpdateTime}", for the Content view's date / version column.</summary>
    public string ContentViewModifiedTimeText => FileViewModelBase.FormatLabeledValue(
        Strings.Resources.S_COLUMN_DATE_MODIFIED,
        TabularDateFormatter.Format(LastUpdateTime, Data.Settings.ActualFormatCulture),
        false);

    /// <summary>"Version: {VersionName}", or the version code until the name is known.</summary>
    public string ContentViewVersionText => FileViewModelBase.FormatLabeledValue(Strings.Resources.S_COLUMN_VERSION, VersionText, false);

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>The launcher icon for WPF bindings.</summary>
    public BitmapSource? Icon => IconBitmap?.ToBitmapSource();

    public override void InvalidateDisplayedIcon() => _iconViewModel?.InvalidateDisplayedIcon();
}

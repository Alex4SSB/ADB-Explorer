namespace ADB_Explorer.ViewModels;

public partial class FileIconViewModel : FileViewModelBase, IBudgetedImage
{
    public LinkedListNode<ImageBudget.Entry>? BudgetNode { get; set; }

    /// <summary>A tile on screen keeps showing the image it already has, and one scrolled back to loads it again.</summary>
    public bool TryReleaseImage()
    {
        if (_cts is not null)
            return false;

        _cachedThumbnail = null;
        _cachedSize = _currentlyLoadingSize = default;
        ThumbnailService.ReleasePaneThumbnail(_file);

        return true;
    }

    private CancellationTokenSource? _cts;
    private Action<string, string>? _thumbnailUpdatedHandler;

    private BitmapSource? _cachedThumbnail;
    private ThumbnailSize _cachedSize;
    private ThumbnailSize _currentlyLoadingSize;

    /// <summary>Whether a device thumbnail replaced the file type icon.</summary>
    internal bool HasThumbnail => _cachedThumbnail is not null;

    private BitmapSource LargeFileIcon => FileIconProvider.GetImage(_file, (int)(ThumbnailService.GetPixelSize(Data.RuntimeSettings.ThumbsSize) / Data.RuntimeSettings.MainWindowScalingFactor)).First();
    public BitmapSource? LargeIcon
    {
        get
        {
            if (_file.IsApk)
            {
                if (_file.ApkIcon is null)
                    ApkFileIcons.BeginLoadForFile(_file);

                return _file.ApkIcon ?? LargeFileIcon;
            }

            if (Data.Settings.ThumbsMode is AppSettings.ThumbnailMode.Off)
                return LargeFileIcon;

            var size = Data.RuntimeSettings.ThumbsSize;
            if (_cachedThumbnail is not null && _cachedSize >= size)
            {
                ImageBudget.Thumbnails.Touch(this);
                return _cachedThumbnail;
            }

            if (_currentlyLoadingSize < size)
                BeginLoadThumbnail(size);

            return _cachedThumbnail ?? LargeFileIcon;
        }
    }

    [ObservableProperty]
    public partial BitmapSource? LargeIconOverlay { get; set; }

    [ObservableProperty]
    public partial BitmapSource? VideoIconOverlay { get; set; }

    [ObservableProperty]
    public partial string? IconViewTooltip { get; set; }

    public FileIconViewModel(FileClass file) : base(file)
    {
        UpdateOverlays();
    }

    private void UpdateOverlays()
    {
        if (_file.SpecialType.HasFlag(AbstractFile.SpecialFileType.LinkOverlay))
        {
            var icons = FileIconProvider.GetImage(_file, 64);
            LargeIconOverlay = icons.Skip(1).FirstOrDefault();
        }
        else
        {
            LargeIconOverlay = null;
        }
    }

    private void BeginLoadThumbnail(ThumbnailSize size)
    {
        CancelLoading();
        _currentlyLoadingSize = size;

        if (Data.ActiveDevice is null)
            return;

        if (Data.Settings.ThumbsMode is AppSettings.ThumbnailMode.Off)
            return;

        var useCustomThumbs = Data.Settings.MaxCustomThumbWeight > 0;

        var serialNumber = Data.ActiveDevice.SerialNumber;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _thumbnailUpdatedHandler = (updatedDeviceId, updatedFilePath) =>
        {
            if (updatedDeviceId != serialNumber
                || (updatedFilePath != _file.ParsedFullPath && updatedFilePath != _file.FullPath))
                return;

            ThumbnailStore.RunTileLoad(() =>
            {
                if (token.IsCancellationRequested)
                    return;

                if (ThumbnailService.LoadThumbnail(Data.ActiveDevice, _file, size)
                    is not ThumbnailService.Thumbnail { Image: not null } thumb)
                {
                    App.SafeBeginInvoke(() =>
                    {
                        if (token.IsCancellationRequested)
                            return;

                        _currentlyLoadingSize = _cachedSize;
                    }, DispatcherPriority.Background);

                    return;
                }

                App.SafeBeginInvoke(() =>
                {
                    if (token.IsCancellationRequested)
                        return;

                    ApplyLoadedThumbnail(thumb, size);
                }, DispatcherPriority.Background);
            }, token);
        };

        ThumbnailService.ThumbnailUpdated += _thumbnailUpdatedHandler;

        ThumbnailStore.RunTileLoad(() =>
        {
            if (token.IsCancellationRequested)
                return;

            if (!ThumbnailService.IsInitialized(serialNumber))
                ThumbnailService.ForceLoad(Data.ActiveDevice);

            if (token.IsCancellationRequested)
                return;

            var thumbnail = ThumbnailService.LoadThumbnail(Data.ActiveDevice, _file, size);

            var requestedCustom = useCustomThumbs && ThumbnailService.IsCustomThumbnailCandidate(_file);
            if ((thumbnail is null || thumbnail.Value.Image is null) && requestedCustom)
            {
                ThumbnailService.TryPullCustomThumbnail(Data.ActiveDevice, _file);
                thumbnail = ThumbnailService.LoadThumbnail(Data.ActiveDevice, _file, size);
            }

            if (token.IsCancellationRequested)
                return;

            if (thumbnail is ThumbnailService.Thumbnail { Image: not null } thumb)
            {
                App.SafeBeginInvoke(() =>
                {
                    if (token.IsCancellationRequested)
                        return;

                    ApplyLoadedThumbnail(thumb, size);
                }, DispatcherPriority.Background);
            }
            // An entry with an ID but no image is being pulled; keep waiting for ThumbnailUpdated
            else if (!requestedCustom && thumbnail is not { Info.IsInfoOnly: false })
            {
                App.SafeBeginInvoke(() =>
                {
                    if (token.IsCancellationRequested)
                        return;

                    CancelLoading();
                    UpdateTooltipNoThumbnail();
                }, DispatcherPriority.Background);
            }
            else
            {
                App.SafeBeginInvoke(() =>
                {
                    if (token.IsCancellationRequested)
                        return;

                    _currentlyLoadingSize = _cachedSize;
                    UpdateTooltipNoThumbnail();
                }, DispatcherPriority.Background);
            }
        }, token);
    }

    private void ApplyLoadedThumbnail(ThumbnailService.Thumbnail thumb, ThumbnailSize size)
    {
        if (_thumbnailUpdatedHandler is not null)
        {
            ThumbnailService.ThumbnailUpdated -= _thumbnailUpdatedHandler;
            _thumbnailUpdatedHandler = null;
        }

        _cts?.Dispose();
        _cts = null;

        _cachedThumbnail = thumb.Image;
        _cachedSize = size;
        _currentlyLoadingSize = size;
        OnPropertyChanged(nameof(LargeIcon));
        UpdateVideoOverlay(thumb);
        UpdateTooltip(thumb);
        ThumbnailService.ApplyPaneThumbnail(_file, thumb, size);

        if (thumb.Image is { } image)
            ImageBudget.Thumbnails.Add(this, 4L * image.PixelWidth * image.PixelHeight);
    }

    private void UpdateVideoOverlay(ThumbnailService.Thumbnail thumb)
    {
        if (thumb.Info.Type is MediaType.video)
        {
            VideoIconOverlay = FileIconProvider.GetImage(_file, 32).FirstOrDefault();
        }
    }

    private void UpdateTooltip(ThumbnailService.Thumbnail thumb) => SetTooltip(thumb.Info);

    private void UpdateTooltipNoThumbnail() => SetTooltip(null);

    private void SetTooltip(ThumbnailInfo? thumbnail)
        => IconViewTooltip = FileTooltip.Build(_file, _file.DisplayName, IconViewTypeString(), SizeString, ModifiedTimeString, thumbnail);

    private string IconViewTypeString()
    {
        return Data.RuntimeSettings.IsRTL && !TypeIsRtl
            ? $"{TextHelper.LTR_MARK}{Strings.Resources.S_COLUMN_TYPE}: {TextHelper.RTL_MARK}{TypeName}{TextHelper.LTR_MARK}"
            : $"{Strings.Resources.S_COLUMN_TYPE}: {TypeName}";
    }

    public override void UpdateType()
    {
        base.UpdateType();
        UpdateOverlays();
        OnPropertyChanged(nameof(LargeIcon));
    }

    public new void OnSizeChanged()
    {
        base.OnSizeChanged();
        if (_cachedThumbnail is null
            && _cts is null
            && ThumbnailService.IsCustomThumbnailCandidate(_file))
        {
            BeginLoadThumbnail(Data.RuntimeSettings.ThumbsSize);
        }
    }

    public void OnApkIconChanged()
    {
        OnPropertyChanged(nameof(LargeIcon));
    }

    public void InvalidateThumbnail()
    {
        _currentlyLoadingSize = _cachedSize;
        OnPropertyChanged(nameof(LargeIcon));
    }

    /// <summary>
    /// Shows <paramref name="image"/> immediately, bypassing device/cache thumbnail acquisition
    /// (e.g. a clipboard-image paste preview, before the file exists on the device).
    /// </summary>
    public void SetImmediatePreview(BitmapSource image)
    {
        _cachedThumbnail = image;
        _cachedSize = ThumbnailSize.Drag;
        OnPropertyChanged(nameof(LargeIcon));
    }

    public void CancelLoading()
    {
        if (_thumbnailUpdatedHandler is not null)
        {
            ThumbnailService.ThumbnailUpdated -= _thumbnailUpdatedHandler;
            _thumbnailUpdatedHandler = null;
        }

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        _currentlyLoadingSize = _cachedSize;
    }

    public override void Dispose()
    {
        CancelLoading();

        ImageBudget.Thumbnails.Remove(this);
        _cachedThumbnail = null;
        LargeIconOverlay = null;
        VideoIconOverlay = null;
        IconViewTooltip = null;

        base.Dispose();
    }
}

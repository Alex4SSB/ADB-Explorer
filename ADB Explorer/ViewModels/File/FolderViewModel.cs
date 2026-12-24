using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.ViewModels;

public partial class FolderViewModel(FileClass file) : FileViewModelBase(file)
{
    [ObservableProperty]
    public partial bool ExtensionIsGlyph { get; set; }

    public bool ExtensionIsFontIcon { get; set; }

    public bool IsCalculatingSize { get; set; }

    private long? _calculatedSize;
    private bool HasCalculatedSize => _calculatedSize is not null;

    private int _folderCount;
    private int _fileCount;

    /// <summary>The folders and files under this folder, at any depth - blank until its size is calculated.</summary>
    public string ContentText => HasCalculatedSize
        ? string.Format(Strings.Resources.S_FOLDER_CONTENT_VALUE, Strings.Plurals.Folders(_folderCount), Strings.Plurals.Files(_fileCount))
        : "";

    public bool ShowCalculateSizeButton =>
        _file.IsDirectory && !_file.IsLink && !IsCalculatingSize && _calculatedSize is null;

    /// <summary>Shares the size column's TextBlock between a file's size, "Calculating…", and a folder's computed size.</summary>
    public string SizeColumnText
    {
        get
        {
            if (IsCalculatingSize)
                return Strings.Resources.S_STATUS_CALCULATING_SIZE;

            if (_file.IsDirectory)
                return _calculatedSize?.BytesToSize(true) ?? "";

            return SizeString;
        }
    }

    public bool ShowSizeText =>
        !ShowCalculateSizeButton
        && (IsCalculatingSize || HasCalculatedSize || (_file.Type is AbstractFile.FileType.File && !_file.IsLink));

    private CancellationTokenSource? _sizeCalcCts;

    [RelayCommand]
    private void CalculateSize()
    {
        if (!ShowCalculateSizeButton)
            return;

        _sizeCalcCts = new CancellationTokenSource();
        var token = _sizeCalcCts.Token;
        var file = _file;

        IsCalculatingSize = true;
        NotifySizeStateChanged();

        Task.Run(() =>
        {
            FolderTree[]? tree;
            try
            {
                tree = file.GetChildren(cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                tree = null;
            }

            App.SafeBeginInvoke(() =>
            {
                if (token.IsCancellationRequested)
                    return;

                IsCalculatingSize = false;
                ApplyCalculatedSize(tree);
            });
        }, token);
    }

    /// <summary>Applies a folder tree already fetched for drag/drop, sparing the button a redundant device round trip.</summary>
    public void SetCalculatedSizeFromTree(FolderTree[]? tree)
    {
        if (IsCalculatingSize || _calculatedSize is not null)
            return;

        ApplyCalculatedSize(tree);
    }

    /// <summary>The size and content came from this folder's listing, and follow it as it changes.</summary>
    private bool _isSizeFromListing;

    private static bool IsSubfolder(FileClass item) => item.Type is FileType.Folder && !item.IsLink;

    /// <summary>Takes the size and content from a complete listing of this folder - which holds all of it while there are no subfolders.
    /// Call again whenever the listing changes.</summary>
    public void SetSizeFromListing(IReadOnlyCollection<FileClass> items)
    {
        if (IsCalculatingSize || (_calculatedSize is not null && !_isSizeFromListing))
            return;

        if (items.Any(IsSubfolder))
        {
            // A subfolder appeared - only a calculation can tell its content now
            if (_isSizeFromListing)
            {
                _isSizeFromListing = false;
                _calculatedSize = null;
                NotifySizeStateChanged();
            }

            return;
        }

        // Same as the calculation: only regular files have a size, but everything counts as a file
        _isSizeFromListing = true;
        _calculatedSize = items.Where(f => f.Type is FileType.File && !f.IsLink).Sum(f => f.Size ?? 0);
        _folderCount = 0;
        _fileCount = items.Count;
        NotifySizeStateChanged();
    }

    private void ApplyCalculatedSize(FolderTree[]? tree)
    {
        _isSizeFromListing = false;
        _calculatedSize = tree?.Where(t => !t.IsFolder).Sum(t => t.Size ?? 0) ?? 0;
        _folderCount = tree?.Count(t => t.IsFolder) ?? 0;

        // Anything that isn't a folder counts as a file, links and unknown types included
        _fileCount = (tree?.Count(t => !t.IsFolder) ?? 0) + _file.CachedOtherCount;
        NotifySizeStateChanged();
    }

    private void NotifySizeStateChanged()
    {
        OnPropertyChanged(nameof(ShowCalculateSizeButton));
        OnPropertyChanged(nameof(ShowSizeText));
        OnPropertyChanged(nameof(SizeColumnText));
        OnPropertyChanged(nameof(ContentText));
    }

    /// <summary>Cancels any in-flight calculation and forgets a completed result - called when the row leaves the current folder.</summary>
    public void CancelSizeCalculation()
    {
        if (_sizeCalcCts is null && _calculatedSize is null)
            return;

        _sizeCalcCts?.Cancel();
        _sizeCalcCts?.Dispose();
        _sizeCalcCts = null;
        _calculatedSize = null;
        _isSizeFromListing = false;
        IsCalculatingSize = false;
        _file.CachedChildren = null;
        _file.CachedOtherCount = 0;

        NotifySizeStateChanged();
    }

    public override void OnSizeChanged()
    {
        base.OnSizeChanged();
        OnPropertyChanged(nameof(SizeColumnText));
    }

    public override void UpdateType()
    {
        base.UpdateType();
        UpdateExtensionDisplay();
    }

    private void UpdateExtensionDisplay()
    {
        if (_file.Type is not AbstractFile.FileType.File
            || _file.IsApk
            || string.IsNullOrEmpty(_file.FullName)
            || (_file.IsHidden && _file.FullName.Count(c => c == '.') == 1)
            || _file.Extension.Equals(".exe", StringComparison.CurrentCultureIgnoreCase))
        {
            ExtensionIsGlyph = false;
            ExtensionIsFontIcon = false;
            return;
        }

        if (!Ascii.IsValid(_file.Extension))
        {
            if (ShortExtension.Length == 1)
            {
                ExtensionIsGlyph = true;
                ExtensionIsFontIcon = false;
            }
            else if (ShortExtension.Length > 1)
            {
                ExtensionIsGlyph = false;
                ExtensionIsFontIcon = true;
            }
            else
            {
                ExtensionIsGlyph = false;
                ExtensionIsFontIcon = false;
            }
        }
        else
        {
            ExtensionIsGlyph = false;
            ExtensionIsFontIcon = false;
        }
    }

    public override void Dispose()
    {
        CancelSizeCalculation();

        ExtensionIsGlyph = false;
        ExtensionIsFontIcon = false;

        base.Dispose();
    }
}

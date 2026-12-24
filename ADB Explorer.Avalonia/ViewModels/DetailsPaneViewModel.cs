using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Platform.Linux;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DriveType = ADB_Explorer.Models.AbstractDrive.DriveType;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>One label and value in the details pane.</summary>
/// <param name="IsLtr">A path, number or code, kept left to right in a right-to-left UI.</param>
/// <param name="IsMono">Shown in the console font, as permissions and checksums.</param>
public sealed record DetailRow(string Label, string Value, bool IsLtr = false, bool IsMono = false)
{
    /// <summary>A link shown in place of the value, as the folder's "View size".</summary>
    public System.Windows.Input.ICommand? Action { get; init; }

    public object? ActionParameter { get; init; }

    public string? ActionText { get; init; }

    public string? ActionTip { get; init; }
}

/// <summary>What the preview pane shows for the selection.</summary>
public enum PreviewKind
{
    Message,
    Photo,
    Text,
    Pdf,
    PdfPassword,
    /// <summary>An image or video while thumbnails are off: a note and a link to their settings.</summary>
    ThumbsOff,
}

/// <summary>A choice in the preview's syntax box: automatic, hex, none, or a highlighting definition by name.</summary>
public sealed record PreviewSyntax(string DisplayName, string? HighlightingName, bool IsHex = false, bool IsPlain = false)
{
    public override string ToString() => DisplayName;
}

/// <summary>What the explorer shows, which the pane describes when nothing is selected.</summary>
public sealed record PaneContext(
    LogicalDeviceViewModel? Device,
    IReadOnlyList<FileItem> Selection,
    DriveViewModel? SelectedDrive,
    bool IsDrivesView,
    bool IsRecycleBin,
    bool IsSearchMode,
    string SearchText,
    string CurrentPath,
    FileClassBase? Location);

/// <summary>
/// The Windows app's details and preview pane: the selection's name, picture and info rows, or a preview
/// of its content (a photo or video thumbnail, or text that can be edited and saved).
/// </summary>
public sealed partial class DetailsPaneViewModel : ObservableObject
{
    private PaneContext? _context;
    private FileClassBase? _watchedFile;
    private CancellationTokenSource? _extraInfoCts;
    private CancellationTokenSource? _previewCts;
    private byte[]? _previewBytes;
    private FileClassBase? _previewFile;

    public DetailsPaneViewModel()
    {
        SyntaxOptions = BuildSyntaxOptions();
        SelectedSyntax = SyntaxOptions[0];

        CoreData.Settings.PropertyChanged += OnSettingsChanged;
        FolderSizes.Changed += OnFolderSizeChanged;
    }

    public Func<IUserPrompts?> Prompts { get; set; } = () => null;

    public ObservableCollection<DetailRow> Rows { get; } = [];

    public ObservableCollection<DetailRow> PermissionRows { get; } = [];

    public ObservableCollection<DetailRow> MountOptions { get; } = [];

    /// <summary>Preview serves a folder listing only; elsewhere the pane shows details, and the setting is kept.</summary>
    public bool IsPreviewAllowed
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            OnModeChanged();
        }
    } = true;

    public bool IsPreviewMode => IsPreviewAllowed && CoreData.Settings.SidePane is SidePaneMode.Preview;

    /// <summary>The toggle's text half: the pane's mode.</summary>
    public string ModeText => IsPreviewMode ? Strings.Resources.S_SIDE_PANE_PREVIEW : Strings.Resources.S_THUMBSIZE_DETAILS;

    /// <summary>The toggle's icon half: the mode a click switches to.</summary>
    public string ModeSwitchTip => IsPreviewMode ? Strings.Resources.S_DETAILS_PANE_INFO : Strings.Resources.S_PREVIEW_PANE_INFO;

    public ComposedIcon ModeIcon => IsPreviewMode ? SidePaneIcons.Preview : SidePaneIcons.Details;

    [ObservableProperty]
    public partial string Header { get; set; } = "";

    /// <summary>The header's icon when there's no thumbnail: a file type, drive, device or search icon.</summary>
    [ObservableProperty]
    public partial Control? HeaderIcon { get; set; }

    /// <summary>The selected file, with its own thumbnail slot, so the header can show its thumbnail.</summary>
    [ObservableProperty]
    public partial FileItem? ThumbItem { get; set; }

    /// <summary>Several items, or none that can be described: the Windows app's "select one item" note.</summary>
    [ObservableProperty]
    public partial bool ShowSelectionNote { get; set; }

    [ObservableProperty]
    public partial PreviewKind Preview { get; set; }

    [ObservableProperty]
    public partial string PreviewMessage { get; set; } = "";

    /// <summary>The previewed text, set once per load; the editor reports edits through <see cref="HasUnsavedChanges"/>.</summary>
    [ObservableProperty]
    public partial string? EditorText { get; set; }

    [ObservableProperty]
    public partial bool IsEditorReadOnly { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool HasUnsavedChanges { get; set; }

    /// <summary>The extension the automatic syntax choice goes by.</summary>
    [ObservableProperty]
    public partial string PreviewExtension { get; set; } = "";

    public IReadOnlyList<PreviewSyntax> SyntaxOptions { get; }

    [ObservableProperty]
    public partial PreviewSyntax SelectedSyntax { get; set; }

    /// <summary>Reads the editor's current text when saving.</summary>
    public Func<string>? GetEditorText { get; set; }

    public bool HasRows => Rows.Count > 0;

    public bool HasPermissions => PermissionRows.Count > 0;

    public bool HasMountOptions => MountOptions.Count > 0;

    private static IReadOnlyList<PreviewSyntax> BuildSyntaxOptions()
    {
        var named = AvaloniaEdit.Highlighting.HighlightingManager.Instance.HighlightingDefinitions
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(d => new PreviewSyntax(d.Name, d.Name));

        return
        [
            new(Strings.Resources.S_PREVIEW_SYNTAX_AUTOMATIC, null),
            new("Hex", null, IsHex: true),
            new(Strings.Resources.S_DISABLED, null, IsPlain: true),
            .. named,
        ];
    }

    /// <summary>The thumbnails-off note's link: the main window opens the Icons settings.</summary>
    public event Action? ThumbnailSettingsRequested;

    [RelayCommand]
    private void OpenThumbnailSettings() => ThumbnailSettingsRequested?.Invoke();

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettingsBase.ThumbsMode))
        {
            if (IsPreviewMode && _context is { } context)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Show(context));

            return;
        }

        if (e.PropertyName is not nameof(AppSettingsBase.SidePane))
            return;

        OnModeChanged();
    }

    private void OnModeChanged()
    {
        OnPropertyChanged(nameof(IsPreviewAllowed));
        OnPropertyChanged(nameof(IsPreviewMode));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(ModeSwitchTip));
        OnPropertyChanged(nameof(ModeIcon));

        if (_context is { } context)
            Show(context);
    }

    /// <summary>Shows <paramref name="context"/>'s selection, or describes its location when nothing is selected.</summary>
    public void Show(PaneContext context)
    {
        _context = context;
        Reset();

        if (IsPreviewMode)
            ShowPreview(context);
        else
            ShowDetails(context);
    }

    private void Reset()
    {
        Watch(null);
        _extraInfoCts?.Cancel();
        _extraInfoCts = null;
        _previewCts?.Cancel();
        _previewCts = null;
        _previewBytes = null;
        _previewFile = null;
        ResetPdf();

        ThumbItem = null;
        HeaderIcon = null;
        ShowSelectionNote = false;
        EditorText = null;
        HasUnsavedChanges = false;
        IsEditorReadOnly = false;
        PreviewExtension = "";
        Preview = PreviewKind.Message;

        if (!SelectedSyntax.IsHex)
            return;

        // A new file opens as text again
        SelectedSyntax = SyntaxOptions[0];
    }

    #region Details

    private void ShowDetails(PaneContext context)
    {
        Rows.Clear();
        PermissionRows.Clear();
        MountOptions.Clear();

        if (context.IsDrivesView)
            ShowDrive(context);
        else if (context.Selection.Count == 1)
            ShowFile(context, context.Selection[0], context.Selection[0].File);
        else if (context.Selection.Count > 1)
        {
            Header = Strings.Plurals.ItemsSelected(context.Selection.Count);
            HeaderIcon = DriveVisuals.CreateThemeImage(HeaderIconSize, "emblem-documents", "edit-copy", "text-x-generic");
            ShowSelectionNote = true;
        }
        else
            ShowLocation(context);

        NotifyRowsChanged();
    }

    private const double HeaderIconSize = 120;

    private void NotifyRowsChanged()
    {
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasPermissions));
        OnPropertyChanged(nameof(HasMountOptions));
    }

    private void ShowDrive(PaneContext context)
    {
        if (context.SelectedDrive is not { } drive)
        {
            Header = context.Device?.Name ?? "";
            HeaderIcon = DriveVisuals.CreateThemeImage(HeaderIconSize, "phone", "smartphone", "drive-removable-media");
            return;
        }

        Header = drive.DisplayName;
        HeaderIcon = DriveVisuals.CreateIcon(drive.Type, drive.IsTrashEmpty, HeaderIconSize);

        if (drive is not (LogicalDriveViewModel or VirtualDriveViewModel { Type: DriveType.Temp }))
            return;

        Add(Rows, Strings.Resources.S_MOUNT_POINT, drive.MountPoint, isLtr: true);
        Add(Rows, Strings.Resources.S_FILE_SYSTEM, drive.FileSystem?.ToUpperInvariant(), isLtr: true);
        Add(Rows, Strings.Resources.S_FILE_BLOCK, drive.BlockDevice, isLtr: true);

        foreach (var option in drive.MountOptions ?? [])
        {
            var parts = option.Split('=', 2);
            MountOptions.Add(new(parts[0], parts.Length > 1 ? parts[1] : "", IsLtr: true, IsMono: true));
        }

        // Mount options come from a separate listing, read the first time a drive is described
        if (drive.FSInfo is null && context.Device is { } device && DriveMounts.NeedsMountInfo(device))
            _ = Task.Run(() => DriveMounts.Apply(device, CancellationToken.None, () => Refresh(drive)));
    }

    private void Refresh(DriveViewModel drive) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (_context is { IsDrivesView: true } context && ReferenceEquals(context.SelectedDrive, drive) && !IsPreviewMode)
            Show(context);
    });

    private void ShowLocation(PaneContext context)
    {
        if (context.IsRecycleBin)
        {
            Header = Strings.Resources.S_DRIVE_TRASH;
            HeaderIcon = DriveVisuals.CreateIcon(DriveType.Trash, context.Device?.Drives.Any(d => d is VirtualDriveViewModel { Type: DriveType.Trash, IsTrashEmpty: false }) is not true, HeaderIconSize);
            return;
        }

        if (context.IsSearchMode)
        {
            Header = context.SearchText;
            // The app's own search glyph, as the tab's: icon themes don't all have one
            HeaderIcon = new AppIconView { Icon = AppIcon.Search, Size = HeaderIconSize };
            return;
        }

        var drive = context.Device?.Drives.FirstOrDefault(d => d.Path == context.CurrentPath);
        if (drive is not null)
        {
            Header = drive.DisplayName;
            HeaderIcon = DriveVisuals.CreateIcon(drive.Type, drive.IsTrashEmpty, HeaderIconSize);
            return;
        }

        if (context.Location is { } location)
        {
            ShowFile(context, FileItem.From(location), location);
            return;
        }

        Header = PathHelper.GetFullName(context.CurrentPath);
    }

    private void ShowFile(PaneContext context, FileItem item, FileClassBase? file)
    {
        Header = item.Name;
        HeaderIcon = FileIcons.For(item, 128);

        // Its own slot: the list's cell cancels its slot's load when the row scrolls away
        if (item.Type is AbstractFile.FileType.File && ThumbnailLoader.IsEnabled)
            ThumbItem = item with { Thumb = new() };

        if (item.Package is { } package)
        {
            AddPackageRows(package);
            return;
        }

        if (file is null)
            return;

        Watch(file);
        BuildFileRows(context, item, file);
        ProbeExtraInfo(context, file);
    }

    /// <summary>An installed app's rows, as the Windows app's DetailsRows.ForPackage.</summary>
    private void AddPackageRows(PackageBase package)
    {
        Add(Rows, Strings.Resources.S_PACKAGE_ID, package.Name, isLtr: true);
        Add(Rows, Strings.Resources.S_ITEM_LOCATION, PathHelper.GetParentPath(package.Path), isLtr: true);
        Add(Rows, Strings.Resources.S_COLUMN_TYPE, $"{package.Type}");
        Add(Rows, Strings.Resources.S_COLUMN_USER_ID, $"{package.Uid}");
        Add(Rows, Strings.Resources.S_COLUMN_VERSION, package.VersionText);
        Add(Rows, Strings.Resources.S_COLUMN_DATE_MODIFIED, package.LastUpdateTime?.ToString(CoreData.Settings.ActualFormatCulture));
    }

    private static long? SizeOf(FileClassBase file) => file.ShellLsSize ?? file.Size;

    /// <summary>What an archive holds, or how one of its members is packed.</summary>
    /// <returns>Whether these rows stand in for the file's size and a folder's content.</returns>
    private bool AddArchiveRows(PaneContext context, FileClassBase file)
    {
        if (ArchiveDetails.SummaryPath(file, context.Device?.ID) is { } archive)
        {
            if (!ArchiveListing.TryGetArchiveSummary(archive, out var summary))
            {
                // A tar has no summary, and its size isn't its content's
                var isTar = ArchiveFormats.GetFamily(PathHelper.GetFullName(archive)) is ArchiveFamily.Tar;
                if (isTar && SizeOf(file) is long tarSize)
                    Add(Rows, Strings.Resources.S_COLUMN_SIZE, tarSize.BytesToSize(true), isLtr: true);

                return isTar;
            }

            Add(Rows, Strings.Resources.S_COMPRESSED_SIZE, summary.CompressedSize.BytesToSize(true), isLtr: true);
            Add(Rows, Strings.Resources.S_PACKED_SIZE, summary.UncompressedSize.BytesToSize(true), isLtr: true);
            Add(Rows, Strings.Resources.S_COMPRESSION_RATIO, summary.Ratio, isLtr: true);
            Add(Rows, Strings.Resources.S_MENU_FILES, $"{summary.FileCount}", isLtr: true);

            return true;
        }

        if (file.CompressedSize is long compressed)
            Add(Rows, Strings.Resources.S_COMPRESSED_SIZE, compressed.BytesToSize(true), isLtr: true);

        Add(Rows, Strings.Resources.S_COMPRESSION_RATIO, file.CompressionRatio, isLtr: true);

        if (!string.IsNullOrEmpty(file.CompressionMethod))
            Add(Rows, Strings.Resources.S_COMPRESSION_METHOD, ArchiveDetails.ZipMethodName(file.CompressionMethod), isLtr: true);

        Add(Rows, "CRC-32", file.Crc32?.ToUpperInvariant(), isLtr: true, isMono: true);

        return false;
    }

    private void BuildFileRows(PaneContext context, FileItem item, FileClassBase file)
    {
        Rows.Clear();
        PermissionRows.Clear();

        if (file.Type is not AbstractFile.FileType.Unknown)
            Add(Rows, Strings.Resources.S_COLUMN_TYPE, item.TypeName);

        if (context.IsRecycleBin && item.TrashIndex is { } trash)
            Add(Rows, Strings.Resources.S_COLUMN_ORIGINAL_LOCATION, trash.OriginalPath, isLtr: true);
        else
            Add(Rows, Strings.Resources.S_ITEM_LOCATION, ArchiveDetails.ParentLocation(file.ParentPath, context.Device?.ID), isLtr: true);

        var sizeIndex = Rows.Count;
        if (!AddArchiveRows(context, file))
        {
            if (file.Type is AbstractFile.FileType.File && SizeOf(file) is long size)
                Rows.Insert(sizeIndex, new(Strings.Resources.S_COLUMN_SIZE, UnitFormatter.BytesToSize(size, true), false, false));

            AddFolderSize(context, file);
        }

        AddDates(context, file);

        if (context.IsRecycleBin && item.TrashIndex is { } deleted)
            Add(Rows, Strings.Resources.S_COLUMN_DATE_DELETED, deleted.ModifiedTimeString);

        if (file.IsLink)
            Add(Rows, Strings.Resources.S_FILE_TYPE_LINK, file.LinkTarget, isLtr: true);

        AddMediaInfo(context, file);

        if (file.Permissions is UnixFileMode mode)
        {
            Add(PermissionRows, Strings.Resources.S_FILE_PERM_USER, FormatOwner(file.User, PermissionText.User(mode)), isLtr: true, isMono: true);
            Add(PermissionRows, Strings.Resources.S_FILE_PERM_GROUP, FormatOwner(file.Group, PermissionText.Group(mode)), isLtr: true, isMono: true);
            Add(PermissionRows, Strings.Resources.S_FILE_PERM_OTHER, PermissionText.Other(mode), isLtr: true, isMono: true);
        }

        NotifyRowsChanged();
    }

    /// <summary>Modified is always listed; accessed and created only where the mount keeps them apart, as in the Windows app.</summary>
    private void AddDates(PaneContext context, FileClassBase file)
    {
        var culture = CoreData.Settings.ActualFormatCulture;
        string modified;
        if (file.ModifiedTimeWithOffset is { } withOffset)
            modified = TabularDateFormatter.Format(withOffset, culture);
        else
            modified = TabularDateFormatter.Format(file.ModifiedTime, culture);

        Add(Rows, Strings.Resources.S_FILE_INFO_MODIFIED, modified, isLtr: true);

        // Without noatime the access time moves on every read, and no creation time is available
        var noAccessTime = DrivePaths.HasNoAccessTime(file.FullPath, context.Device);

        if (!noAccessTime && file.LastAccessTime is { } accessed)
            AddUnlessSame(Strings.Resources.S_DATE_ACCESSED, TabularDateFormatter.Format(accessed, culture), modified);

        if (noAccessTime && !context.IsRecycleBin && file.CreationTime is { } created)
            AddUnlessSame(Strings.Resources.S_CREATION_TIME, TabularDateFormatter.Format(created, culture), modified);
    }

    private void AddUnlessSame(string label, string value, string modified)
    {
        if (value != modified)
            Add(Rows, label, value, isLtr: true);
    }

    private void AddMediaInfo(PaneContext context, FileClassBase file)
    {
        if (context.Device is not { } device)
            return;

        // Not loaded here: loading may read the device's media database, so it runs in the background
        if (ThumbnailStore.Find(device, file, loadCache: false) is not { } found)
        {
            _ = Task.Run(() =>
            {
                if (ThumbnailStore.Find(device, file) is not null)
                    OnFileChanged(file, new(nameof(FileClassBase.FullPath)));
            });

            return;
        }

        var info = found.Info;
        Add(Rows, Strings.Resources.S_PICTURE_DIMENSIONS, info.ResolutionString, isLtr: true);
        Add(Rows, Strings.Resources.S_VIDEO_DURATION, info.DurationString);
        Add(Rows, Strings.Resources.S_IMAGE_F_STOP, info.FNumberString, isLtr: true);
        Add(Rows, Strings.Resources.S_IMAGE_EXPOSURE, info.ExposureTimeString);
        Add(Rows, Strings.Resources.S_IMAGE_ISO, info.ISOString, isLtr: true);
        Add(Rows, Strings.Resources.S_VIDEO_BITRATE, info.BitrateString, isLtr: true);
    }

    private static string FormatOwner(string? owner, string permission)
    {
        var name = owner is null ? "" : $"({owner})";

        if (System.Globalization.CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft)
            return $"{permission} {name}";

        return $"{name} {permission}";
    }

    private static void Add(ObservableCollection<DetailRow> rows, string label, string? value, bool isLtr = false, bool isMono = false)
    {
        if (!string.IsNullOrEmpty(value))
            rows.Add(new(label, value, isLtr, isMono));
    }

    /// <summary>The owner and the access and creation times need a <c>stat</c>, unless the listing already had them.</summary>
    private void ProbeExtraInfo(PaneContext context, FileClassBase file)
    {
        if (context.IsRecycleBin || file.IsCreationTimeResolved || file.TryResolveExtraInfoFromListing(context.Device))
            return;

        _extraInfoCts = new();
        _ = file.UpdateExtraInfoAsync(_extraInfoCts.Token);
    }

    private void Watch(FileClassBase? file)
    {
        if (_watchedFile is not null)
            _watchedFile.PropertyChanged -= OnFileChanged;

        _watchedFile = file;

        if (file is not null)
            file.PropertyChanged += OnFileChanged;
    }

    // The stat and the listing fill a file's details after it's shown
    private void OnFileChanged(object? sender, PropertyChangedEventArgs e) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (sender != _watchedFile || _context is not { } context || IsPreviewMode || sender is not FileClassBase file)
            return;

        var item = context.Selection.Count == 1 ? context.Selection[0] : FileItem.From(file);
        BuildFileRows(context, item, file);
    }, Avalonia.Threading.DispatcherPriority.Background);

    #endregion

    #region Preview

    private void ShowPreview(PaneContext context)
    {
        Header = "";
        PreviewMessage = context.Selection.Count > 0
            ? Strings.Resources.S_PREVIEW_INVALID
            : Strings.Resources.S_PREVIEW_EMPTY_SELECTION;

        if (context.IsRecycleBin || context.IsDrivesView || context.Selection.Count != 1)
            return;

        var item = context.Selection[0];
        if (item.File is not { Type: AbstractFile.FileType.File, IsLink: false } file || context.Device is not { } device)
            return;

        if (IsPhotoCandidate(file))
        {
            ThumbItem = item with { Thumb = new() };
            Preview = PreviewKind.Photo;
            return;
        }

        if (!ThumbnailLoader.IsEnabled && IsMediaFile(file))
        {
            Preview = PreviewKind.ThumbsOff;
            return;
        }

        if (IsPdf(file))
        {
            var pdfCts = new CancellationTokenSource();
            _previewCts = pdfCts;
            _ = LoadPdfAsync(device, file, pdfCts);
            return;
        }

        if (!IsTextCandidate(file))
            return;

        PreviewExtension = file.Extension;
        // A member of a tar is saved by repacking it; other archives are read-only
        var inArchive = ArchivePath.IsArchivePath(file.FullPath, device.ID);
        IsEditorReadOnly = (inArchive && !ArchiveEditing.CanEditInside(file.FullPath, device.ID))
            || DrivePaths.GetRestrictions(inArchive ? ArchivePath.GetArchivePath(file.FullPath, device.ID) : file.FullPath, device.ID).ReadOnly;
        _previewFile = file;

        var cts = new CancellationTokenSource();
        _previewCts = cts;
        _ = LoadTextAsync(device, file, cts.Token);
    }

    /// <summary>A photo, or a video whose device thumbnail stands in for it, as the Windows app's photo preview.</summary>
    private static bool IsPhotoCandidate(FileClassBase file)
    {
        if (!ThumbnailLoader.IsEnabled)
            return false;

        if (AdbExplorerConst.COMMON_PHOTO_EXT.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
            return true;

        var mimeType = MimeIcons.System.MimeTypeOf(file.FullName);
        if (mimeType.StartsWith("image/", StringComparison.Ordinal))
            return true;

        return CoreData.Settings.MovieThumbsEnabled && mimeType.StartsWith("video/", StringComparison.Ordinal);
    }

    /// <summary>An image or video by its type, beyond the common photo extensions.</summary>
    private static bool IsMediaFile(FileClassBase file)
    {
        if (AdbExplorerConst.COMMON_PHOTO_EXT.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
            return true;

        var mimeType = MimeIcons.System.MimeTypeOf(file.FullName);

        return mimeType.StartsWith("image/", StringComparison.Ordinal)
            || mimeType.StartsWith("video/", StringComparison.Ordinal);
    }

    /// <summary>Small files that aren't media, packages, archives or PDFs; media would be pulled only to be discarded.</summary>
    private static bool IsTextCandidate(FileClassBase file)
    {
        if (IsMediaFile(file)
            || file.IsApk
            || ArchiveFormats.GetFamily(file.FullName) is not ArchiveFamily.None
            || file.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return false;

        var size = file.ShellLsSize ?? file.Size;

        return size / 1000 < CoreData.Settings.MaxPreviewFileSize;
    }

    private async Task LoadTextAsync(LogicalDeviceViewModel device, FileClassBase file, CancellationToken token)
    {
        using var stream = await Task.Run(() => DeviceFileContent.ReadAsync(device, file.FullPath, token), token);
        if (stream is null || token.IsCancellationRequested)
            return;

        var bytes = stream.ToArray();

        // A NUL byte means binary content (raw PCM in a .wav, say), which isn't previewed as text
        if (Array.IndexOf(bytes, (byte)0) >= 0)
            return;

        _previewBytes = bytes;
        ApplyPreviewContent();
        Preview = PreviewKind.Text;
    }

    private void ApplyPreviewContent()
    {
        if (_previewBytes is null)
            return;

        if (SelectedSyntax.IsHex)
            EditorText = HexText.Format(_previewBytes);
        else
            EditorText = DecodeText(_previewBytes);

        HasUnsavedChanges = false;
    }

    private static string DecodeText(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Hex is shown read-only for now; switching keeps unsaved text by re-reading it as bytes.</summary>
    partial void OnSelectedSyntaxChanged(PreviewSyntax? oldValue, PreviewSyntax newValue)
    {
        if (oldValue is null || oldValue.IsHex == newValue.IsHex || _previewBytes is null)
            return;

        if (HasUnsavedChanges && !oldValue.IsHex && GetEditorText?.Invoke() is { } text)
            _previewBytes = Encoding.UTF8.GetBytes(text);

        ApplyPreviewContent();
    }

    public bool IsEditorLocked => IsEditorReadOnly || SelectedSyntax.IsHex;

    partial void OnIsEditorReadOnlyChanged(bool value) => OnPropertyChanged(nameof(IsEditorLocked));

    partial void OnSelectedSyntaxChanged(PreviewSyntax value) => OnPropertyChanged(nameof(IsEditorLocked));

    private bool CanSave() => HasUnsavedChanges && !IsEditorLocked;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (_previewFile is not { } file || _context?.Device is not { } device || GetEditorText?.Invoke() is not { } text)
            return;

        var bytes = Encoding.UTF8.GetBytes(text);
        try
        {
            using var stream = new MemoryStream(bytes);
            await Task.Run(() => DeviceFileContent.WriteAsync(device, file.FullPath, file.Permissions, stream));
        }
        catch (Exception e)
        {
            if (Prompts() is { } prompts)
                await prompts.ShowMessageAsync(Strings.Resources.S_WRITE_FILE_ERROR_TITLE, e.Message);

            return;
        }

        if (!ReferenceEquals(_previewFile, file))
            return;

        _previewBytes = bytes;
        HasUnsavedChanges = false;
        SavedText?.Invoke(text);

        file.ModifiedTime = DateTime.Now;
        file.ShellLsSize = bytes.Length;
        file.Size = bytes.Length;
    }

    /// <summary>Tells the editor its text is now the saved one.</summary>
    public Action<string>? SavedText { get; set; }

    #endregion
}

/// <summary>Converters for the details pane's bindings.</summary>
public static class DetailsPaneConverters
{
    /// <summary>A path or number stays left to right in a right-to-left UI.</summary>
    public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, object?> LtrFlow =
        new(isLtr => isLtr ? Avalonia.Media.FlowDirection.LeftToRight : Avalonia.AvaloniaProperty.UnsetValue);

    /// <summary>Whether the preview shows the kind named by the parameter.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter IsKind =
        new Avalonia.Data.Converters.FuncValueConverter<PreviewKind, string, bool>((kind, name) => kind.ToString() == name);

    /// <summary>Hides without collapsing, as WPF's Hidden, so a message appearing doesn't move what's below it.</summary>
    public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, double> VisibleOpacity = new(visible => visible ? 1 : 0);
}

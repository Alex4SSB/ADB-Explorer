using System.Globalization;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Avalonia.Data.Converters;
using Avalonia.Controls;
using DriveType = ADB_Explorer.Models.AbstractDrive.DriveType;

namespace ADB_Explorer.AvaloniaUI.Models;

public enum FileKind
{
    Folder,
    Link,
    File,
}

public enum SortColumn
{
    Name,
    Modified,
    Type,
    Size,
}

/// <summary>One segment of the breadcrumb bar; an empty path is the drives view.</summary>
/// <param name="IsPage">An app page (Settings, Devices...), shown as the box's only crumb, as in the Windows app.</param>
public sealed record Crumb(string Name, string Path, bool IsPage = false);

public sealed record FileItem(string Name, string FullPath, FileKind Kind, AbstractFile.FileType Type, long? Size, DateTime? Modified)
{
    public static FileItem From(FileStat stat)
    {
        FileKind kind;
        if (stat.IsLink)
            kind = FileKind.Link;
        else if (stat.Type is AbstractFile.FileType.Folder)
            kind = FileKind.Folder;
        else
            kind = FileKind.File;

        return new(stat.FullName, stat.FullPath, kind, stat.Type, stat.Size, stat.ModifiedTime);
    }

    public static FileItem From(FileClassBase file)
    {
        FileKind kind;
        if (file.IsLink)
            kind = FileKind.Link;
        else if (file.Type is AbstractFile.FileType.Folder)
            kind = FileKind.Folder;
        else
            kind = FileKind.File;

        return new(file.FullName, file.FullPath, kind, file.Type, file.Size, file.ModifiedTime) { File = file };
    }

    /// <summary>The name as listed: a file's extension only with Show extensions on, as the Windows app's DisplayName.</summary>
    public string DisplayName => Package is null ? new FilePath(FullPath, Name, Type).DisplayName : Name;

    /// <summary>The extension a typed name gets back while extensions are hidden, as the Windows app's rename.</summary>
    public string HiddenExtension
    {
        get
        {
            if (CoreData.Settings.ShowExtensions || Package is not null)
                return "";

            var path = new FilePath(FullPath, Name, Type);

            return path.IsRegularFile ? path.Extension : "";
        }
    }

    /// <summary>An Apps drive row: its name is the app's, its path the package id, its file the installed APK.</summary>
    public static FileItem From(PackageBase package)
    {
        // Named after the app, as in the Windows app: on the device each one's is base.apk
        var apk = new FileClassBase(package.Name + ".apk", package.Path, AbstractFile.FileType.File);

        return new(package.DisplayName, package.Name, FileKind.File, AbstractFile.FileType.File, null, null) { File = apk, Package = package };
    }

    /// <summary>What copying or dragging an app takes: its installed APK. Files are themselves.</summary>
    public FileItem AsFile() => Package is not null && File is { } apk ? From(apk) : this;

    /// <summary>The app an Apps drive row shows; null for files.</summary>
    public PackageBase? Package { get; init; }

    /// <summary>A search result's folder, shown under its name; null outside search results.</summary>
    public string? SearchFolder { get; init; }

    /// <summary>The listed file this row shows, which the shared file action rules read.</summary>
    public FileClassBase? File { get; init; }

    /// <summary>In the recycle bin: where the item was deleted from. Its name is then the original one.</summary>
    public TrashIndexer? TrashIndex { get; init; }

    /// <summary>A new folder or file being named inline; it's created on the device once the name is committed.</summary>
    public bool IsTemp { get; init; }

    /// <summary>Whether the name is being edited inline. A reference, so copies made with <c>with</c> share it.</summary>
    public RenameState Rename { get; init; } = new();

    /// <summary>Whether the item waits for a paste, shared by copies made with <c>with</c>.</summary>
    public ClipboardMark Clipboard { get; init; } = new();

    /// <summary>The row's thumbnail in the Content and icon views, shared by copies made with <c>with</c>.</summary>
    public ThumbnailSlot Thumb { get; init; } = new();

    /// <summary>Folders, and links that may point at one; copied and merged with what is in them.</summary>
    public bool IsFolderLike => Kind is FileKind.Folder or FileKind.Link;

    /// <summary>A folder or a link known to point at one, which opening lists; not a link to a file or a broken one.</summary>
    public bool IsDirectory => Type is AbstractFile.FileType.Folder;

    /// <summary>The icon theme's icon for this item, as Linux file managers show it.</summary>
    public Control? Icon => FileIcons.For(this);

    /// <summary>Sizes show for files only, as in the Windows app.</summary>
    public string SizeText => Package?.VersionText ?? (Type is AbstractFile.FileType.File && Size is long size ? UnitFormatter.BytesToSize(size, true) : "");

    /// <summary>The date column; an app's package type, the Windows app's second Apps column.</summary>
    public string ModifiedText => Package is { } package
        ? $"{package.Type}"
        : TabularDateFormatter.Format(Modified, CoreData.Settings.ActualFormatCulture);

    /// <summary>The Content view's "Type: …" line; an app's own line as it is.</summary>
    public string ContentTypeText => Package is null ? Labeled(Strings.Resources.S_COLUMN_TYPE, TypeName) : TypeName;

    /// <summary>The Content view's "Date modified: …" line; an app's own line as it is.</summary>
    public string ContentModifiedText => Package is null ? Labeled(Strings.Resources.S_COLUMN_DATE_MODIFIED, ModifiedText) : ModifiedText;

    /// <summary>The Content view's "Size: …" line; an app's own line as it is.</summary>
    public string ContentSizeText => Package is null ? Labeled(Strings.Resources.S_COLUMN_SIZE, SizeText) : SizeText;

    /// <summary>The icon view's tooltip, as the Windows app's: an app's name only.</summary>
    private string GetIconTooltip(ThumbnailInfo? thumbnail)
        => File is null || Package is not null
            ? DisplayName
            : FileTooltip.Build(File, DisplayName, Labeled(Strings.Resources.S_COLUMN_TYPE, TypeName), SizeText, ModifiedText, thumbnail);

    /// <summary>(item, its thumbnail's data) to <see cref="GetIconTooltip"/>, which grows once the thumbnail loads.</summary>
    public static readonly IMultiValueConverter IconTooltip = new FuncMultiValueConverter<object?, string?>(values =>
    {
        object?[] parts = [.. values];

        return parts is [FileItem item, ..] ? item.GetIconTooltip(parts.ElementAtOrDefault(1) as ThumbnailInfo?) : null;
    });

    /// <summary>"Label: value", or nothing without a value, as the Windows app's FormatLabeledValue.</summary>
    private static string Labeled(string label, string value) => string.IsNullOrEmpty(value) ? "" : $"{label}: {value}";

    /// <summary>The Type column in the system's words: shared-mime-info descriptions, and GNOME Files' link wording.</summary>
    public string TypeName => _typeName ??= Package is { } package ? $"{package.Uid}" : GetTypeName();

    private string? _typeName;

    private string GetTypeName()
    {
        var type = Type switch
        {
            AbstractFile.FileType.File => GetFileTypeName(),
            AbstractFile.FileType.Unknown => "",
            _ => SystemDescription(InodeMimeType(Type)) ?? AbstractFile.GetFileTypeName(Type),
        };

        if (Type is AbstractFile.FileType.BrokenLink)
            return FileManagerText("Link (broken)") ?? type;

        if (Kind is not FileKind.Link)
            return type;

        if (string.IsNullOrEmpty(type))
            return Strings.Resources.S_FILE_TYPE_LINK;

        if (FileManagerText("Link to %s") is { } linkTo && linkTo.Contains("%s"))
            return linkTo.Replace("%s", type);

        return string.Format(Strings.Resources.S_KNOWN_TYPE_LINK, type);
    }

    /// <summary>GNOME Files' wording in the UI language, when it's the file manager; null otherwise.</summary>
    private static string? FileManagerText(string msgid)
    {
        var fileManager = Platform.Linux.FileManagerNameLookup.Current;

        return fileManager.IsNautilus ? fileManager.GetText(msgid, CoreData.Settings.ActualFormatCulture) : null;
    }

    private string GetFileTypeName()
    {
        var extension = Path.GetExtension(Name);

        // A dot file such as ".nomedia" has no extension
        if (extension.Length < 2 || extension.Length == Name.Length)
            return Strings.Resources.S_MENU_FILE;

        var mimeType = Platform.Linux.MimeIcons.System.MimeTypeOf(Name);
        if (mimeType != Platform.Linux.MimeIcons.FallbackMimeType && SystemDescription(mimeType) is { } description)
            return description;

        return $"{extension[1..].ToUpperInvariant()} {Strings.Resources.S_MENU_FILE}";
    }

    /// <summary>The system's (translated) description of a MIME type, as file managers show it.</summary>
    private static string? SystemDescription(string? mimeType)
    {
        if (mimeType is null)
            return null;

        var description = Platform.Linux.MimeIcons.System.Description(mimeType, CoreData.Settings.ActualFormatCulture);

        return string.IsNullOrEmpty(description) ? null : description;
    }

    /// <summary>shared-mime-info's types for things that aren't regular files; broken links keep the app's wording.</summary>
    private static string? InodeMimeType(AbstractFile.FileType type) => type switch
    {
        AbstractFile.FileType.Folder => "inode/directory",
        AbstractFile.FileType.BlockDevice => "inode/blockdevice",
        AbstractFile.FileType.CharDevice => "inode/chardevice",
        AbstractFile.FileType.FIFO => "inode/fifo",
        AbstractFile.FileType.Socket => "inode/socket",
        _ => null,
    };
}

/// <summary>How a row shows that it's cut or copied, as the Windows app's CutState.</summary>
public sealed partial class ClipboardMark : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial NodeCutState State { get; set; }
}

/// <summary>A row's inline rename, as the Windows app's edit mode.</summary>
public sealed partial class RenameState : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial bool IsActive { get; set; }
}

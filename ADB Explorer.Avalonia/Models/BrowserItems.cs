using System.Globalization;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using Avalonia.Data.Converters;
using FluentAvalonia.UI.Controls;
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
    Size,
    Modified,
}

/// <summary>One segment of the breadcrumb bar; an empty path is the drives view.</summary>
public sealed record Crumb(string Name, string Path);

public sealed record FileItem(string Name, string FullPath, FileKind Kind, long? Size, DateTime? Modified)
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

        return new(stat.FullName, stat.FullPath, kind, stat.Size, stat.ModifiedTime);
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

        return new(file.FullName, file.FullPath, kind, file.Size, file.ModifiedTime);
    }

    /// <summary>Folders, and links that may point at one (/sdcard is a link); opening them lists them.</summary>
    public bool IsFolderLike => Kind is FileKind.Folder or FileKind.Link;

    public FASymbol Icon => Kind switch
    {
        FileKind.Folder => FASymbol.Folder,
        FileKind.Link => FASymbol.FolderLink,
        _ => FASymbol.Document,
    };

    public string SizeText => Kind is FileKind.File && Size is long size ? UnitFormatter.BytesToSize(size) : "";

    public string ModifiedText => Modified is DateTime time && time.Year > 1970 ? time.ToString("g", CultureInfo.CurrentCulture) : "";
}

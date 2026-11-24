using System.Globalization;
using AdvancedSharpAdbClient.Models;
using FluentAvalonia.UI.Controls;

namespace ADB_Explorer.AvaloniaUI.Models;

public enum FileKind
{
    Folder,
    Link,
    File,
}

public sealed record DeviceItem(DeviceData Data)
{
    public string Name => string.IsNullOrEmpty(Data.Model) ? Data.Serial : Data.Model.Replace('_', ' ');

    public override string ToString() => Name;
}

public sealed record FileItem(string Name, string FullPath, FileKind Kind, long Size, DateTimeOffset Modified)
{
    /// <summary>Folders, and links that may point at one (/sdcard is a link); opening them lists them.</summary>
    public bool IsFolderLike => Kind is FileKind.Folder or FileKind.Link;

    public FASymbol Icon => Kind switch
    {
        FileKind.Folder => FASymbol.Folder,
        FileKind.Link => FASymbol.FolderLink,
        _ => FASymbol.Document,
    };

    public string SizeText => Kind is FileKind.File ? FormatSize(Size) : "";

    public string ModifiedText => Modified.ToUnixTimeSeconds() <= 0 ? "" : Modified.LocalDateTime.ToString("g", CultureInfo.CurrentCulture);

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = unit == 0 ? "0" : "0.#";

        return $"{value.ToString(format, CultureInfo.CurrentCulture)} {units[unit]}";
    }
}

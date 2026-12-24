using ADB_Explorer.Models;
using ADB_Explorer.Services;

namespace ADB_Explorer.Helpers;

/// <summary>The icon view's tooltip: a file's name and what the view itself doesn't show, more for pictures and videos.</summary>
public static class FileTooltip
{
    /// <param name="typeText">The type with its label, as each app words and orders it.</param>
    /// <param name="thumbnail">The data of the thumbnail shown; null while the file shows its type's icon.</param>
    public static string Build(FileClassBase file, string displayName, string typeText, string sizeText, string modifiedText, ThumbnailInfo? thumbnail)
    {
        List<string> lines = [displayName];

        if (thumbnail is { } info)
            AddMedia(lines, info, typeText, sizeText);
        else if (file.IsLink)
            AddLink(lines, file);
        else
            AddFile(lines, file, typeText, sizeText, modifiedText);

        return string.Join('\n', lines);
    }

    private static void AddMedia(List<string> lines, ThumbnailInfo info, string typeText, string sizeText)
    {
        lines.Add(typeText);

        if (info.Type is MediaType.images && info.Resolution is not null)
            lines.Add($"{Strings.Resources.S_PICTURE_DIMENSIONS}: {info.ResolutionString}");

        lines.Add($"{Strings.Resources.S_COLUMN_SIZE}: {sizeText}");

        if (info.Type is MediaType.video && info.Duration is not null)
            lines.Add($"{Strings.Resources.S_VIDEO_DURATION}: {info.DurationString}");
    }

    private static void AddLink(List<string> lines, FileClassBase file)
    {
        if (string.IsNullOrEmpty(file.LinkTarget))
            return;

        var type = file.Type is AbstractFile.FileType.BrokenLink
            ? Strings.Resources.S_FILE_BROKEN_LINK
            : Strings.Resources.S_FILE_TYPE_LINK;

        lines.Add($"{type} \u2192 {file.LinkTarget}");
    }

    private static void AddFile(List<string> lines, FileClassBase file, string typeText, string sizeText, string modifiedText)
    {
        if (file.Type is not AbstractFile.FileType.Folder)
        {
            if (file.Type is not AbstractFile.FileType.Unknown)
                lines.Add(typeText);

            if (file.Size is not null)
                lines.Add($"{Strings.Resources.S_COLUMN_SIZE}: {sizeText}");
        }

        if (file.ModifiedTime is not null)
            lines.Add($"{Strings.Resources.S_COLUMN_DATE_MODIFIED}: {modifiedText}");
    }
}

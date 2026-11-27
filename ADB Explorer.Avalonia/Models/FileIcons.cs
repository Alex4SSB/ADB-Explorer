using ADB_Explorer.Models;
﻿using ADB_Explorer.Platform.Linux;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ADB_Explorer.AvaloniaUI.Models;

/// <summary>File list icons from the icon theme, by the file's MIME type as the system associates it.</summary>
public static class FileIcons
{
    public const double IconSize = 20;

    private const double EmblemSize = 10;

    private const double EmblemPlateSize = 12;

    private const int FolderArtworkPixels = 48;

    public static Control? For(FileItem item)
    {
        var names = IconNames(item);
        var image = names[0].StartsWith("folder", StringComparison.Ordinal)
            ? DriveVisuals.CreateThemeImage(IconSize, FolderArtworkPixels, names)
            : DriveVisuals.CreateThemeImage(IconSize, names);

        Control icon = (Control?)image ?? new Border { Width = IconSize, Height = IconSize };
        if (item.Kind is not FileKind.Link || item.Type is AbstractFile.FileType.BrokenLink)
            return icon;

        var grid = new Grid { Width = IconSize, Height = IconSize };
        grid.Children.Add(icon);

        if (DriveVisuals.CreateThemeImage(EmblemSize, "emblem-symbolic-link") is { } emblem)
        {
            // A plate in the list's color cuts the emblem out of the icon; Yaru's orange emblem vanishes on its orange folder
            var plate = new Border
            {
                Width = EmblemPlateSize,
                Height = EmblemPlateSize,
                CornerRadius = new CornerRadius(EmblemPlateSize / 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -1, -1),
                Child = emblem,
            };
            plate.Bind(Border.BackgroundProperty, plate.GetResourceObservable("AppContentBackground"));
            grid.Children.Add(plate);
        }

        return grid;
    }

    /// <summary>
    /// Folders get the theme's (special) folder icons; files their MIME type's icons. A link whose
    /// name has no known type is drawn as a folder, since most links on Android are folders.
    /// </summary>
    public static string[] IconNames(FileItem item)
    {
        // Like the Windows app's broken link icon, it replaces the item's own icon
        if (item.Type is AbstractFile.FileType.BrokenLink)
            return ["inode-symlink", "emblem-symbolic-link", "text-x-generic"];

        if (item.Type is AbstractFile.FileType.Folder)
            return TreeIcons.FolderIconNames(item.Name, item.FullPath, null);

        var mimeIcons = MimeIcons.System;
        var mimeType = mimeIcons.MimeTypeOf(item.Name);
        if (item.Kind is FileKind.Link && mimeType == MimeIcons.FallbackMimeType)
            return TreeIcons.FolderIconNames(item.Name, item.FullPath, null);

        return mimeIcons.IconNamesForType(mimeType);
    }
}

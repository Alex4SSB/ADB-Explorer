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

    public static Control? For(FileItem item) => For(item, IconSize);

    /// <summary>The item's theme icon at <paramref name="size"/>, as the Content and icon views show it.</summary>
    public static Control For(FileItem item, double size)
    {
        if (item.Package is { } package)
            return new Controls.PackageIconView(package, size);

        if (ApkFileIcons.IsApk(item))
            return ApkFileIcons.For(item, size);

        var names = IconNames(item);
        var image = names[0].StartsWith("folder", StringComparison.Ordinal)
            ? DriveVisuals.CreateThemeImage(size, FolderArtworkPixels, names)
            : DriveVisuals.CreateThemeImage(size, names);

        Control icon = (Control?)image ?? new Border { Width = size, Height = size };
        if (item.Kind is not FileKind.Link || item.Type is AbstractFile.FileType.BrokenLink)
            return icon;

        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(icon);

        // The link emblem grows with the icon, keeping its share of it
        var scale = size / IconSize;
        var plateSize = EmblemPlateSize * scale;

        if (DriveVisuals.CreateThemeImage(EmblemSize * scale, "emblem-symbolic-link") is { } emblem)
        {
            // A plate in the list's color cuts the emblem out of the icon; Yaru's orange emblem vanishes on its orange folder
            var plate = new Border
            {
                Width = plateSize,
                Height = plateSize,
                CornerRadius = new CornerRadius(plateSize / 2),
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
    /// The icon of the app that opens the item's type, which marks video thumbnails as the Windows app does;
    /// the type's own icon when no app or icon is set.
    /// </summary>
    public static Control DefaultAppIcon(FileItem item, double size)
    {
        if (DefaultAppIcons.Current.IconFor(MimeIcons.System.MimeTypeOf(item.Name)) is { } icon)
        {
            // Icon= is a theme name, or an absolute path to the picture
            var image = Path.IsPathRooted(icon)
                ? DriveVisuals.CreateFileImage(size, icon)
                : DriveVisuals.CreateThemeImage(size, icon);

            if (image is not null)
                return image;
        }

        return For(item, size);
    }

    /// <summary>
    /// Folders get the theme's (special) folder icons; files their MIME type's icons. A link whose
    /// name has no known type is drawn as a folder, since most links on Android are folders.
    /// </summary>
    public static string[] IconNames(FileItem item)
    {
        if (item.Package is not null)
            return ["application-vnd.android.package-archive", "application-x-executable"];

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

using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.Helpers;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Platform.Linux;
using ADB_Explorer.ViewModels;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using DriveType = ADB_Explorer.Models.AbstractDrive.DriveType;

namespace ADB_Explorer.AvaloniaUI.Models;

/// <summary>Navigation tree icons at the Windows app's 16 px: theme icons for devices, drives and folders.</summary>
public static class TreeIcons
{
    public const double IconSize = 16;

    private const int FolderArtworkPixels = 48;

    public static readonly FuncValueConverter<NavigationTreeNode?, Control?> Converter = new(For);

    /// <summary>A device that can't be opened yet.</summary>
    public static readonly FuncValueConverter<ADB_Explorer.Models.DeviceStatus, bool> IsLocked = new(status => status is ADB_Explorer.Models.DeviceStatus.Locked);

    public static Control? For(NavigationTreeNode? node)
    {
        if (node is null)
            return null;

        if (node.IsSavedLocation)
        {
            var star = new AppIconView { Icon = AppIcon.StarFilled, Size = 14 };
            star.Bind(AppIconView.ForegroundProperty, star.GetResourceObservable("AccentFillColorDefaultBrush"));

            return star;
        }

        // A drive whose type isn't known yet gets the plain disk, as in the Windows tree
        if (node.Drive is { } drive)
        {
            var type = drive.Type is DriveType.Unknown ? DriveType.Internal : drive.Type;

            return DriveVisuals.CreateIcon(type, drive.IsTrashEmpty, IconSize);
        }

        if (node.Device is not null)
            return DriveVisuals.CreateThemeImage(IconSize, "phone");

        // Yaru's 16 px folders drop the special folders' emblems, so read the 24 px (@2x) artwork
        return DriveVisuals.CreateThemeImage(IconSize, FolderArtworkPixels, FolderIconNames(node.DisplayName, node.Path, node.OwnerDevice));
    }

    /// <summary>A folder's theme icon names, special folder first; the same folders the Windows app marks.</summary>
    public static string[] FolderIconNames(string? name, string? path, LogicalDeviceViewModel? device)
    {
        var special = SpecialFolders.Kind(name, path, device) switch
        {
            SpecialFolderKind.Music => "folder-music",
            SpecialFolderKind.Documents => "folder-documents",
            SpecialFolderKind.Downloads => "folder-download",
            SpecialFolderKind.Videos => "folder-videos",
            SpecialFolderKind.Pictures or SpecialFolderKind.Gallery => "folder-pictures",
            _ => null,
        };

        return special is null ? ["folder"] : [special, "folder"];
    }
}

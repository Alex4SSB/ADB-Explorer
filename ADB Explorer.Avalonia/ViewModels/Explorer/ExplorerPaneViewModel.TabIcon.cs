using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Models;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using Avalonia.Controls;
using DriveType = ADB_Explorer.Models.AbstractDrive.DriveType;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The tab's icon, as the Windows app's TabIcon: whatever the tree or a page shows for the tab's location.</summary>
public sealed partial class ExplorerPaneViewModel
{
    private const double TabIconSize = 16;

    /// <summary>A new control on each read, as one can't have two parents.</summary>
    public Control? TabIcon => IconOf(ShownLocation);

    /// <summary>A location's icon, as the tab and the history menu show it.</summary>
    public Control? IconOf(AdbLocation? location)
    {
        if (location is null || location.Location is Navigation.SpecialLocation.DriveView)
            return DriveVisuals.CreateThemeImage(TabIconSize, "phone");

        if (location.IsPage)
            return PageIcon(location.Location);

        if (location.Location is Navigation.SpecialLocation.SearchMode)
            return new AppIconView { Icon = AppIcon.Search, Size = TabIconSize };

        if (location.Location is Navigation.SpecialLocation.PackageDrive)
            return DriveVisuals.CreateIcon(DriveType.Package, trashEmpty: false, TabIconSize);

        if (location.Path == AdbExplorerConst.RECYCLE_PATH)
            return DriveVisuals.CreateIcon(DriveType.Trash, Drives.FirstOrDefault(d => d.Type is DriveType.Trash)?.IsTrashEmpty ?? true, TabIconSize);

        // A tab waiting to open has only its device's drives
        IEnumerable<DriveViewModel> drives = SelectedDevice is null ? EffectiveDevice?.Drives ?? [] : Drives;
        if (drives.FirstOrDefault(d => d.Path == location.Path) is { } drive)
        {
            var type = drive.Type is DriveType.Unknown ? DriveType.Internal : drive.Type;

            return DriveVisuals.CreateIcon(type, drive.IsTrashEmpty, TabIconSize);
        }

        var name = location.Path[(location.Path.TrimEnd('/').LastIndexOf('/') + 1)..];

        return DriveVisuals.CreateThemeImage(TabIconSize, 48, TreeIcons.FolderIconNames(name, location.Path, SelectedDevice));
    }

    private static Control? PageIcon(Navigation.SpecialLocation page)
    {
        if (!AdbLocation.PageIcons.TryGetValue(page, out var icon))
            return null;

        return new AppIconView { Icon = icon, Size = TabIconSize };
    }
}

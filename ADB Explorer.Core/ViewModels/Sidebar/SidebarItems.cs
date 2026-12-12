using ADB_Explorer.Models.Icons;

namespace ADB_Explorer.ViewModels;

public enum SidebarItemKind
{
    Page,

    /// <summary>Stands in for the collapsed pages.</summary>
    More,

    Separator,
}

/// <summary>One entry below the navigation tree: an app page, the "More" stand-in, or a separator.</summary>
public partial class SidebarItem(SidebarItemKind kind, string title = "", AppIcon? icon = null, Navigation.SpecialLocation page = Navigation.SpecialLocation.None, VectorIcon? vectorIcon = null) : ObservableObject
{
    public SidebarItemKind Kind { get; } = kind;

    public string Title { get; } = title;

    /// <summary>The item's icon; <see langword="null"/> for one drawn from <see cref="VectorIcon"/>.</summary>
    public AppIcon? Icon { get; } = icon;

    /// <summary>A path icon with no font glyph: the Log page's.</summary>
    public VectorIcon? VectorIcon { get; } = vectorIcon;

    /// <summary>The page the item opens, or <see cref="Navigation.SpecialLocation.None"/>.</summary>
    public Navigation.SpecialLocation Page { get; } = page;

    [ObservableProperty]
    public partial bool IsShown { get; set; } = true;
}

/// <summary>
/// The sidebar's items below the tree, which a sidebar binds to. On the Explorer page the pages collapse
/// into "More", leaving the tree the room, unless the pointer is over them.
/// </summary>
public class SidebarItems
{
    public SidebarItem Devices { get; } = new(SidebarItemKind.Page, Strings.Resources.S_BUTTON_DEVICES, AppIcon.PhoneTablet, Navigation.SpecialLocation.Devices);

    public SidebarItem Terminal { get; } = new(SidebarItemKind.Page, Strings.Resources.S_TERMINAL, AppIcon.Console, Navigation.SpecialLocation.Terminal);

    public SidebarItem Operations { get; } = new(SidebarItemKind.Page, Strings.Resources.S_ACTION_OPERATION_PLURAL, AppIcon.ClipboardTasks, Navigation.SpecialLocation.Operations);

    public SidebarItem Log { get; } = new(SidebarItemKind.Page, Strings.Resources.S_BUTTON_LOG, page: Navigation.SpecialLocation.Log, vectorIcon: VectorIcons.TextBulletListSquare);

    public SidebarItem More { get; } = new(SidebarItemKind.More, Strings.Resources.S_MENU_MORE, AppIcon.More);

    /// <summary>Sets Settings apart from the pages above it; hidden together with them.</summary>
    public SidebarItem SettingsSeparator { get; } = new(SidebarItemKind.Separator);

    public SidebarItem Settings { get; } = new(SidebarItemKind.Page, Strings.Resources.S_SETTINGS_TITLE, AppIcon.Settings, Navigation.SpecialLocation.Settings);

    /// <summary>All items, top to bottom.</summary>
    public IReadOnlyList<SidebarItem> FooterItems { get; }

    /// <summary>The pages that collapse into "More"; Settings stays below them.</summary>
    public IReadOnlyList<SidebarItem> DrawerItems { get; }

    public IReadOnlyList<SidebarItem> SettingsItems { get; }

    public SidebarItems()
    {
        DrawerItems = [Devices, Terminal, Operations, Log, More];
        SettingsItems = [SettingsSeparator, Settings];
        FooterItems = [.. DrawerItems, .. SettingsItems];
    }

    /// <summary>Sets which items show. Pages need a working adb (<paramref name="navigationEnabled"/>).</summary>
    public void Update(bool navigationEnabled, bool isExplorerPage, bool isFooterHovered)
    {
        var expanded = navigationEnabled && (!isExplorerPage || isFooterHovered);

        Devices.IsShown = expanded;
        Terminal.IsShown = expanded;
        Operations.IsShown = expanded;
        Log.IsShown = expanded && CoreData.Settings.EnableLog;
        More.IsShown = navigationEnabled && !expanded;
        SettingsSeparator.IsShown = navigationEnabled;
    }
}

using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>The page shown; <see cref="Navigation.SpecialLocation.None"/> is the explorer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExplorerPage), nameof(IsSettingsPage), nameof(IsPlaceholderPage), nameof(ActivePageTitle))]
    public partial Navigation.SpecialLocation ActivePage { get; set; } = Navigation.SpecialLocation.None;

    public bool IsExplorerPage => ActivePage is Navigation.SpecialLocation.None;

    public bool IsSettingsPage => ActivePage is Navigation.SpecialLocation.Settings;

    /// <summary>Pages with no view here yet, which show their title instead.</summary>
    public bool IsPlaceholderPage => !IsExplorerPage && !IsSettingsPage;

    private SettingsPageViewModel? _settingsPage;

    /// <summary>Created on first use, after the window can show pickers.</summary>
    public SettingsPageViewModel SettingsPage => _settingsPage ??= new(PickPathAsync);

    private Task<string?> PickPathAsync(string title, bool file)
        => Prompts?.PickPathAsync(title, file) ?? Task.FromResult<string?>(null);

    public string ActivePageTitle => Sidebar.FooterItems.FirstOrDefault(i => i.Page == ActivePage)?.Title ?? "";

    private bool _isFooterHovered;

    /// <summary>Set while the pointer is over the pages below the tree, which expands them on the explorer page.</summary>
    public bool IsFooterHovered
    {
        get => _isFooterHovered;
        set
        {
            if (!SetProperty(ref _isFooterHovered, value))
                return;

            UpdateSidebar();
        }
    }

    partial void OnActivePageChanged(Navigation.SpecialLocation value)
    {
        UpdateSidebar();
        UpdateCrumbs();
    }

    private void UpdateSidebar() => Sidebar.Update(navigationEnabled: true, IsExplorerPage, IsFooterHovered);

    [RelayCommand]
    private void OpenSidebarItem(SidebarItem? item)
    {
        if (item is null)
            return;

        if (item.Kind is SidebarItemKind.More)
            IsFooterHovered = true;
        else if (item.Kind is SidebarItemKind.Page)
            ActivePage = item.Page;
    }

    /// <summary>Returns to the explorer, as picking a tree item does.</summary>
    public void ShowExplorer() => ActivePage = Navigation.SpecialLocation.None;
}

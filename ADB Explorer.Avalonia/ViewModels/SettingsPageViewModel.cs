using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using ADB_Explorer.Resources;
using Avalonia.Controls;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static ADB_Explorer.ViewModels.SettingsAction;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The settings page: the shared groups, one shown at a time.</summary>
public sealed partial class SettingsPageViewModel : ObservableObject
{
    public IReadOnlyList<SettingsGroup> Groups { get; }

    /// <summary>Where adb is downloaded from.</summary>
    public static Uri AdbPage { get; } = new("https://developer.android.com/tools/releases/platform-tools");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupCards))]
    public partial SettingsGroup? SelectedGroup { get; set; }

    /// <summary>The open group's cards; none while the search list shows them, as a card's icon can have one parent.</summary>
    public IReadOnlyList<AbstractSetting> GroupCards => IsSearching ? [] : SelectedGroup?.Children ?? [];

    /// <summary>The About group's first card, which the search list puts on top.</summary>
    private const string AppName = "ADB Explorer";

    /// <summary>As the Windows app's SortedView: the search button swaps the groups for one sorted list of every card.</summary>
    [ObservableProperty]
    public partial bool IsSearching { get; set; }

    // The list giving the cards up updates first, so no card is in both at once
    partial void OnIsSearchingChanged(bool value)
    {
        if (value)
        {
            OnPropertyChanged(nameof(GroupCards));
            OnPropertyChanged(nameof(SearchResults));
        }
        else
        {
            OnPropertyChanged(nameof(SearchResults));
            OnPropertyChanged(nameof(GroupCards));
        }
    }

    /// <summary>Filters the search list, as the Windows app's SettingsFilterPredicate.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchResults))]
    public partial string SearchText { get; set; } = "";

    public IReadOnlyList<AbstractSetting> SearchResults => IsSearching
        ? [.. SettingsCatalog.SortForSearch(Groups, AppName).Where(s => s.Matches(SearchText))]
        : [];

    [RelayCommand]
    private void ToggleSearch() => IsSearching ^= true;

    /// <summary>Set by Reset app settings: the settings file is deleted on exit instead of saved.</summary>
    public static bool ResetOnExit { get; private set; }

    private readonly Func<string, string, string, string?, Task<PromptChoice>> _choose;

    /// <summary>As the Windows app's: Confirm resets on the next start, Restart resets and restarts now.</summary>
    [RelayCommand]
    private async Task ResetSettingsAsync()
    {
        var choice = await _choose(Strings.Resources.S_RESET_SETTINGS_TITLE, Strings.Resources.S_RESET_SETTINGS, Strings.Resources.S_CONFIRM, Strings.Resources.S_RESTART);
        if (choice is PromptChoice.Cancel)
            return;

        ResetOnExit = true;

        if (choice is PromptChoice.Secondary)
        {
            // Deleted now: the new instance starts before this one's exit would delete it
            DeleteSettingsFile();
            AppRestart.Restart();
        }
    }

    public static void DeleteSettingsFile()
    {
        try
        {
            File.Delete(Program.SettingsPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // As the Windows app: a file that can't be deleted keeps the settings
        }
    }

    /// <summary>What's wrong with adb, shown under the settings; null when it's valid.</summary>
    [ObservableProperty]
    public partial string? AdbStatus { get; set; }

    public void ShowWorkingDirectoriesGroup() => ShowGroup(Strings.Resources.S_SETTINGS_GROUP_WORK_DIRS);

    /// <summary>Selects <paramref name="groupName"/>, leaving the sorted list if it's on.</summary>
    public void ShowGroup(string groupName)
    {
        IsSearching = false;
        SelectedGroup = Groups.FirstOrDefault(group => group.Name == groupName) ?? SelectedGroup;
    }

    /// <param name="pickFolder">Asks for a folder, or for a file when the flag is set; null when cancelled.</param>
    /// <param name="choose">Asks a question with two answers besides Cancel.</param>
    public SettingsPageViewModel(Func<string, bool, Task<string?>> pickFolder, Func<string, string, string, string?, Task<PromptChoice>> choose)
    {
        _choose = choose;
        Groups = [.. new AvaloniaSettingsCatalog(pickFolder).Build().OfType<SettingsGroup>()];
        SelectedGroup = Groups.FirstOrDefault();

        AdbStatus = AdbState.Current.StatusMessage;

        // The status changes on the thread that checked adb
        AdbState.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AdbState.StatusMessage))
                Avalonia.Threading.Dispatcher.UIThread.Post(() => AdbStatus = AdbState.Current.StatusMessage);
        };
    }

    private sealed class AvaloniaSettingsCatalog(Func<string, bool, Task<string?>> pick) : SettingsCatalog
    {
        // A new adb path kills the old server and starts the new one at once (App.StartAdb)
        protected override bool AdbPathNeedsRestart => false;

        protected override List<AbstractSetting>? AdbGroup() =>
        [
            .. base.AdbGroup()!,
            new BoolSetting(() => Settings.EnableMdns, Strings.Resources.S_SETTINGS_ENABLE_MDNS, icon: Icon(AppIcon.NetworkAdapter)),
        ];

        protected override SettingsAction? PlatformAction(ActionType type) => type switch
        {
            ActionType.ChangeDefaultPath => new(type, () => true,
                () => _ = PickInto(Strings.Resources.S_SETTINGS_DEFAULT_FOLDER, false, path => Settings.DefaultFolder = path),
                AppIcon.Edit, Strings.Resources.S_BUTTON_CHANGE),
            ActionType.ChangeAdbPath => new(type, () => true,
                () => _ = PickInto(Strings.Resources.S_SETTINGS_OVERRIDE_ADB, true, path => Settings.ManualAdbPath = path),
                AppIcon.Edit, Strings.Resources.S_BUTTON_CHANGE),
            ActionType.ResetApp => new(type, () => true, AppRestart.Restart, AppIcon.Refresh, Strings.Resources.S_RESTART_APP),
            _ => null,
        };

        /// <summary>The crash dialog's switch and notice, as in the Windows app: only in builds that can send reports.</summary>
        private List<AbstractSetting> CrashReportingSettings()
        {
            if (!ADB_Explorer.Services.CrashReportService.IsConfigured)
                return [];

            return
            [
                new BoolSetting(() => Settings.ShowMessageOnCrash, Strings.Resources.S_SETTINGS_CRASH_DIALOG, icon: Icon(AppIcon.ErrorCircle)),
                new LongDescriptionSetting(Strings.Resources.S_CRASH_REPORTING_TITLE, Strings.Resources.S_CRASH_REPORTING_NOTICE, Icon(AppIcon.ErrorCircle)),
            ];
        }

        /// <summary>Without "substitute illegal names": it replaces characters Windows forbids, and Linux forbids none a device name can hold.</summary>
        protected override List<AbstractSetting>? FileOperationsGroup()
            => [.. (base.FileOperationsGroup() ?? []).Where(s => s.Description != Strings.Resources.S_SETTINGS_SUBSTITUTE_NAMES)];

        /// <summary>The animations' switch, which only this app has.</summary>
        protected override List<AbstractSetting>? GraphicsGroup()
            => [.. base.GraphicsGroup() ?? [], new BoolSetting(() => Settings.DisableAnimation, Strings.Resources.S_SETTINGS_ANIMATION, icon: Icon(AppIcon.Play))];

        protected override AbstractSetting? AccentColorSetting()
            => new AccentColorSetting(Strings.Resources.S_SETTINGS_ACCENT_COLOR, Icon(AppIcon.PaintBrush));

        /// <summary>Path icons as shapes filling the card's icon box, in the text color, as the Windows app draws them.</summary>
        protected override object? Icon(AppIcon icon, VectorIcon? path = null)
        {
            if (path is null)
                return icon;

            return new VectorIconView { Icon = path, Size = BrandIconFactory.SettingsIconSize };
        }

        /// <summary>The donate heart, in the sponsor color of the current theme.</summary>
        private static AppIconView SponsorIcon()
        {
            var heart = new AppIconView { Icon = AppIcon.Heart, Size = BrandIconFactory.SettingsIconSize };
            heart.Bind(AppIconView.ForegroundProperty, heart.GetResourceObservable("SponsorIconBrush"));

            return heart;
        }

        private async Task PickInto(string title, bool file, Action<string> apply)
        {
            if (await pick(title, file) is { Length: > 0 } path)
                apply(path);
        }

        protected override List<AbstractSetting>? AboutGroup() =>
        [.. AboutSettings().OfType<AbstractSetting>()];

        /// <summary>The updates choice only in a portable copy: a package's updates come from its package manager.</summary>
        private IEnumerable<AbstractSetting?> AboutSettings() =>
        [
            new InfoSetting(AppName, altText: $"v{typeof(App).Assembly.GetName().Version?.ToString(3)}", fontSize: 18,
                headerAlignment: SettingHeaderAlignment.Center),
            new LinkSetting(Strings.Resources.S_DONATE, new("https://github.com/sponsors/Alex4SSB"), SponsorIcon()),
            new LinkSetting(Strings.Resources.S_APP_DATA_FOLDER, new(SettingsStore.DefaultFolder), new ComposedIconView { Icon = PlatformIcons.ItemPathMono, Size = BrandIconFactory.SettingsIconSize }),
            new LinkSetting(Strings.Resources.S_GITHUB_REPO, new("https://github.com/Alex4SSB/ADB-Explorer"), BrandIconFactory.Create(BrandIcons.GitHub)),
            new LinkSetting(Strings.Resources.S_GOTO_WEBLATE, new("https://hosted.weblate.org/engage/adb-explorer/"), BrandIconFactory.Create(BrandIcons.Weblate)),
            new LinkSetting(Strings.Resources.S_PRIVACY_POLICY, new("https://github.com/Alex4SSB/ADB-Explorer/blob/master/Privacy.md"), Icon(AppIcon.Lock)),
            new LinkSetting(Strings.Resources.S_ADB_DOWNLOAD, AdbPage, BrandIconFactory.Create(BrandIcons.AndroidHead, 16)),
            AppInstall.IsPackaged ? null : new SimpleComboSetting<AppSettingsBase.UpdatesMode>(() => Settings.CheckForUpdates, Strings.Resources.S_SETTINGS_UPDATES,
            [
                new(AppSettingsBase.UpdatesMode.Off, Strings.Resources.S_SETTINGS_INACTIVE),
                new(AppSettingsBase.UpdatesMode.Check, Strings.Resources.S_SETTINGS_UPDATES_CHECK),
            ], icon: Icon(AppIcon.Sync)),
            .. CrashReportingSettings(),
            Credits.Notices(Icon(AppIcon.Wrench)),
            .. Credits.Cards(
            [
                new(Credits.Licence.Mit, "Avalonia", new("https://github.com/AvaloniaUI/Avalonia")),
                new(Credits.Licence.Mit, "FluentAvalonia", new("https://github.com/amwx/FluentAvalonia")),
                new(Credits.Licence.Mit, "AvaloniaEdit", new("https://github.com/AvaloniaUI/AvaloniaEdit")),
                new(Credits.Licence.Mit, "Svg.Skia", new("https://github.com/wieslawsoltes/Svg.Skia")),
                new(Credits.Licence.MsPl, "SVG.NET", new("https://github.com/svg-net/SVG")),
                new(Credits.Licence.Mit, "PDFtoImage", new("https://github.com/sungaila/PDFtoImage")),
                new(Credits.Licence.Bsd3, "PDFium", new("https://pdfium.googlesource.com/pdfium/")),
            ], () => Icon(AppIcon.Wrench)),
            new LongDescriptionSetting(Strings.Resources.S_ANDROID_ICONS_TITLE,
                $"{Strings.Resources.S_ANDROID_ROBOT_LIC}\n\n{Strings.Resources.S_APK_ICON_LIC}", Icon(AppIcon.Info)),
        ];
    }
}

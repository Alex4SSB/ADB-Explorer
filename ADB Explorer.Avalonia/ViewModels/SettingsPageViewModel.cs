using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Models.Icons;
using Avalonia.Controls;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using static ADB_Explorer.ViewModels.SettingsAction;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The settings page: the shared groups, one shown at a time.</summary>
public sealed partial class SettingsPageViewModel : ObservableObject
{
    public IReadOnlyList<SettingsGroup> Groups { get; }

    /// <summary>Where adb is downloaded from.</summary>
    public static Uri AdbPage { get; } = new("https://developer.android.com/tools/releases/platform-tools");

    [ObservableProperty]
    public partial SettingsGroup? SelectedGroup { get; set; }

    /// <summary>The settings search, as the Windows app's: every group's cards, by name, filtered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching), nameof(SearchResults))]
    public partial string SearchText { get; set; } = "";

    public bool IsSearching => SearchText.Length > 0;

    public IReadOnlyList<AbstractSetting> SearchResults => IsSearching
        ? [.. Groups.SelectMany(g => g.Children).Where(s => s.Matches(SearchText)).OrderBy(s => s.Description, StringComparer.CurrentCultureIgnoreCase)]
        : [];

    /// <summary>What's wrong with adb, shown under the settings; null when it's valid.</summary>
    [ObservableProperty]
    public partial string? AdbStatus { get; set; }

    /// <param name="pickFolder">Asks for a folder, or for a file when the flag is set; null when cancelled.</param>
    public SettingsPageViewModel(Func<string, bool, Task<string?>> pickFolder)
    {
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
        [
            new InfoSetting("ADB Explorer", altText: $"v{typeof(App).Assembly.GetName().Version?.ToString(3)}", fontSize: 18,
                headerAlignment: SettingHeaderAlignment.Center),
            new LinkSetting(Strings.Resources.S_DONATE, new("https://github.com/sponsors/Alex4SSB"), SponsorIcon()),
            new LinkSetting(Strings.Resources.S_APP_DATA_FOLDER, new(SettingsStore.DefaultFolder), new ComposedIconView { Icon = PlatformIcons.ItemPathMono, Size = BrandIconFactory.SettingsIconSize }),
            new LinkSetting(Strings.Resources.S_GITHUB_REPO, new("https://github.com/Alex4SSB/ADB-Explorer"), BrandIconFactory.Create(BrandIcons.GitHub)),
            new LinkSetting(Strings.Resources.S_GOTO_WEBLATE, new("https://hosted.weblate.org/engage/adb-explorer/"), BrandIconFactory.Create(BrandIcons.Weblate)),
            new LinkSetting(Strings.Resources.S_PRIVACY_POLICY, new("https://github.com/Alex4SSB/ADB-Explorer/blob/master/Privacy.md"), Icon(AppIcon.Lock)),
            new LinkSetting(Strings.Resources.S_ADB_DOWNLOAD, AdbPage, BrandIconFactory.Create(BrandIcons.AndroidHead, 16)),
            new SimpleComboSetting<AppSettingsBase.UpdatesMode>(() => Settings.CheckForUpdates, Strings.Resources.S_SETTINGS_UPDATES,
            [
                new(AppSettingsBase.UpdatesMode.Off, Strings.Resources.S_SETTINGS_INACTIVE),
                new(AppSettingsBase.UpdatesMode.Check, Strings.Resources.S_SETTINGS_UPDATES_CHECK),
                new(AppSettingsBase.UpdatesMode.Update, Strings.Resources.S_SETTINGS_UPDATES_UPDATE),
            ], icon: Icon(AppIcon.Sync)),
            new BoolSetting(() => Settings.ShowMessageOnCrash, Strings.Resources.S_SETTINGS_CRASH_DIALOG, icon: Icon(AppIcon.ErrorCircle)),
            new LongDescriptionSetting(Strings.Resources.S_CRASH_REPORTING_TITLE, Strings.Resources.S_CRASH_REPORTING_NOTICE, Icon(AppIcon.ErrorCircle)),
            new MultiLinkSetting(Strings.Resources.S_ATTRIBUTIONS,
            [
                new("Avalonia", new("https://github.com/AvaloniaUI/Avalonia")),
                new("FluentAvalonia", new("https://github.com/amwx/FluentAvalonia")),
                new("AdvancedSharpAdb", new("https://github.com/SharpAdb/AdvancedSharpAdbClient")),
                new("CommunityToolkit.Mvvm", new("https://github.com/CommunityToolkit/dotnet")),
                new("Fluent System Icons", new("https://github.com/microsoft/fluentui-system-icons/tree/main")),
                new("Icons8", new("https://icons8.com")),
                new("Vecteezy", new("https://www.vecteezy.com/free-vector/apk")),
                new("LGPL v3", new("https://opensource.org/license/lgpl-3-0")),
                new("Apache", new("https://www.apache.org/licenses/LICENSE-2.0")),
                new(Strings.Resources.S_CC_NAME, new("https://creativecommons.org/licenses/by-sa/3.0/")),
            ], Icon(AppIcon.Wrench)),
            new LongDescriptionSetting(Strings.Resources.S_ANDROID_ICONS_TITLE,
                $"{Strings.Resources.S_ANDROID_ROBOT_LIC}\n\n{Strings.Resources.S_APK_ICON_LIC}", Icon(AppIcon.Info)),
        ];
    }
}

using ADB_Explorer.Models.Icons;
using static ADB_Explorer.ViewModels.SettingsAction;
using R = ADB_Explorer.Strings.Resources;

namespace ADB_Explorer.ViewModels;

/// <summary>
/// The settings page's groups and cards for every UI. Each group is a virtual method, so an app adds
/// its own cards (or a whole group) and draws icons its own way through <see cref="Icon"/>.
/// </summary>
public class SettingsCatalog
{
    protected static AppSettingsBase Settings => CoreData.Settings;

    /// <summary>
    /// The settings search's list: every shown card of every group, by name, after the app's own card
    /// (<paramref name="appName"/>) at the top.
    /// </summary>
    public static IEnumerable<AbstractSetting> SortForSearch(IEnumerable<AbstractGroup> groups, string appName)
    {
        var all = groups.SelectMany(group => group.Children).ToList();

        return all.Where(set => set.IsShown && set.Description != appName)
            .OrderBy(set => set.Description)
            .Prepend(all.First(s => s.Description == appName));
    }

    /// <summary>All groups, top to bottom; a group method returning <see langword="null"/> leaves its group out.</summary>
    public List<AbstractGroup> Build()
    {
        (string Name, List<AbstractSetting>? Children, AppIcon Icon, VectorIcon? Path)[] groups =
        [
            ("ADB", AdbGroup(), AppIcon.PhoneTablet, null),
            (R.S_SETTINGS_GROUP_DEVICE, DeviceGroup(), AppIcon.Phone, null),
            (R.S_FILE_OP_TOOLTIP, FileOperationsGroup(), AppIcon.ClipboardTasks, null),
            (R.S_SETTINGS_GROUP_DRIVES, DrivesGroup(), AppIcon.HardDrive, null),
            ("APK", ApkGroup(), AppIcon.Apps, VectorIcons.Box),
            (R.S_SETTINGS_GROUP_EXPLORER, ExplorerGroup(), AppIcon.FolderOpen, null),
            (R.S_SETTINGS_GROUP_ICONS, IconsGroup(), AppIcon.ImageMultiple, null),
            (R.S_SETTINGS_GROUP_WORK_DIRS, WorkDirsGroup(), AppIcon.Folder, VectorIcons.FolderBriefcase),
            (R.S_SETTINGS_GROUP_GRAPHICS, GraphicsGroup(), AppIcon.Color, null),
            (R.S_SETTINGS_GROUP_ABOUT, AboutGroup(), AppIcon.Info, null),
        ];

        return [.. groups
            .Where(g => g.Children is { Count: > 0 })
            .Select(g => new SettingsGroup(g.Name, g.Children!, Icon(g.Icon, g.Path)))];
    }

    /// <summary>
    /// The icon object a card shows: <paramref name="path"/> when given (a shape no <see cref="AppIcon"/>
    /// matches), else <paramref name="icon"/>. Each app draws both its own way.
    /// </summary>
    protected virtual object? Icon(AppIcon icon, VectorIcon? path = null) => (object?)path ?? icon;

    /// <summary>A path-picking or restart action the app provides, or <see langword="null"/> where it has none.</summary>
    protected virtual SettingsAction? PlatformAction(ActionType type) => null;

    protected SettingsAction? Action(ActionType type) => type switch
    {
        ActionType.ClearDefaultPath => new(type, () => !string.IsNullOrEmpty(Settings.DefaultFolder), () => Settings.DefaultFolder = "", AppIcon.Dismiss, R.S_BUTTON_CLEAR),
        ActionType.ClearAdbPath => new(type, () => !string.IsNullOrEmpty(Settings.ManualAdbPath), () => Settings.ManualAdbPath = "", AppIcon.Dismiss, R.S_BUTTON_CLEAR),
        _ => PlatformAction(type),
    };

    protected BaseAction[] Actions(params ActionType[] types)
        => [.. types.Select(Action).OfType<SettingsAction>()];

    /// <summary>Size unit names (B, KB, MB, GB) without the number placeholder or direction marks.</summary>
    protected static string[] SizeUnits =>
    [
        Unit(R.BYTES),
        Unit(R.KILO),
        Unit(R.MEGA),
        Unit(R.GIGA),
    ];

    private static string Unit(string format) => format.Trim('{', '}', '0', ' ', '‎', '‏');

    protected virtual List<AbstractSetting>? AdbGroup() =>
    [
        new BoolSetting(() => Settings.PollDevices, R.S_SETTINGS_POLL_DEVICES, icon: Icon(AppIcon.PhoneDesktop)),
        new BoolSetting(() => Settings.PollBattery, R.S_SETTINGS_POLL_BATTERY, icon: Icon(AppIcon.Battery)),
        new BoolSetting(() => Settings.KillAdbOnExit, R.S_SETTINGS_KILL_ADB_ON_EXIT, icon: Icon(AppIcon.DesktopOff)),
        new BoolSetting(() => Settings.EnableLog, R.S_BUTTON_LOG, icon: Icon(AppIcon.BulletList, VectorIcons.TextBulletListSquare))
            { CardAppearance = SettingCardAppearance.Caution },
    ];

    protected virtual List<AbstractSetting>? DeviceGroup() =>
    [
        new BoolSetting(() => Settings.AutoRoot, R.S_SETTINGS_AUTO_ROOT, icon: Icon(AppIcon.Admin)),
        new BoolSetting(() => Settings.SaveDevices, R.S_SETTINGS_SAVE_DEVICES, icon: Icon(AppIcon.SaveDown)),
        new BoolSetting(() => Settings.AutoOpen, R.S_SETTINGS_AUTO_OPEN, icon: Icon(AppIcon.FolderOpen)),
    ];

    protected virtual string ValidateTransfersInfo => R.S_SETTINGS_VALIDATE_TRANSFERS_INFO;

    protected virtual List<AbstractSetting>? FileOperationsGroup() =>
    [
        new BoolSetting(() => Settings.StopPollingOnSync, R.S_SETTINGS_STOP_ON_SYNC, icon: Icon(AppIcon.DisableUpdates)),
        new NumericSetting(() => Settings.MaxSimultaneousOps, R.S_SETTINGS_PARALLEL_OPERATIONS,
            AppSettingsBase.MaxSimultaneousOpsMin, AppSettingsBase.MaxSimultaneousOpsMax, icon: Icon(AppIcon.MultiSelect)),
        new NumericSetting(() => Settings.AutoRetryFailedItems, R.S_SETTINGS_AUTO_RETRY,
            0, AppSettingsBase.AutoRetryFailedItemsMax, R.S_SETTINGS_UNIT_TIMES, icon: Icon(AppIcon.Refresh)),
        new BoolSetting(() => Settings.ValidateTransfers, R.S_SETTINGS_VALIDATE_TRANSFERS, icon: Icon(AppIcon.Checkmark))
        {
            Info = ValidateTransfersInfo,
        },
        new BoolSetting(() => Settings.RescanOnPush, R.S_SETTINGS_MEDIA_RESCAN, icon: Icon(AppIcon.ImageSearch)),
        new BoolSetting(() => Settings.KeepDateModified, R.S_SETTINGS_KEEP_MODIFIED_DATE, icon: Icon(AppIcon.CalendarClock)),
        new BoolSetting(() => Settings.SubstituteIllegalNames, R.S_SETTINGS_SUBSTITUTE_NAMES, icon: Icon(AppIcon.Rename))
        {
            Info = R.S_SETTINGS_SUBSTITUTE_NAMES_INFO,
        },
    ];

    protected virtual List<AbstractSetting>? DrivesGroup() =>
    [
        new BoolSetting(() => Settings.PollDrives, R.S_SETTINGS_POLL_DRIVES, icon: Icon(AppIcon.ResetDrive)),
        new BoolSetting(() => Settings.EnableRecycle, R.S_DRIVE_TRASH, icon: Icon(AppIcon.Delete)),
        new BoolSetting(() => Settings.EnableBusyBox, R.S_SETTINGS_BUSYBOX, icon: Icon(AppIcon.Gift)),
        new BoolSetting(() => Settings.EnableEmulatorDiscovery, R.S_SETTINGS_EMULATOR_DISCOVERY, icon: Icon(AppIcon.Robot)),
    ];

    protected virtual List<AbstractSetting>? ApkGroup() =>
    [
        new BoolSetting(() => Settings.EnableApk, R.S_SETTINGS_APK, icon: Icon(AppIcon.Apps, VectorIcons.BoxCheckmark)),
        new BoolSetting(() => Settings.ShowSystemPackages, R.S_SETTINGS_SYSTEM_APPS,
            visibleProp: AbstractSetting.ExtractPropertyInfo(() => Settings.EnableApk), icon: Icon(AppIcon.Wrench, VectorIcons.BoxToolbox)),
    ];

    protected virtual List<AbstractSetting>? ExplorerGroup() =>
    [
        new BoolSetting(() => Settings.ShowExtensions, R.S_SETTINGS_SHOW_EXTENSIONS, icon: Icon(AppIcon.Rename)),
        new BoolSetting(() => Settings.ShowHiddenItems, R.S_SETTINGS_HIDDEN_ITEMS, icon: Icon(AppIcon.Preview)),
        new BoolSetting(() => Settings.SortingPerLocation, R.S_SETTINGS_SORTING_PER_LOCATION, icon: Icon(AppIcon.Sort)),
        new SimpleComboSetting<AppSettingsBase.NewTabLocationMode>(() => Settings.NewTabLocation, R.S_SETTINGS_NEW_TAB_LOCATION,
        [
            new(AppSettingsBase.NewTabLocationMode.DuplicateCurrentTab, R.S_NEW_TAB_DUPLICATE),
            new(AppSettingsBase.NewTabLocationMode.DriveView, R.S_NEW_TAB_DRIVE_VIEW),
            new(AppSettingsBase.NewTabLocationMode.NoLocation, R.S_NEW_TAB_NONE),
        ], icon: Icon(AppIcon.Add, VectorIcons.TabAdd)),
        new NumericSetting(() => Settings.MaxPreviewFileSize, R.S_SETTINGS_PREVIEW_MAX_SIZE, 0, 100000, SizeUnits[1], icon: Icon(AppIcon.ResizeImage)),
        new SimpleComboSetting<FileSizeDisplay>(() => Settings.FileSizeMode, R.S_SETTINGS_FILE_SIZE_MODE,
        [
            new(FileSizeDisplay.B, SizeUnits[0]),
            new(FileSizeDisplay.K, SizeUnits[1]),
            new(FileSizeDisplay.KM, $"{SizeUnits[1]}/{SizeUnits[2]}"),
            new(FileSizeDisplay.KMG, $"{SizeUnits[1]}/{SizeUnits[2]}/{SizeUnits[3]}"),
        ]),
        new NumericSetting(() => Settings.FileSizeDecimal, R.S_SETTINGS_FILE_SIZE_DECIMAL, 0, 9, icon: Icon(AppIcon.Dot, VectorIcons.IncreaseDecimalPlaces)),
        new BoolSetting(() => Settings.DoubleClickToPull, R.S_SETTINGS_PULL_ON_DOUBLE_CLICK,
            AbstractSetting.ExtractPropertyInfo(() => Settings.DefaultFolder), Icon(AppIcon.Touch)),
    ];

    protected virtual List<AbstractSetting>? IconsGroup()
    {
        var thumbsOn = AbstractSetting.ExtractPropertyInfo(() => Settings.ThumbsMode);

        return
        [
            new SimpleComboSetting<AppSettingsBase.ThumbnailMode>(() => Settings.ThumbsMode, R.S_SETTINGS_THUMBNAIL_MODE,
            [
                new(AppSettingsBase.ThumbnailMode.Off, R.S_SETTINGS_INACTIVE),
                new(AppSettingsBase.ThumbnailMode.IconViewOnly, R.S_SETTINGS_THUMBS_ICON_VIEW),
                new(AppSettingsBase.ThumbnailMode.OnPhotoDir, R.S_SETTINGS_THUMBS_PHOTO_DIR),
                new(AppSettingsBase.ThumbnailMode.OnConnect, R.S_SETTINGS_THUMBS_CONNECT),
            ], icon: Icon(AppIcon.ImageLine)),
            new BoolSetting(() => Settings.MovieThumbsEnabled, R.S_SETTINGS_VIDEO_THUMBNAILS, thumbsOn, Icon(AppIcon.Video)),
            new BoolSetting(() => Settings.ThumbSizePerLocation, R.S_SETTINGS_THUMB_SIZE_PER_LOCATION, thumbsOn, Icon(AppIcon.ResizeImage, VectorIcons.ResizeImage)),
            new BoolSetting(() => Settings.PersistThumbs, R.S_SETTINGS_PERSIST_THUMBS, thumbsOn, Icon(AppIcon.SaveDown)),
            new SimpleComboSetting<AppSettingsBase.ThumbnailAge>(() => Settings.ThumbsAge, R.S_SETTINGS_THUMBS_AGE,
            [
                new(AppSettingsBase.ThumbnailAge.Disabled, R.S_SETTINGS_INACTIVE),
                new(AppSettingsBase.ThumbnailAge.OneMonth, R.S_ONE_MONTH),
                new(AppSettingsBase.ThumbnailAge.OneWeek, R.S_ONE_WEEK),
                new(AppSettingsBase.ThumbnailAge.OneDay, R.S_ONE_DAY),
                new(AppSettingsBase.ThumbnailAge.OneHour, R.S_ONE_HOUR),
            ], visibleProp: thumbsOn, icon: Icon(AppIcon.Clock)),
            new NumericSetting(() => Settings.MaxCustomThumbWeight, R.S_SETTINGS_MAX_CUSTOM_THUMB_WEIGHT,
                0, 1000, SizeUnits[1], thumbsOn, Icon(AppIcon.ImageExport)),
            new BoolSetting(() => Settings.SpecialFolderIcons, R.S_SETTINGS_SPECIAL_DIR_ICONS, icon: Icon(AppIcon.FolderPerson)),
        ];
    }

    /// <summary>Whether a new adb path takes a restart; an app that swaps adb's server at once has none.</summary>
    protected virtual bool AdbPathNeedsRestart => true;

    protected virtual List<AbstractSetting>? WorkDirsGroup() =>
    [
        new SimpleComboSetting<AppSettingsBase.AdbSourceMode>(() => Settings.AdbSource, R.S_SETTINGS_ADB_SOURCE,
        [
            new(AppSettingsBase.AdbSourceMode.EnvironmentPath, R.S_ADB_SOURCE_PATH),
            new(AppSettingsBase.AdbSourceMode.CustomPath, R.S_ADB_SOURCE_CUSTOM),
        ]),
        new TextboxSetting(() => Settings.ManualAdbPath, R.S_SETTINGS_OVERRIDE_ADB,
            visibleProp: AbstractSetting.ExtractPropertyInfo(() => Settings.AdbSource),
            commands: AdbPathNeedsRestart
                ? Actions(ActionType.ChangeAdbPath, ActionType.ClearAdbPath, ActionType.ResetApp)
                : Actions(ActionType.ChangeAdbPath, ActionType.ClearAdbPath)),
        new TextboxSetting(() => Settings.DefaultFolder, R.S_SETTINGS_DEFAULT_FOLDER,
            commands: Actions(ActionType.ChangeDefaultPath, ActionType.ClearDefaultPath)),
    ];

    protected virtual List<AbstractSetting>? GraphicsGroup() =>
    [
        new ComboSetting<CultureInfo>(() => Settings.UICulture, R.S_SETTINGS_LANGUAGE, Languages.GetAvailable(),
            LanguageProgressSource(), Icon(AppIcon.Language), Actions(ActionType.ResetApp)),
        new SimpleComboSetting<AppSettingsBase.AppTheme>(() => Settings.Theme, R.S_SETTINGS_GROUP_THEME,
        [
            new(AppSettingsBase.AppTheme.Light, R.S_SETTINGS_THEME_LIGHT),
            new(AppSettingsBase.AppTheme.Dark, R.S_SETTINGS_THEME_DARK),
            new(AppSettingsBase.AppTheme.WindowsDefault, R.S_SETTINGS_THEME_DEFAULT),
        ], icon: Icon(AppIcon.Color)),
        new BoolSetting(() => Settings.UseCustomAccent, R.S_SETTINGS_CUSTOM_ACCENT, icon: Icon(AppIcon.Color)),
        .. AccentColorSetting() is { } accent ? [accent] : Array.Empty<AbstractSetting>(),
        SoftwareRenderSetting(),
    ];

    /// <summary>The accent color picker card, shown while a custom accent is on; each app draws its own picker.</summary>
    protected virtual AbstractSetting? AccentColorSetting() => null;

    protected BoolSetting SoftwareRenderSetting()
        => new(() => Settings.SwRender, R.S_SETTINGS_DISABLE_HW, icon: Icon(AppIcon.NetworkAdapter), commands: Actions(ActionType.ResetApp));

    /// <summary>The language card's "% translated" label; the Windows app keeps its own, measured on the resolved language.</summary>
    protected virtual ObservableProperty<string> LanguageProgressSource() => LanguageProgress();

    /// <summary>How much of the chosen language is translated, kept current as the language changes.</summary>
    private static ObservableProperty<string> LanguageProgress()
    {
        ObservableProperty<string> progress = new() { Value = Languages.ProgressLabel(Settings.UICulture) };
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettingsBase.UICulture))
                progress.Value = Languages.ProgressLabel(Settings.UICulture);
        };

        return progress;
    }

    protected virtual List<AbstractSetting>? AboutGroup() => null;
}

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

    /// <summary>All groups, top to bottom; a group method returning <see langword="null"/> leaves its group out.</summary>
    public List<AbstractGroup> Build()
    {
        (string Name, List<AbstractSetting>? Children, AppIcon Icon, string? Path)[] groups =
        [
            ("ADB", AdbGroup(), AppIcon.PhoneTablet, null),
            (R.S_SETTINGS_GROUP_DEVICE, DeviceGroup(), AppIcon.Phone, null),
            (R.S_FILE_OP_TOOLTIP, FileOperationsGroup(), AppIcon.ClipboardTasks, null),
            (R.S_SETTINGS_GROUP_DRIVES, DrivesGroup(), AppIcon.HardDrive, null),
            ("APK", ApkGroup(), AppIcon.Apps, "Box"),
            (R.S_SETTINGS_GROUP_EXPLORER, ExplorerGroup(), AppIcon.FolderOpen, null),
            (R.S_SETTINGS_GROUP_ICONS, IconsGroup(), AppIcon.ImageMultiple, null),
            (R.S_SETTINGS_GROUP_WORK_DIRS, WorkDirsGroup(), AppIcon.Folder, "FolderBriefcase"),
            (R.S_SETTINGS_GROUP_GRAPHICS, GraphicsGroup(), AppIcon.Color, null),
            (R.S_SETTINGS_GROUP_ABOUT, AboutGroup(), AppIcon.Info, null),
        ];

        return [.. groups
            .Where(g => g.Children is { Count: > 0 })
            .Select(g => new SettingsGroup(g.Name, g.Children!, Icon(g.Icon, g.Path)))];
    }

    /// <summary>
    /// The icon object a card shows. <paramref name="path"/> names an app-drawn shape that replaces
    /// <paramref name="icon"/> where the app has it.
    /// </summary>
    protected virtual object? Icon(AppIcon icon, string? path = null) => icon;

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
        new BoolSetting(() => Settings.EnableLog, R.S_BUTTON_LOG, icon: Icon(AppIcon.BulletList, "TextBulletListSquare"))
            { CardAppearance = SettingCardAppearance.Caution },
    ];

    protected virtual List<AbstractSetting>? DeviceGroup() =>
    [
        new BoolSetting(() => Settings.AutoRoot, R.S_SETTINGS_AUTO_ROOT, icon: Icon(AppIcon.Admin)),
        new BoolSetting(() => Settings.SaveDevices, R.S_SETTINGS_SAVE_DEVICES, icon: Icon(AppIcon.SaveDown)),
        new BoolSetting(() => Settings.AutoOpen, R.S_SETTINGS_AUTO_OPEN, icon: Icon(AppIcon.FolderOpen)),
    ];

    protected virtual List<AbstractSetting>? FileOperationsGroup() =>
    [
        new BoolSetting(() => Settings.StopPollingOnSync, R.S_SETTINGS_STOP_ON_SYNC, icon: Icon(AppIcon.DisableUpdates)),
        new NumericSetting(() => Settings.MaxSimultaneousOps, R.S_SETTINGS_PARALLEL_OPERATIONS,
            AppSettingsBase.MaxSimultaneousOpsMin, AppSettingsBase.MaxSimultaneousOpsMax, icon: Icon(AppIcon.MultiSelect)),
        new NumericSetting(() => Settings.AutoRetryFailedItems, R.S_SETTINGS_AUTO_RETRY,
            0, AppSettingsBase.AutoRetryFailedItemsMax, R.S_SETTINGS_UNIT_TIMES, icon: Icon(AppIcon.Refresh)),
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
        new BoolSetting(() => Settings.EnableApk, R.S_SETTINGS_APK, icon: Icon(AppIcon.Apps, "BoxCheckmark")),
        new BoolSetting(() => Settings.ShowSystemPackages, R.S_SETTINGS_SYSTEM_APPS,
            visibleProp: AbstractSetting.ExtractPropertyInfo(() => Settings.EnableApk), icon: Icon(AppIcon.Wrench, "BoxToolbox")),
    ];

    protected virtual List<AbstractSetting>? ExplorerGroup() =>
    [
        new BoolSetting(() => Settings.ShowExtensions, R.S_SETTINGS_SHOW_EXTENSIONS, icon: Icon(AppIcon.Rename)),
        new BoolSetting(() => Settings.ShowHiddenItems, R.S_SETTINGS_HIDDEN_ITEMS, icon: Icon(AppIcon.Preview)),
        new SimpleComboSetting<AppSettingsBase.NewTabLocationMode>(() => Settings.NewTabLocation, R.S_SETTINGS_NEW_TAB_LOCATION,
        [
            new(AppSettingsBase.NewTabLocationMode.DuplicateCurrentTab, R.S_NEW_TAB_DUPLICATE),
            new(AppSettingsBase.NewTabLocationMode.DriveView, R.S_NEW_TAB_DRIVE_VIEW),
            new(AppSettingsBase.NewTabLocationMode.NoLocation, R.S_NEW_TAB_NONE),
        ], icon: Icon(AppIcon.Add, "TabAdd")),
        new NumericSetting(() => Settings.MaxPreviewFileSize, R.S_SETTINGS_PREVIEW_MAX_SIZE, 0, 100000, SizeUnits[1], icon: Icon(AppIcon.ResizeImage)),
        new SimpleComboSetting<FileSizeDisplay>(() => Settings.FileSizeMode, R.S_SETTINGS_FILE_SIZE_MODE,
        [
            new(FileSizeDisplay.B, SizeUnits[0]),
            new(FileSizeDisplay.K, SizeUnits[1]),
            new(FileSizeDisplay.KM, $"{SizeUnits[1]}/{SizeUnits[2]}"),
            new(FileSizeDisplay.KMG, $"{SizeUnits[1]}/{SizeUnits[2]}/{SizeUnits[3]}"),
        ]),
        new NumericSetting(() => Settings.FileSizeDecimal, R.S_SETTINGS_FILE_SIZE_DECIMAL, 0, 9, icon: Icon(AppIcon.Dot, "IncreaseDecimalPlaces")),
        new BoolSetting(() => Settings.DoubleClickToPull, R.S_SETTINGS_PULL_ON_DOUBLE_CLICK,
            AbstractSetting.ExtractPropertyInfo(() => Settings.DefaultFolder), Icon(AppIcon.Touch)),
    ];

    /// <summary>Thumbnail settings; only the Windows app draws thumbnails so far.</summary>
    protected virtual List<AbstractSetting>? IconsGroup() =>
    [
        new BoolSetting(() => Settings.SpecialFolderIcons, R.S_SETTINGS_SPECIAL_DIR_ICONS, icon: Icon(AppIcon.FolderPerson)),
    ];

    protected virtual List<AbstractSetting>? WorkDirsGroup() =>
    [
        new TextboxSetting(() => Settings.ManualAdbPath, R.S_SETTINGS_OVERRIDE_ADB,
            commands: Actions(ActionType.ChangeAdbPath, ActionType.ClearAdbPath, ActionType.ResetApp)),
        new TextboxSetting(() => Settings.DefaultFolder, R.S_SETTINGS_DEFAULT_FOLDER,
            commands: Actions(ActionType.ChangeDefaultPath, ActionType.ClearDefaultPath)),
    ];

    protected virtual List<AbstractSetting>? GraphicsGroup() =>
    [
        new ComboSetting<CultureInfo>(() => Settings.UICulture, R.S_SETTINGS_LANGUAGE, Languages.GetAvailable(),
            LanguageProgress(), Icon(AppIcon.Language), Actions(ActionType.ResetApp)),
        new SimpleComboSetting<AppSettingsBase.AppTheme>(() => Settings.Theme, R.S_SETTINGS_GROUP_THEME,
        [
            new(AppSettingsBase.AppTheme.Light, R.S_SETTINGS_THEME_LIGHT),
            new(AppSettingsBase.AppTheme.Dark, R.S_SETTINGS_THEME_DARK),
            new(AppSettingsBase.AppTheme.WindowsDefault, R.S_SETTINGS_THEME_DEFAULT),
        ], icon: Icon(AppIcon.Color)),
    ];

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

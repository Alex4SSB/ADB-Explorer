using static ADB_Explorer.Models.Data;
using static ADB_Explorer.ViewModels.SettingsAction;

namespace ADB_Explorer.ViewModels;

public static class UISettings
{
    public static ObservableList<AbstractGroup> SettingsList { get; set; } = [];

    public static IEnumerable<AbstractSetting> SortSettings => SettingsCatalog.SortForSearch(SettingsList, Data.AppDisplayName);

    public static void Init()
    {
        LinkSetting.Opener = OpenLink;
        SettingsList = [.. new WpfSettingsCatalog().Build()];
    }

    private static void OpenLink(LinkSetting link)
    {
        if (link.FilePath is { } path)
            PlatformServices.Shell.OpenFolder(path);
        else
            Network.OpenUrl(link.Url.ToString(), RuntimeSettings.DefaultBrowserPath);
    }
}

/// <summary>The shared settings plus the Windows app's own: thumbnails, theme, accent, WSA and the vault.</summary>
public class WpfSettingsCatalog : SettingsCatalog
{
    protected override string ValidateTransfersInfo
        => $"{Strings.Resources.S_SETTINGS_VALIDATE_TRANSFERS_INFO}\n\n{Strings.Resources.S_SETTINGS_VALIDATE_TRANSFERS_SHELL}";

    protected override object? Icon(AppIcon icon, VectorIcon? path = null)
    {
        // The WPF geometry carries the icon's RTL behavior
        if (path is not null && typeof(FluentPathGeometries).GetField(path.Name)?.GetValue(null) is Geometry geometry)
            return new BaseIcon(geometry).IconContent;

        return new BaseIcon(icon).IconContent;
    }

    protected override SettingsAction? PlatformAction(ActionType type) => type switch
    {
        ActionType.ChangeDefaultPath => new(type, () => true, SettingsHelper.ChangeDefaultPathAction, AppIcon.Edit, Strings.Resources.S_BUTTON_CHANGE),
        ActionType.ChangeAdbPath => new(type, () => true, SettingsHelper.ChangeAdbPathAction, AppIcon.Edit, Strings.Resources.S_BUTTON_CHANGE),
        ActionType.ResetApp => new(type, () => true, SettingsHelper.ResetAppAction, AppIcon.Refresh, Strings.Resources.S_RESTART_APP),
        ActionType.OpenSetupGuide => new(type, () => true, () => NewUserHelp.ShowSetupGuide(), AppIcon.PhoneTablet, Strings.Resources.S_SETUP_TITLE),
        ActionType.StartTour => new(type, () => true, NewUserHelp.StartTour, AppIcon.Question, Strings.Resources.S_TOUR_START),
        ActionType.ResetTips => new(type, () => Data.Settings.DismissedTips.Count > 0, () => Data.Settings.DismissedTips = [], AppIcon.Refresh, Strings.Resources.S_SETTINGS_RESET_TIPS),
        _ => null,
    };

    /// <summary>A Core logo as a frozen WPF image.</summary>
    private static DrawingImage BrandImage(BrandIcon icon)
    {
        DrawingGroup group = new();
        foreach (var shape in icon.Shapes)
        {
            group.Children.Add(new GeometryDrawing(BrandBrush(shape.Fill), null, Geometry.Parse(shape.Data)));
        }

        group.Freeze();

        var image = new DrawingImage(group);
        image.Freeze();

        return image;
    }

    private static Brush BrandBrush(BrandFill fill)
    {
        if (fill.Stops is { } stops && fill.Start is { } start && fill.End is { } end)
        {
            LinearGradientBrush gradient = new() { StartPoint = new(start.X, start.Y), EndPoint = new(end.X, end.Y), Opacity = fill.Opacity };
            foreach (var stop in stops)
            {
                gradient.GradientStops.Add(new(ArgbColor(stop.Color), stop.Offset));
            }

            return gradient;
        }

        return new SolidColorBrush(ArgbColor(fill.Color ?? 0xFF000000));
    }

    private static Color ArgbColor(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static Geometry GitHubGeometry => Geometry.Parse(BrandIcons.GitHub.Shapes[0].Data);

    protected override List<AbstractSetting>? AboutGroup()
    {
        var settings = new List<AbstractSetting>
        {
            new InfoSetting(Data.AppDisplayName, null, (FontFamily)App.Current.Resources["Nunito"], 18, $"v{Data.AppVersion}", SettingHeaderAlignment.Center),
            new LinkSetting(Strings.Resources.S_DONATE, Resources.Links.SPONSOR, Icon(new BaseIcon(AppIcon.Heart, brush: "SponsorIconBrush"))),
            new LinkSetting(Strings.Resources.S_APP_DATA_FOLDER, new(AppDataPath), Icon(new BaseIcon(FluentPathGeometries.ItemPath)), resolveFilePath: () => AppDataPath),
            new LinkSetting(Strings.Resources.S_GITHUB_REPO, Resources.Links.ADB_EXPLORER_GITHUB, Icon(new BaseIcon(GitHubGeometry))),
            new LinkSetting(Strings.Resources.S_GOTO_WEBLATE, Resources.Links.WEBLATE, Icon(new BaseIcon(BrandImage(BrandIcons.Weblate)))),
            new LinkSetting(Strings.Resources.S_PRIVACY_POLICY, Resources.Links.ADB_EXPLORER_PRIVACY, Icon(new BaseIcon(AppIcon.Lock))),
            new LinkSetting(RuntimeSettings.IsAppPackaged ? Strings.Resources.S_ADB_LEARN_MORE : Strings.Resources.S_ADB_DOWNLOAD, Resources.Links.L_ADB_PAGE, Icon(new BaseIcon(AndroidRobotHeadIcon.Render(64).ToBitmapSource(), 16, Stretch.Uniform))),
        };

        if (!RuntimeSettings.IsAppPackaged)
        {
            settings.Add(new SimpleComboSetting<AppSettingsBase.UpdatesMode>(() => Data.Settings.CheckForUpdates, Strings.Resources.S_SETTINGS_UPDATES, [
                new(AppSettingsBase.UpdatesMode.Off, Strings.Resources.S_SETTINGS_INACTIVE),
                new(AppSettingsBase.UpdatesMode.Check, Strings.Resources.S_SETTINGS_UPDATES_CHECK),
                new(AppSettingsBase.UpdatesMode.Update, Strings.Resources.S_SETTINGS_UPDATES_UPDATE),
            ], icon: Icon(AppIcon.Sync)));
        }

        if (CrashReportService.IsConfigured)
        {
            settings.Add(new BoolSetting(() => Data.Settings.ShowMessageOnCrash, Strings.Resources.S_SETTINGS_CRASH_DIALOG, icon: Icon(AppIcon.ErrorCircle)));
            settings.Add(new LongDescriptionSetting(Strings.Resources.S_CRASH_REPORTING_TITLE, Strings.Resources.S_CRASH_REPORTING_NOTICE, Icon(new BaseIcon(AppIcon.ErrorCircle))));
        }

        settings.Add(Resources.Credits.Notices(Icon(new BaseIcon(AppIcon.Wrench))));
        settings.AddRange(Resources.Credits.Cards([
            new(Resources.Credits.Licence.Mit, "WpfUi", Resources.Links.WPF_UI),
            new(Resources.Credits.Licence.Mit, "Vanara", Resources.Links.VANARA),
            new(Resources.Credits.Licence.Mit, "VirtualFileDataObject", Resources.Links.VIRTUAL_FILE_DATA_OBJECT),
            new(Resources.Credits.Licence.Mit, "AvalonEdit", Resources.Links.AVALONEDIT),
            new(Resources.Credits.Licence.Mit, "Newtonsoft.Json", Resources.Links.JSON),
            new(Resources.Credits.Licence.Lgpl3, "FileToIcon", Resources.Links.FILE_TO_ICON),
            new(Resources.Credits.Licence.Others, "Emoji.Wpf", Resources.Links.EMOJI_WPF),
            new(Resources.Credits.Licence.CodePack, "WindowsAPICodePack", Resources.Links.API_CODEPACK),
        ], () => Icon(new BaseIcon(AppIcon.Wrench))));
        settings.Add(new LongDescriptionSetting(Strings.Resources.S_ANDROID_ICONS_TITLE, $"{Strings.Resources.S_ANDROID_ROBOT_LIC}\n\n{Strings.Resources.S_APK_ICON_LIC}", Icon(new BaseIcon(AppIcon.Info))));

        return settings;
    }

    private static object Icon(BaseIcon icon) => icon.IconContent;

    protected override List<AbstractSetting>? DrivesGroup()
    {
        var settings = base.DrivesGroup()!;
        settings.Insert(3, new BoolSetting(() => Settings.EnableWsa, Strings.Resources.S_SETTINGS_WSA, icon: Icon(new BaseIcon("\uE78A"))));

        return settings;
    }

    protected override List<AbstractSetting>? DeviceGroup()
    {
        var settings = base.DeviceGroup()!;
        settings.Insert(0, new BoolSetting(() => Data.Settings.ShowTips,
                               Strings.Resources.S_SETTINGS_SHOW_TIPS,
                               icon: Icon(AppIcon.Lightbulb),
                               commands: Actions(ActionType.OpenSetupGuide, ActionType.StartTour, ActionType.ResetTips)));

        return settings;
    }

    // A new adb path switches adb's server at once (MainWindow)
    protected override bool AdbPathNeedsRestart => false;

    protected override List<AbstractSetting>? WorkDirsGroup()
    {
        var settings = base.WorkDirsGroup()!;
        // Below the adb choice and its path, above the default folder
        settings.Insert(2, new BoolSetting(() => Data.Settings.DisableAdbRestrictions,
                            Strings.Resources.S_SETTINGS_DISABLE_ADB_LIMITATIONS,
                            icon: Icon(AppIcon.ShieldError),
                            commands: Actions(ActionType.ResetApp))
        {
            CardAppearance = SettingCardAppearance.Danger,
            Info = Strings.Resources.S_SETTINGS_DISABLE_ADB_LIMITATIONS_INFO,
            EnableWhen = AbstractSetting.ExtractPropertyInfo(() => Data.Settings.IsCredentialVaultWritable),
        });

        return settings;
    }

    protected override ObservableProperty<string> LanguageProgressSource() => Data.Settings.CultureTranslationProgress;

    protected override AbstractSetting? AccentColorSetting()
        => new ColorSetting(() => Data.Settings.AccentColor,
                            Strings.Resources.S_SETTINGS_ACCENT_COLOR,
                            visibleProp: AbstractSetting.ExtractPropertyInfo(() => Data.Settings.UseCustomAccent),
                            icon: Icon(AppIcon.PaintBrush));
}

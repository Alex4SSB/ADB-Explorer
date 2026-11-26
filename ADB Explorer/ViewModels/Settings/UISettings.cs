using static ADB_Explorer.Models.Data;
using static ADB_Explorer.ViewModels.SettingsAction;

namespace ADB_Explorer.ViewModels;

public static class UISettings
{
    public static ObservableList<AbstractGroup> SettingsList { get; set; } = [];

    public static IEnumerable<AbstractSetting> SortSettings => SettingsList.SelectMany(group => group.Children)
        .Where(set => set.IsShown && set.Description != Data.AppDisplayName)
        .OrderBy(sett => sett.Description).Prepend(SettingsList.SelectMany(group => group.Children).First(s => s.Description == Data.AppDisplayName));

    public static void Init()
    {
        LinkSetting.Opener = OpenLink;
        SettingsList = [.. new WpfSettingsCatalog().Build()];
    }

    private static void OpenLink(LinkSetting link)
    {
        if (link.FilePath is { } path)
            Process.Start("explorer.exe", path);
        else
            Network.OpenUrl(link.Url.ToString(), RuntimeSettings.DefaultBrowserPath);
    }
}

/// <summary>The shared settings plus the Windows app's own: thumbnails, theme, accent, WSA and the vault.</summary>
public class WpfSettingsCatalog : SettingsCatalog
{
    protected override object? Icon(AppIcon icon, string? path = null)
    {
        if (path is not null && typeof(FluentPathGeometries).GetField(path)?.GetValue(null) is Geometry geometry)
            return new BaseIcon(geometry).IconContent;

        return new BaseIcon(icon).IconContent;
    }

    protected override SettingsAction? PlatformAction(ActionType type) => type switch
    {
        ActionType.ChangeDefaultPath => new(type, () => true, SettingsHelper.ChangeDefaultPathAction, AppIcon.Edit, Strings.Resources.S_BUTTON_CHANGE),
        ActionType.ChangeAdbPath => new(type, () => true, SettingsHelper.ChangeAdbPathAction, AppIcon.Edit, Strings.Resources.S_BUTTON_CHANGE),
        ActionType.ResetApp => new(type, () => true, SettingsHelper.ResetAppAction, AppIcon.Refresh, Strings.Resources.S_RESTART_APP),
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
            new LinkSetting(RuntimeSettings.IsAppPackaged ? Strings.Resources.S_ADB_LEARN_MORE : Strings.Resources.S_ADB_DOWNLOAD, Resources.Links.L_ADB_PAGE, Icon(new BaseIcon(AndroidRobotHeadIcon.Render(64), 16, Stretch.Uniform))),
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

        settings.Add(new MultiLinkSetting(Strings.Resources.S_ATTRIBUTIONS, [
            new("WpfUi", Resources.Links.WPF_UI),
            new("AdvancedSharpAdb", Resources.Links.ADVANCED_SHARP_ADB),
            new("Vanara", Resources.Links.VANARA),
            new("QRCoder", Resources.Links.QR_CODER),
            new("Emoji.Wpf", Resources.Links.EMOJI_WPF),
            new("AvalonEdit", Resources.Links.AVALONEDIT),
            new("CommunityToolkit.Mvvm", Resources.Links.MVVM_TOOLKIT),
            new("WindowsAPICodePack", Resources.Links.API_CODEPACK),
            new("Newtonsoft.Json", Resources.Links.JSON),
            new("Fluent System Icons", Resources.Links.FLUENT_SYSTEM_ICONS),
            new("Icons8", Resources.Links.ICONS8),
            new("Vecteezy", Resources.Links.VECTEEZY),
            new("Grafana Labs", Resources.Links.GRAFANA_LABS),
            new("LGPL v3", Resources.Links.LGPL3),
            new("Apache", Resources.Links.L_APACHE_LIC),
            new(Strings.Resources.S_CC_NAME, Resources.Links.L_CC_LIC),
        ], Icon(new BaseIcon(AppIcon.Wrench))));
        settings.Add(new LongDescriptionSetting(Strings.Resources.S_ANDROID_ICONS_TITLE, $"{Strings.Resources.S_ANDROID_ROBOT_LIC}\n\n{Strings.Resources.S_APK_ICON_LIC}", Icon(new BaseIcon(AppIcon.Info))));

        return settings;
    }

    private static object Icon(BaseIcon icon) => icon.IconContent;

    protected override List<AbstractSetting>? DrivesGroup()
    {
        var settings = base.DrivesGroup()!;
        settings.Insert(3, new BoolSetting(() => Settings.EnableWsa, Strings.Resources.S_SETTINGS_WSA, icon: Icon(new BaseIcon(""))));

        return settings;
    }

    protected override List<AbstractSetting>? ExplorerGroup()
    {
        var settings = base.ExplorerGroup()!;
        settings.Insert(2, new BoolSetting(() => Data.Settings.SortingPerLocation, Strings.Resources.S_SETTINGS_SORTING_PER_LOCATION, icon: Icon(AppIcon.Sort)));

        return settings;
    }

    protected override List<AbstractSetting>? IconsGroup()
    {
        var thumbsOn = AbstractSetting.ExtractPropertyInfo(() => Data.Settings.ThumbsMode);

        return
        [
            new SimpleComboSetting<AppSettings.ThumbnailMode>(() => Data.Settings.ThumbsMode, Strings.Resources.S_SETTINGS_THUMBNAIL_MODE, [
                new(AppSettings.ThumbnailMode.Off, Strings.Resources.S_SETTINGS_INACTIVE),
                new(AppSettings.ThumbnailMode.IconViewOnly, Strings.Resources.S_SETTINGS_THUMBS_ICON_VIEW),
                new(AppSettings.ThumbnailMode.OnPhotoDir, Strings.Resources.S_SETTINGS_THUMBS_PHOTO_DIR),
                new(AppSettings.ThumbnailMode.OnConnect, Strings.Resources.S_SETTINGS_THUMBS_CONNECT) ],
                icon: Icon(AppIcon.ImageLine)),
            new BoolSetting(() => Data.Settings.MovieThumbsEnabled, Strings.Resources.S_SETTINGS_VIDEO_THUMBNAILS, thumbsOn, Icon(AppIcon.Video)),
            new BoolSetting(() => Data.Settings.ThumbSizePerLocation, Strings.Resources.S_SETTINGS_THUMB_SIZE_PER_LOCATION, thumbsOn, Icon(AppIcon.ResizeImage, nameof(FluentPathGeometries.ResizeImage))),
            new BoolSetting(() => Data.Settings.PersistThumbs, Strings.Resources.S_SETTINGS_PERSIST_THUMBS, thumbsOn, Icon(AppIcon.SaveDown)),
            new SimpleComboSetting<AppSettings.ThumbnailAge>(() => Data.Settings.ThumbsAge, Strings.Resources.S_SETTINGS_THUMBS_AGE, [
                new(AppSettings.ThumbnailAge.Disabled, Strings.Resources.S_SETTINGS_INACTIVE),
                new(AppSettings.ThumbnailAge.OneMonth, Strings.Resources.S_ONE_MONTH),
                new(AppSettings.ThumbnailAge.OneWeek, Strings.Resources.S_ONE_WEEK),
                new(AppSettings.ThumbnailAge.OneDay, Strings.Resources.S_ONE_DAY),
                new(AppSettings.ThumbnailAge.OneHour, Strings.Resources.S_ONE_HOUR)],
                visibleProp: thumbsOn,
                icon: Icon(AppIcon.Clock)),
            new NumericSetting(() => Data.Settings.MaxCustomThumbWeight, Strings.Resources.S_SETTINGS_MAX_CUSTOM_THUMB_WEIGHT,
                0, 1000, SizeUnits[1], thumbsOn, Icon(AppIcon.ImageExport)),
            .. base.IconsGroup()!,
        ];
    }

    protected override List<AbstractSetting>? WorkDirsGroup()
    {
        var settings = base.WorkDirsGroup()!;
        settings.Insert(1, new BoolSetting(() => Data.Settings.DisableAdbRestrictions,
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

    protected override List<AbstractSetting>? GraphicsGroup() =>
    [
        new ComboSetting<CultureInfo>(() => Data.Settings.UICulture,
                         Strings.Resources.S_SETTINGS_LANGUAGE,
                         SettingsHelper.GetAvailableLanguages(),
                         Data.Settings.CultureTranslationProgress,
                         Icon(AppIcon.Language),
                         Actions(ActionType.ResetApp)),
        new SimpleComboSetting<AppSettings.AppTheme>(() => Data.Settings.Theme, Strings.Resources.S_SETTINGS_GROUP_THEME, [
            new(AppSettings.AppTheme.Light, Strings.Resources.S_SETTINGS_THEME_LIGHT),
            new(AppSettings.AppTheme.Dark, Strings.Resources.S_SETTINGS_THEME_DARK),
            new(AppSettings.AppTheme.WindowsDefault, Strings.Resources.S_SETTINGS_THEME_DEFAULT)],
            icon: Icon(AppIcon.Color)),
        new BoolSetting(() => Data.Settings.UseCustomAccent, Strings.Resources.S_SETTINGS_CUSTOM_ACCENT, icon: Icon(AppIcon.Color)),
        new ColorSetting(() => Data.Settings.AccentColor,
                         Strings.Resources.S_SETTINGS_ACCENT_COLOR,
                         visibleProp: AbstractSetting.ExtractPropertyInfo(() => Data.Settings.UseCustomAccent),
                         icon: Icon(AppIcon.PaintBrush)),
        new BoolSetting(() => Data.Settings.SwRender, Strings.Resources.S_SETTINGS_DISABLE_HW, icon: Icon(AppIcon.NetworkAdapter)),
    ];
}

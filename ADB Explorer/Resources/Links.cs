namespace ADB_Explorer.Resources;

public static class Links
{
    public static readonly Uri L_ADB_PAGE = Data.RuntimeSettings.IsAppPackaged
        ? new("https://developer.android.com/tools/adb")
        : new("https://developer.android.com/tools/releases/platform-tools");
    public static readonly Uri WPF_UI = new("https://github.com/lepoco/wpfui");
    public static readonly Uri ADB_EXPLORER_PRIVACY = RepoLinks.PRIVACY;
    public static readonly Uri ADB_EXPLORER_GITHUB = RepoLinks.GITHUB;
    public static readonly Uri ADB_EXPLORER_ISSUES = RepoLinks.ISSUES;
    public static readonly Uri FILE_TO_ICON = new("https://www.codeproject.com/Articles/32059/WPF-Filename-To-Icon-Converter");
    public static readonly Uri SPONSOR = new("https://github.com/sponsors/Alex4SSB");
    public static readonly Uri WEBLATE = RepoLinks.WEBLATE;
    public static readonly Uri EMOJI_WPF = new("https://github.com/samhocevar/emoji.wpf");
    public static readonly Uri API_CODEPACK = new("https://github.com/contre/Windows-API-Code-Pack-1.1");
    public static readonly Uri JSON = new("https://www.newtonsoft.com/json");
    public static readonly Uri VANARA = new("https://github.com/dahall/vanara");
    public static readonly Uri VIRTUAL_FILE_DATA_OBJECT = new("https://github.com/Alex4SSB/VirtualFileDataObject");
    public static readonly Uri AVALONEDIT = new("https://github.com/icsharpcode/AvalonEdit");
    public static readonly Uri GRAFANA_INSTANCE = new("https://adbexplorer.grafana.net");
    public static readonly Uri GRAFANA_PRIVACY_POLICY = new("https://grafana.com/legal/privacy-policy/");
}

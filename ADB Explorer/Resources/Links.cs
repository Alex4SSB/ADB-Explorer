namespace ADB_Explorer.Resources;

public static class Links
{
    public static readonly Uri L_ADB_PAGE = Data.RuntimeSettings.IsAppPackaged
        ? new("https://developer.android.com/tools/adb")
        : new("https://developer.android.com/tools/releases/platform-tools");
    public static readonly Uri L_CC_LIC = new("https://creativecommons.org/licenses/by-sa/3.0/");
    public static readonly Uri L_APACHE_LIC = new("https://www.apache.org/licenses/LICENSE-2.0");
    public static readonly Uri REPO_RELEASES_URL = new("https://api.github.com/repos/Alex4SSB/ADB-Explorer/releases");
    public static readonly Uri REPO_PRIVACY_COMMITS_URL = new("https://api.github.com/repos/Alex4SSB/ADB-Explorer/commits?path=Privacy.md&per_page=1");
    public static Uri RepoReleaseByTagUrl(string version) => new($"https://api.github.com/repos/Alex4SSB/ADB-Explorer/releases/tags/v{version}");
    public static readonly Uri WPF_UI = new("https://github.com/lepoco/wpfui");
    public static readonly Uri ICONS8 = new("https://icons8.com");
    public static readonly Uri ADB_EXPLORER_PRIVACY = new("https://github.com/Alex4SSB/ADB-Explorer/blob/master/Privacy.md");
    public static readonly Uri ADB_EXPLORER_GITHUB = new("https://github.com/Alex4SSB/ADB-Explorer");
    public static readonly Uri ADB_EXPLORER_ISSUES = new("https://github.com/Alex4SSB/ADB-Explorer/issues");
    public static readonly Uri LGPL3 = new("https://opensource.org/license/lgpl-3-0");
    public static readonly Uri SPONSOR = new("https://github.com/sponsors/Alex4SSB");
    public static readonly Uri WEBLATE = new("https://hosted.weblate.org/engage/adb-explorer/");
    public static readonly Uri ADVANCED_SHARP_ADB = new("https://github.com/SharpAdb/AdvancedSharpAdbClient");
    public static readonly Uri MVVM_TOOLKIT = new("https://github.com/CommunityToolkit/dotnet");
    public static readonly Uri EMOJI_WPF = new("https://github.com/samhocevar/emoji.wpf");
    public static readonly Uri API_CODEPACK = new("https://github.com/contre/Windows-API-Code-Pack-1.1");
    public static readonly Uri JSON = new("https://www.newtonsoft.com/json");
    public static readonly Uri QR_CODER = new("https://github.com/Shane32/QRCoder");
    public static readonly Uri VANARA = new("https://github.com/dahall/vanara");
    public static readonly Uri VIRTUAL_FILE_DATA_OBJECT = new("https://dlaa.me/blog/post/9913083");
    public static readonly Uri VECTEEZY = new("https://www.vecteezy.com/free-vector/apk");
    public static readonly Uri AVALONEDIT = new("https://github.com/icsharpcode/AvalonEdit");
    public static readonly Uri GRAFANA_INSTANCE = new("https://adbexplorer.grafana.net");
    public static readonly Uri GRAFANA_LABS = new("https://grafana.com/");
    public static readonly Uri GRAFANA_PRIVACY_POLICY = new("https://grafana.com/legal/privacy-policy/");
    public static readonly Uri FLUENT_SYSTEM_ICONS = new("https://github.com/microsoft/fluentui-system-icons/tree/main");
}

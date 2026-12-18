using ADB_Explorer.ViewModels;

namespace ADB_Explorer.Resources;

/// <summary>The About page's credits, one card per licence. Each app adds its own UI and platform libraries.</summary>
public static class Credits
{
    /// <summary>Card order on the About page.</summary>
    public enum Licence
    {
        Mit,
        Apache,
        Bsd3,
        MsPl,
        Lgpl3,
        CodePack,
        CcBy3,
        Others,
    }

    public record Credit(Licence Licence, string Name, Uri Url);

    public const string NoticesFileName = "THIRD-PARTY-NOTICES.txt";

    /// <summary>Libraries in Core, and assets and services both apps use.</summary>
    private static readonly Credit[] Shared =
    [
        new(Licence.Apache, "AdvancedSharpAdb", new("https://github.com/SharpAdb/AdvancedSharpAdbClient")),
        new(Licence.Mit, "CommunityToolkit.Mvvm", new("https://github.com/CommunityToolkit/dotnet")),
        new(Licence.Mit, "QRCoder", new("https://github.com/Shane32/QRCoder")),
        new(Licence.Mit, "ApkReader", new("https://github.com/DKorablin/ApkReader")),
        new(Licence.Mit, "SkiaSharp", new("https://github.com/mono/SkiaSharp")),
        new(Licence.Mit, "Fluent System Icons", new("https://github.com/microsoft/fluentui-system-icons")),
        new(Licence.CcBy3, "Android robot", new("https://developer.android.com/distribute/marketing-tools/brand-guidelines")),
        new(Licence.Others, "Icons8", new("https://icons8.com")),
        new(Licence.Others, "Vecteezy", new("https://www.vecteezy.com/free-vector/apk")),
        new(Licence.Others, "Grafana Labs", new("https://grafana.com/")),
    ];

    /// <summary>The card's title and its header link: the licence text, or what covers the card's mixed terms.</summary>
    private static (string Title, LinkSetting Link) Describe(Licence licence) => licence switch
    {
        Licence.Mit => ("MIT License", LicenceText("https://opensource.org/license/mit")),
        Licence.Apache => ("Apache License 2.0", LicenceText("https://www.apache.org/licenses/LICENSE-2.0")),
        Licence.Bsd3 => ("BSD 3-Clause License", LicenceText("https://opensource.org/license/bsd-3-clause")),
        Licence.MsPl => ("Microsoft Public License", LicenceText("https://opensource.org/license/ms-pl-html")),
        Licence.Lgpl3 => ("GNU LGPL v3", LicenceText("https://opensource.org/license/lgpl-3-0")),
        Licence.CodePack => ("Windows API Code Pack License", LicenceText("https://github.com/contre/Windows-API-Code-Pack-1.1/blob/master/LICENSE")),
        Licence.CcBy3 => ("Creative Commons Attribution 3.0", LicenceText("https://creativecommons.org/licenses/by/3.0/")),
        _ => (Strings.Resources.S_CREDITS_OTHERS, Notices()),
    };

    private static LinkSetting LicenceText(string url) => new(Strings.Resources.S_LICENSE_TEXT, new(url));

    /// <summary>The notices file shipped next to the app, with every component's copyright and licence text.</summary>
    public static LinkSetting Notices(object? icon = null) =>
        new(Strings.Resources.S_THIRD_PARTY_NOTICES, new(Path.Combine(AppContext.BaseDirectory, NoticesFileName)), icon);

    /// <summary>One card per licence, listing the shared credits and the app's own.</summary>
    public static IEnumerable<MultiLinkSetting> Cards(IEnumerable<Credit> appCredits, Func<object?> icon) =>
        Shared.Concat(appCredits)
            .GroupBy(c => c.Licence)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var (title, link) = Describe(g.Key);
                List<LinkSetting> links = [.. g.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(c => new LinkSetting(c.Name, c.Url))];

                return new MultiLinkSetting(title, links, icon(), link);
            });
}

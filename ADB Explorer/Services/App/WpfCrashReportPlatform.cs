using System.Text.Json.Nodes;

namespace ADB_Explorer.Services;

/// <summary>The Windows app's side of crash reports: Store or portable, its pages, and its tabs and split view.</summary>
public sealed class WpfCrashReportPlatform : CrashReportPlatform
{
    private static readonly HashSet<string> PageViewModelNames =
    [
        nameof(ExplorerViewModel),
        nameof(SettingsViewModel),
        nameof(LogViewModel),
        nameof(TerminalViewModel),
        nameof(DevicesViewModel),
        nameof(OperationsViewModel),
    ];

    public override string AppDataPath => Data.AppDataPath;

    public override Version AppVersion => Data.AppVersion;

    public override string AppDisplayName => Data.AppDisplayName;

    public override string Environment => Data.RuntimeSettings.IsAppPackaged ? "store" : "portable";

    public override string OsName => "Windows";

#if DEPLOY
    public override bool AllowsReporting => Data.RuntimeSettings.IsAppPackaged;
#endif

    public override string SettingsFileHint => @"%LocalAppData%\AdbExplorer\settings.json";

    public override string CrashLogHint(string crashLogPath)
    {
        if (Data.RuntimeSettings.IsAppPackaged)
            return "";

        return $"""

A full stack trace has been saved to:
{crashLogPath}

The Windows Event Log entry for this crash may only show the crash-dialog handler, not the original failure. Use the file above when reporting bugs without Grafana.
""";
    }

    public override Assembly CollectorUrlAssembly => typeof(App).Assembly;

    public override string? CurrentViewName()
        => Data.CurrentPage.Value is { } page ? page.Name.Replace("Page", "") : null;

    public override string? ViewNameFromType(string declaringTypeFullName)
    {
        const string viewsPrefix = "ADB_Explorer.Views.Pages.";
        const string viewModelsPrefix = "ADB_Explorer.ViewModels.Pages.";

        if (declaringTypeFullName.StartsWith(viewsPrefix, StringComparison.Ordinal))
            return TrimNested(declaringTypeFullName[viewsPrefix.Length..]).Replace("Page", "");

        if (declaringTypeFullName.StartsWith(viewModelsPrefix, StringComparison.Ordinal))
        {
            var viewModelName = TrimNested(declaringTypeFullName[viewModelsPrefix.Length..]);

            // Only a page's own view model; helpers in this namespace (tabs, pane status) aren't pages.
            if (PageViewModelNames.Contains(viewModelName))
                return viewModelName.Replace("ViewModel", "");
        }

        return null;

        static string TrimNested(string typeName) => typeName.Split('+')[0];
    }

    public override void AddLayoutContext(JsonObject context)
    {
        if (App.Services.GetService<ExplorerTabsViewModel>() is { } tabsViewModel)
            CrashLayoutContext.Add(context, tabsViewModel);
    }
}

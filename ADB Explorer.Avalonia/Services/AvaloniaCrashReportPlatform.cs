using System.Reflection;
using System.Text.Json.Nodes;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.Models;
using ADB_Explorer.Services;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>The Linux app's side of crash reports: .deb or portable, its pages, and its tabs and split view.</summary>
public sealed class AvaloniaCrashReportPlatform : CrashReportPlatform
{
    private const string ViewsNamespace = "ADB_Explorer.AvaloniaUI.Views.";
    private const string ViewModelsNamespace = "ADB_Explorer.AvaloniaUI.ViewModels.";

    /// <summary>Type name starts, first match wins, to the view they belong to, named as the Windows app's pages.</summary>
    private static readonly (string Start, string View)[] ViewsByTypeName =
    [
        ("Settings", "Settings"),
        ("Operations", "Operations"),
        ("Transfer", "Operations"),
        ("Terminal", "Terminal"),
        ("Log", "Log"),
        ("Explorer", "Explorer"),
        ("FileActions", "Explorer"),
        ("FileContext", "Explorer"),
        ("DetailsPane", "Explorer"),
        ("Device", "Devices"),
        ("NewDevice", "Devices"),
        ("ServiceDevice", "Devices"),
    ];

    /// <summary>The window's view-model, once it exists: the open page and the tabs.</summary>
    public MainViewModel? ViewModel { get; set; }

    public override string AppDataPath => SettingsStore.DefaultFolder;

    public override Version AppVersion { get; } = new(typeof(App).Assembly.GetName().Version!.ToString(3));

    public override string AppDisplayName => "ADB Explorer";

    public override string Environment => AppInstall.IsPackaged ? "deb" : "portable";

    public override string OsName => "Linux";

    public override Assembly CollectorUrlAssembly => typeof(App).Assembly;

    public override string SettingsFileHint => "~/.config/adb-explorer/settings.json";

    public override string? ViewNameFromType(string declaringTypeFullName)
    {
        string typeName;
        if (declaringTypeFullName.StartsWith(ViewsNamespace, StringComparison.Ordinal))
            typeName = declaringTypeFullName[ViewsNamespace.Length..];
        else if (declaringTypeFullName.StartsWith(ViewModelsNamespace, StringComparison.Ordinal))
            typeName = declaringTypeFullName[ViewModelsNamespace.Length..];
        else
            return null;

        // The type itself, without a sub-namespace (ViewModels.Explorer.) or nested type (+<>c)
        typeName = typeName.Split('+')[0].Split('.')[^1];

        foreach (var (start, view) in ViewsByTypeName)
        {
            if (typeName.StartsWith(start, StringComparison.Ordinal))
                return view;
        }

        return null;
    }

    public override string? CurrentViewName()
    {
        if (ViewModel is not { } viewModel)
            return null;

        if (viewModel.ActivePage is Navigation.SpecialLocation.None)
            return "Explorer";

        return viewModel.ActivePage.ToString();
    }

    public override void AddLayoutContext(JsonObject context)
    {
        if (ViewModel is { } viewModel)
            CrashLayoutContext.Add(context, viewModel.Tabs);
    }
}

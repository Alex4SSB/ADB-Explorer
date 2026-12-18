using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using ADB_Explorer.Models;
using ADB_Explorer.Resources;
using ADB_Explorer.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>One title bar notification; running it removes it, as in the Windows app.</summary>
public sealed class AppNotification(string title, Func<Task> action, ObservableCollection<AppNotification> list)
{
    public string Title { get; } = title;

    public static string Tooltip => Strings.Resources.S_TOOLTIP_MORE_INFO;

    public IAsyncRelayCommand Command { get; } = new AsyncRelayCommand(async () =>
    {
        await action();
    });

    internal void Attach()
    {
        Command.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IAsyncRelayCommand.IsRunning) && !Command.IsRunning)
                list.Remove(this);
        };
    }
}

/// <summary>The Windows app's title bar menu: adb's transfer indicator, notifications and Report an issue.</summary>
public sealed partial class MainViewModel
{
    private static readonly HttpClient WebClient = CreateWebClient();

    private DispatcherTimer? _activityTimer;

    public ObservableCollection<AppNotification> Notifications { get; } = [];

    /// <summary>Whether adb passed its checks; false until checked, so the indicator shows only for a usable adb, as in WPF.</summary>
    [ObservableProperty]
    public partial bool IsAdbValid { get; set; }

    [ObservableProperty]
    public partial bool ServerUnresponsive { get; set; }

    [ObservableProperty]
    public partial string LastResponse { get; set; } = "";

    [ObservableProperty]
    public partial string AdbReadRate { get; set; } = "";

    [ObservableProperty]
    public partial string AdbWriteRate { get; set; } = "";

    [ObservableProperty]
    public partial bool IsAdbReadActive { get; set; }

    [ObservableProperty]
    public partial bool IsAdbWriteActive { get; set; }

    private static HttpClient CreateWebClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ADB-Explorer");
        return client;
    }

    /// <summary>The default browser, through xdg-open on Linux.</summary>
    public static void OpenUrl(Uri url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url.ToString()) { UseShellExecute = true })?.Dispose();
        }
        catch
        {
            // No usable browser; a link click never crashes the app
        }
    }

    [RelayCommand]
    private static void ReportIssue() => OpenUrl(RepoLinks.ISSUES);

    [RelayCommand]
    private static void KillAdbServer() => Task.Run(() => AdbService.KillAdbServer());

    [RelayCommand]
    private static void KillAdbProcess() => Task.Run(AdbService.KillAdbProcess);

    /// <summary>Samples adb's activity each second, as the Windows app's disk usage polling does.</summary>
    public void StartActivityIndicator()
    {
        if (_activityTimer is not null)
            return;

        _activityTimer = new DispatcherTimer { Interval = AdbExplorerConst.DISK_USAGE_UPDATE_INTERVAL };
        _activityTimer.Tick += (_, _) => ApplyActivity(AdbActivity.Take());
        _activityTimer.Start();

        AdbService.CommandActiveChanged += OnCommandActiveChanged;
    }

    private void ApplyActivity(AdbActivity.Sample sample)
    {
        ServerUnresponsive = sample.ServerUnresponsive;
        LastResponse = sample.LastResponse;
        AdbReadRate = sample.ReadRate;
        AdbWriteRate = sample.WriteRate;
        IsAdbReadActive = sample.IsReadActive;
        IsAdbWriteActive = sample.IsWriteActive;
    }

    // A command lights both arrows at once; read goes out shortly after unless another command runs
    private void OnCommandActiveChanged(bool isActive)
    {
        if (isActive)
            AdbService.LastServerResponse = DateTime.Now;

        if (!isActive || AdbActivity.ServerUnresponsive)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            IsAdbWriteActive = true;
            IsAdbReadActive = true;
        }, DispatcherPriority.Background);

        Task.Delay(150).ContinueWith(_ =>
        {
            if (!AdbService.IsCommandActive)
                Dispatcher.UIThread.Post(() => IsAdbReadActive = false, DispatcherPriority.Background);
        });
    }

    /// <summary>The Windows app's notifications that apply here: language, upgrade, privacy policy and a newer release.</summary>
    public async Task InitNotificationsAsync(Version appVersion, bool checkReleases)
    {
        var settings = CoreData.Settings;
        var version = appVersion.ToString(3);

        if (AppNotices.ShowsLanguageNotice(settings))
        {
            Add(Strings.Resources.S_LANG_NOTIFICATION_TITLE, async () =>
            {
                if (await ConfirmNoticeAsync(Strings.Resources.S_LANG_NOTIFICATION_TITLE, Strings.Resources.S_LANG_NOTIFICATION, Strings.Resources.S_GOTO_WEBLATE))
                    OpenUrl(RepoLinks.WEBLATE);

                settings.ShowLanguageNotification = false;
            });
        }

        if (AppNotices.IsUpgrade(settings, appVersion))
        {
            Add(Strings.Resources.S_NEW_VERSION_TITLE, async () =>
            {
                if (await ConfirmNoticeAsync(Strings.Resources.S_NEW_VERSION_TITLE, Strings.Resources.S_NEW_VERSION_MSG, Strings.Resources.S_GO_TO_RELEASE_NOTES))
                    OpenUrl(RepoLinks.ReleasePage(version));

                settings.LastVersion = version;
            });

            await AppNotices.CheckPrivacyUpdateAsync(WebClient, settings, version);
        }

        if (settings.PendingPrivacyUpdate is { } pendingPrivacyUpdate)
        {
            Add(Strings.Resources.S_PRIVACY_UPDATE_TITLE, async () =>
            {
                if (await ConfirmNoticeAsync(Strings.Resources.S_PRIVACY_UPDATE_TITLE, Strings.Resources.S_PRIVACY_UPDATE_MSG, Strings.Resources.S_PRIVACY_POLICY))
                    OpenUrl(RepoLinks.PRIVACY);

                settings.LastAcknowledgedPrivacyUpdate = pendingPrivacyUpdate;
                settings.PendingPrivacyUpdate = null;
            });
        }

        if (!checkReleases || settings.CheckForUpdates is AppSettingsBase.UpdatesMode.Off)
            return;

        var release = await AppReleases.LatestAsync(WebClient, AppReleases.Platform.Linux);
        if (release is not { } latest || latest.Version <= appVersion)
            return;

        Add(Strings.Resources.S_NEW_VERSION_TITLE, async () =>
        {
            var message = string.Format(Strings.Resources.S_NEW_VERSION, "ADB Explorer", latest.Version);
            if (await ConfirmNoticeAsync(Strings.Resources.S_NEW_VERSION_TITLE, message, Strings.Resources.S_GO_TO_VERSION_PAGE))
                OpenUrl(RepoLinks.ReleasePage(latest.Version.ToString()));
        });
    }

    private void Add(string title, Func<Task> action)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var notification = new AppNotification(title, action, Notifications);
            notification.Attach();
            Notifications.Add(notification);
        });
    }

    private async Task<bool> ConfirmNoticeAsync(string title, string message, string confirmText)
        => Prompts is { } prompts && await prompts.ConfirmAsync(title, message, confirmText, Strings.Resources.S_BUTTON_CLOSE);
}

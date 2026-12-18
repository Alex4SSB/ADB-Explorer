using ADB_Explorer.Resources;
using System.Net.Http;

namespace ADB_Explorer.Services;

/// <summary>When the title bar's notifications apply; each app shows them with its own dialogs.</summary>
public static class AppNotices
{
    public static bool ShowsLanguageNotice(AppSettingsBase settings) =>
        settings.ShowLanguageNotification
        && (settings.OriginalUICulture is null || settings.OriginalUICulture.Name != "en-US");

    public static bool IsUpgrade(AppSettingsBase settings, Version appVersion) =>
        appVersion > new Version(settings.LastVersion);

    /// <summary>After an upgrade, marks a privacy policy change made before this release and not yet acknowledged.</summary>
    public static async Task CheckPrivacyUpdateAsync(HttpClient client, AppSettingsBase settings, string appVersion)
    {
        if (settings.PrivacyCheckAppVersion == appVersion)
            return;

        var privacyUpdatedTask = PrivacyPolicyLastUpdatedAsync(client);
        var appVersionReleaseTask = ReleasePublishedDateAsync(client, appVersion);
        await Task.WhenAll(privacyUpdatedTask, appVersionReleaseTask).ConfigureAwait(false);

        var privacyUpdated = await privacyUpdatedTask.ConfigureAwait(false);
        var appVersionRelease = await appVersionReleaseTask.ConfigureAwait(false);

        if (privacyUpdated is null || appVersionRelease is null)
            return;

        settings.PrivacyCheckAppVersion = appVersion;

        if (appVersionRelease > privacyUpdated
            && (settings.LastAcknowledgedPrivacyUpdate is null || privacyUpdated > settings.LastAcknowledgedPrivacyUpdate))
        {
            settings.PendingPrivacyUpdate = privacyUpdated;
        }
    }

    public static async Task<DateTime?> PrivacyPolicyLastUpdatedAsync(HttpClient client)
    {
        using var json = await GetJsonAsync(client, RepoLinks.PRIVACY_COMMITS_URL).ConfigureAwait(false);
        if (json is null
            || json.RootElement.ValueKind is not JsonValueKind.Array
            || json.RootElement.GetArrayLength() == 0)
        {
            return null;
        }

        var commit = json.RootElement[0];
        if (commit.TryGetProperty("commit", out var details)
            && details.TryGetProperty("committer", out var committer)
            && committer.TryGetProperty("date", out var date)
            && date.TryGetDateTime(out var value))
        {
            return value;
        }

        return null;
    }

    public static async Task<DateTime?> ReleasePublishedDateAsync(HttpClient client, string version)
    {
        if (string.IsNullOrEmpty(version) || version == "0.0.0")
            return null;

        using var json = await GetJsonAsync(client, RepoLinks.ReleaseByTagUrl(version)).ConfigureAwait(false);
        if (json?.RootElement is { ValueKind: JsonValueKind.Object } root
            && root.TryGetProperty("published_at", out var published)
            && published.TryGetDateTime(out var value))
        {
            return value;
        }

        return null;
    }

    private static async Task<JsonDocument?> GetJsonAsync(HttpClient client, Uri url)
    {
        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }
}

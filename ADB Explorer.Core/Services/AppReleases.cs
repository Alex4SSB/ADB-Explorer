using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ADB_Explorer.Services;

/// <summary>Finds the newest GitHub release of the app for the Windows or Linux build.</summary>
public static class AppReleases
{
    public enum Platform
    {
        Windows,
        Linux,
    }

    public readonly record struct AppReleaseInfo(Version Version, string? PortableArchiveUrl);

    public static readonly Uri RELEASES_URL = new("https://api.github.com/repos/Alex4SSB/ADB-Explorer/releases");

    /// <summary>The end of the portable archive's name for <paramref name="platform"/> and <paramref name="architecture"/>.</summary>
    public static string ArchiveSuffix(Platform platform, Architecture architecture)
    {
        var arch = architecture is Architecture.Arm64 ? "arm64" : "x64";

        if (platform is Platform.Linux)
            return $"_linux_{arch}.tar.gz";

        return $"_{arch}.7z";
    }

    /// <summary>The archive extension of the other platform, whose releases aren't updates for this one.</summary>
    private static string OtherPlatformExtension(Platform platform) => platform is Platform.Linux ? ".7z" : ".tar.gz";

    /// <summary>Downloads the release list and returns the newest stable release for <paramref name="platform"/>, or null.</summary>
    public static async Task<AppReleaseInfo?> LatestAsync(HttpClient client, Platform platform)
    {
        try
        {
            var json = await client.GetStringAsync(RELEASES_URL).ConfigureAwait(false);
            return FindLatest(json, platform, RuntimeInformation.ProcessArchitecture);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The first release in <paramref name="json"/> (GitHub lists the newest first) that is neither a draft nor a prerelease,
    /// has a version tag, and isn't only for the other platform.
    /// </summary>
    public static AppReleaseInfo? FindLatest(string? json, Platform platform, Architecture architecture)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            if (document.RootElement.ValueKind is not JsonValueKind.Array)
                return null;

            var suffix = ArchiveSuffix(platform, architecture);
            var otherExtension = OtherPlatformExtension(platform);

            foreach (var release in document.RootElement.EnumerateArray())
            {
                if (release.ValueKind is not JsonValueKind.Object
                    || IsTrue(release, "prerelease")
                    || IsTrue(release, "draft"))
                    continue;

                if (StringOf(release, "tag_name") is not { } tag)
                    continue;

                var match = AdbRegEx.RE_GITHUB_VERSION().Match(tag);
                if (!match.Success || !Version.TryParse(match.Value, out var version))
                    continue;

                string? archiveUrl = null;
                var hasOtherPlatformAsset = false;

                if (release.TryGetProperty("assets", out var assets) && assets.ValueKind is JsonValueKind.Array)
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        if (asset.ValueKind is not JsonValueKind.Object || StringOf(asset, "name") is not { } name)
                            continue;

                        if (archiveUrl is null && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                            archiveUrl = StringOf(asset, "browser_download_url");
                        else if (name.EndsWith(otherExtension, StringComparison.OrdinalIgnoreCase))
                            hasOtherPlatformAsset = true;
                    }
                }

                // A release for other platforms only isn't an update for this app
                if (archiveUrl is null && hasOtherPlatformAsset)
                    continue;

                return new(version, archiveUrl);
            }
        }

        return null;
    }

    private static bool IsTrue(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.True;

    private static string? StringOf(JsonElement element, string property)
    {
        if (element.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.String)
            return value.GetString();

        return null;
    }
}

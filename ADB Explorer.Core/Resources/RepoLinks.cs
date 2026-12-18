namespace ADB_Explorer.Resources;

/// <summary>The project's own web pages and GitHub API endpoints, used by both apps.</summary>
public static class RepoLinks
{
    public static readonly Uri GITHUB = new("https://github.com/Alex4SSB/ADB-Explorer");
    public static readonly Uri ISSUES = new("https://github.com/Alex4SSB/ADB-Explorer/issues");
    public static readonly Uri PRIVACY = new("https://github.com/Alex4SSB/ADB-Explorer/blob/master/Privacy.md");
    public static readonly Uri WEBLATE = new("https://hosted.weblate.org/engage/adb-explorer/");
    public static readonly Uri PRIVACY_COMMITS_URL = new("https://api.github.com/repos/Alex4SSB/ADB-Explorer/commits?path=Privacy.md&per_page=1");

    public static Uri ReleaseByTagUrl(string version) => new($"https://api.github.com/repos/Alex4SSB/ADB-Explorer/releases/tags/v{version}");

    public static Uri ReleasePage(string version) => new($"https://github.com/Alex4SSB/ADB-Explorer/releases/tag/v{version}");
}

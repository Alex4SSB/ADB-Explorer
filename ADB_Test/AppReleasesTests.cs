using System;
using System.Linq;
using System.Runtime.InteropServices;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static ADB_Explorer.Services.AppReleases;

namespace ADB_Test;

[TestClass]
public class AppReleasesTests
{
    private const string Url = "https://example.com/";

    private static string Release(string tag, bool draft = false, bool prerelease = false, params string[] assets)
    {
        var list = string.Join(",", assets.Select(a => $$"""{"name":"{{a}}","browser_download_url":"{{Url}}{{a}}"}"""));
        var isDraft = draft ? "true" : "false";
        var isPrerelease = prerelease ? "true" : "false";
        return $$"""{"tag_name":"{{tag}}","draft":{{isDraft}},"prerelease":{{isPrerelease}},"assets":[{{list}}]}""";
    }

    private static string List(params string[] releases) => $"[{string.Join(",", releases)}]";

    [TestMethod]
    public void ArchiveSuffix_PerPlatformAndArchitecture()
    {
        Assert.AreEqual("_x64.7z", ArchiveSuffix(Platform.Windows, Architecture.X64));
        Assert.AreEqual("_arm64.7z", ArchiveSuffix(Platform.Windows, Architecture.Arm64));
        Assert.AreEqual("_linux_x64.tar.gz", ArchiveSuffix(Platform.Linux, Architecture.X64));
        Assert.AreEqual("_linux_arm64.tar.gz", ArchiveSuffix(Platform.Linux, Architecture.Arm64));
    }

    [TestMethod]
    public void FindLatest_SkipsDraftsAndPrereleases()
    {
        var json = List(
            Release("v0.12.0", draft: true, assets: "App_x64.7z"),
            Release("v0.11.5", prerelease: true, assets: "App_x64.7z"),
            Release("v0.11.0", assets: "App_x64.7z"));

        var result = FindLatest(json, Platform.Windows, Architecture.X64);

        Assert.AreEqual(new Version(0, 11, 0), result?.Version);
        Assert.AreEqual(Url + "App_x64.7z", result?.PortableArchiveUrl);
    }

    [TestMethod]
    public void FindLatest_SkipsReleasesOnlyForTheOtherPlatform()
    {
        var json = List(
            Release("v2.0", assets: "App_linux_x64.tar.gz"),
            Release("v1.9", assets: ["App_x64.7z", "App_arm64.7z"]));

        Assert.AreEqual(new Version(1, 9), FindLatest(json, Platform.Windows, Architecture.X64)?.Version);
        Assert.AreEqual(Url + "App_arm64.7z", FindLatest(json, Platform.Windows, Architecture.Arm64)?.PortableArchiveUrl);

        var linux = FindLatest(json, Platform.Linux, Architecture.X64);
        Assert.AreEqual(new Version(2, 0), linux?.Version);
        Assert.AreEqual(Url + "App_linux_x64.tar.gz", linux?.PortableArchiveUrl);

        json = List(
            Release("v2.1", assets: "App_x64.7z"),
            Release("v2.0", assets: ["App_x64.7z", "App_linux_x64.tar.gz", "App_linux_arm64.tar.gz"]));

        var arm = FindLatest(json, Platform.Linux, Architecture.Arm64);
        Assert.AreEqual(new Version(2, 0), arm?.Version);
        Assert.AreEqual(Url + "App_linux_arm64.tar.gz", arm?.PortableArchiveUrl);
    }

    [TestMethod]
    public void FindLatest_ReleaseWithoutArchives_HasNoArchiveUrl()
    {
        var result = FindLatest(List(Release("v1.2.3", assets: "App.msixbundle")), Platform.Windows, Architecture.X64);

        Assert.AreEqual(new Version(1, 2, 3), result?.Version);
        Assert.IsNull(result?.PortableArchiveUrl);
    }

    [TestMethod]
    public void FindLatest_InvalidInput_ReturnsNull()
    {
        Assert.IsNull(FindLatest(null, Platform.Linux, Architecture.X64));
        Assert.IsNull(FindLatest("not json", Platform.Linux, Architecture.X64));
        Assert.IsNull(FindLatest("{}", Platform.Linux, Architecture.X64));
        Assert.IsNull(FindLatest("[]", Platform.Linux, Architecture.X64));
        Assert.IsNull(FindLatest(List(Release("latest", assets: "App_x64.7z")), Platform.Windows, Architecture.X64));
    }
}

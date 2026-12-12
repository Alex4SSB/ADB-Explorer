using ADB_Explorer.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class PackageListingTests
{
    [TestMethod]
    public void Parse_WithVersionAndUid_ReadsEveryField()
    {
        var fields = PackageBase.Parse("package:/data/app/~~a1B2==/com.example.app-c3D4==/base.apk=com.example.app versionCode:1203 uid:10234");

        Assert.IsNotNull(fields);
        Assert.AreEqual("com.example.app", fields.Value.Name);
        Assert.AreEqual("/data/app/~~a1B2==/com.example.app-c3D4==/base.apk", fields.Value.Path);
        Assert.AreEqual(1203L, fields.Value.Version);
        Assert.AreEqual(10234L, fields.Value.Uid);
    }

    [TestMethod]
    public void Parse_BeforeAndroid9_HasNoVersionOrUid()
    {
        // Older pm lists only the APK and the package id
        var fields = PackageBase.Parse("package:/system/app/Example/Example.apk=com.example.system");

        Assert.IsNotNull(fields);
        Assert.AreEqual("com.example.system", fields.Value.Name);
        Assert.AreEqual("/system/app/Example/Example.apk", fields.Value.Path);
        Assert.IsNull(fields.Value.Version);
        Assert.IsNull(fields.Value.Uid);
    }

    [TestMethod]
    public void Parse_TrailingCarriageReturn_IsIgnored()
    {
        var fields = PackageBase.Parse("package:/data/app/base.apk=com.example.app versionCode:7 uid:10001\r");

        Assert.AreEqual("com.example.app", fields?.Name);
        Assert.AreEqual(10001L, fields?.Uid);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("Error: could not access the Package Manager")]
    [DataRow("package:com.example.app")]
    public void Parse_OtherLines_AreNull(string line)
    {
        Assert.IsNull(PackageBase.Parse(line));
    }

    [TestMethod]
    public void VersionText_PrefersVersionName()
    {
        var package = new PackageBase("com.example.app", PackageBase.PackageType.User, 10001, 42, "/data/app/base.apk");
        Assert.AreEqual("42", package.VersionText);

        package.VersionName = "4.2.0";
        Assert.AreEqual("4.2.0", package.VersionText);
        Assert.AreEqual("com.example.app", package.DisplayName);

        package.Label = "Example";
        Assert.AreEqual("Example", package.DisplayName);
    }
}

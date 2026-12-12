using ADB_Explorer.Converters;
using ADB_Explorer.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Globalization;

namespace ADB_Test;

/// <summary>The Windows app's own parts of permission editing; the shared ones are in UnixPermissionsTests.</summary>
[TestClass]
public class UnixPermissionsWpfTests
{
    [TestMethod]
    public void SupportsUnixMetadataChanges_RejectsEmptyPath()
    {
        Assert.IsFalse(DriveHelper.SupportsUnixMetadataChanges("", null));
        Assert.IsFalse(DriveHelper.SupportsUnixMetadataChanges(null, null));
    }

    [TestMethod]
    public void PermissionLetterConverterTest()
    {
        var converter = new PermissionLetterConverter();
        Assert.AreEqual("r", converter.Convert(true, typeof(string), "r", CultureInfo.InvariantCulture));
        Assert.AreEqual("-", converter.Convert(false, typeof(string), "r", CultureInfo.InvariantCulture));
        Assert.AreEqual("-", converter.Convert(null, typeof(string), "x", CultureInfo.InvariantCulture));
    }
}

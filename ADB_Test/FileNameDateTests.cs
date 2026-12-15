using System;
using ADB_Explorer.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class FileNameDateTests
{
    [TestMethod]
    public void TryParse_ReadsCameraAndScreenshotNames()
    {
        Assert.IsTrue(FileNameDate.TryParse("IMG_20240131_101500.jpg", out var date));
        Assert.AreEqual(new DateTime(2024, 1, 31, 10, 15, 0), date);

        Assert.IsTrue(FileNameDate.TryParse("VID_20240131.mp4", out date));
        Assert.AreEqual(new DateTime(2024, 1, 31), date);

        Assert.IsTrue(FileNameDate.TryParse("Screenshot_2024-01-31-10-15-00.png", out date));
        Assert.AreEqual(new DateTime(2024, 1, 31, 10, 15, 0), date);

        Assert.IsFalse(FileNameDate.TryParse("notes.txt", out _));
    }

    [TestMethod]
    public void EarlierThanModified_OnlyWhenTheNameIsEarlier()
    {
        Assert.AreEqual(new DateTime(2024, 1, 31), FileNameDate.EarlierThanModified("VID_20240131.mp4", new DateTime(2025, 5, 1)));
        Assert.IsNull(FileNameDate.EarlierThanModified("VID_20240131.mp4", new DateTime(2023, 5, 1)));
        Assert.IsNull(FileNameDate.EarlierThanModified("VID_20240131.mp4", null));
        Assert.IsNull(FileNameDate.EarlierThanModified("notes.txt", new DateTime(2025, 5, 1)));
    }
}

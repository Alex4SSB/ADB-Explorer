#nullable enable

using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class WpfThumbnailPlatformTests
{
    [TestMethod]
    public void CanDecodeImage_ListsBuiltInWicDecoders()
    {
        var platform = new WpfThumbnailPlatform();

        // Built into Windows, so present on any machine, but missing from the registry's decoder list
        Assert.IsTrue(platform.CanDecodeImage(".tiff"));
        Assert.IsTrue(platform.CanDecodeImage(".ICO"));
    }

    [TestMethod]
    public void CanDecodeImage_HeicFollowsHevcCodec()
    {
        var platform = new WpfThumbnailPlatform();

        Assert.AreEqual(NativeMethods.HasVideoDecoder(NativeMethods.MFVideoFormat_HEVC), platform.CanDecodeImage(".heic"));
    }

    [TestMethod]
    public void HasVideoDecoder_FindsBuiltInH264()
    {
        // FOURCC 'H264': Windows ships this decoder
        Assert.IsTrue(NativeMethods.HasVideoDecoder(new("34363248-0000-0010-8000-00aa00389b71")));
    }

    [TestMethod]
    public void CanDecodeImage_RejectsNonImages()
    {
        var platform = new WpfThumbnailPlatform();

        Assert.IsFalse(platform.CanDecodeImage(".txt"));
        Assert.IsFalse(platform.CanDecodeImage(""));
    }
}

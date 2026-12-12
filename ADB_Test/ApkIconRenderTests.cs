using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace ADB_Test;

/// <summary>App icon drawing in Core; ADB_Test.Wpf links this file to run it on the Windows app's SkiaSharp too.</summary>
[TestClass]
public class ApkIconRenderTests
{
    private static int OpaquePixels(SKBitmap bitmap)
    {
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha > 0)
                    count++;
            }
        }

        return count;
    }

    [TestMethod]
    public void DefaultIcon_IsDrawn()
    {
        var bitmap = DefaultAndroidPackageIcon.Render(48);

        Assert.AreEqual(48, bitmap.Width);
        Assert.AreEqual(48, bitmap.Height);
        Assert.IsTrue(OpaquePixels(bitmap) > 48 * 48 / 10, "the robot should cover part of the tile");
    }

    [TestMethod]
    public void GrayscaleIcon_HasNoColor()
    {
        var bitmap = DefaultAndroidPackageIcon.GrayscaleBitmap;

        for (var y = 0; y < bitmap.Height; y += 3)
        {
            for (var x = 0; x < bitmap.Width; x += 3)
            {
                var c = bitmap.GetPixel(x, y);
                if (c.Alpha < 255)
                    continue;

                Assert.IsTrue(System.Math.Abs(c.Red - c.Green) <= 2 && System.Math.Abs(c.Green - c.Blue) <= 2, $"pixel {x},{y} is {c}");
            }
        }
    }

    [TestMethod]
    public void RobotHead_HasRequestedWidth()
    {
        var bitmap = AndroidRobotHeadIcon.Render(64);

        Assert.AreEqual(64, bitmap.Width);
        Assert.IsTrue(OpaquePixels(bitmap) > 0);
    }

    [TestMethod]
    public void Detach_CopiesAndFreezes()
    {
        using var source = new SKBitmap(4, 4, SKColorType.Rgba8888, SKAlphaType.Premul);
        source.Erase(SKColors.Red);

        var copy = ApkVectorIconRenderer.Detach(source);

        Assert.AreNotSame(source, copy);
        Assert.IsTrue(copy.IsImmutable);
        Assert.AreEqual(SKColors.Red, copy.GetPixel(1, 1));
    }
}

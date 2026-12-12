#nullable enable

using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;

namespace ADB_Test;

/// <summary>The shared thumbnail cache's reading of the device's media database.</summary>
[TestClass]
public class ThumbnailStoreTests
{
    [TestMethod]
    public void LocalImage_EmptyFileIsNoThumbnail()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"adbx-thumb-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);

        try
        {
            var empty = Path.Combine(dir, "34.jpg");
            var image = Path.Combine(dir, "35.jpg");
            File.WriteAllBytes(empty, []);
            File.WriteAllBytes(image, [0xFF, 0xD8, 0xFF]);

            Assert.IsFalse(ThumbnailStore.HasLocalImage(empty));
            Assert.IsTrue(ThumbnailStore.HasLocalImage(image));
            Assert.IsFalse(ThumbnailStore.HasLocalImage(Path.Combine(dir, "36.jpg")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [TestMethod]
    public void Csv_RoundTripsEveryEntry()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"adbx-thumb-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);

        try
        {
            var map = ThumbnailStore.ParseThumbnailMap(
                "Row: 0 _id=1234, _data=/storage/emulated/0/DCIM/Camera/IMG_1.jpg, resolution=4000×3000, f_number=1.8, iso=200, exposure_time=0.008\n"
                + "Row: 1 _id=1235, _data=/storage/emulated/0/Pictures/a b.png, resolution=NULL, f_number=NULL, iso=NULL, exposure_time=NULL\n",
                MediaType.images).ToDictionary();

            var path = Path.Combine(dir, "thumbs.csv");
            ThumbnailStore.WriteThumbsCsv(path, map);
            var read = ThumbnailStore.ReadThumbsCsv(path);

            CollectionAssert.AreEquivalent(map, read);

            // One line per entry, with no trailing line break, as the file has always been written
            Assert.HasCount(2, File.ReadAllLines(path));
            Assert.IsFalse(File.ReadAllText(path).EndsWith('\n'));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [TestMethod]
    public void MediaDatabase_ImageRowsGiveIdPathAndData()
    {
        const string output = "Row: 0 _id=1234, _data=/storage/emulated/0/DCIM/Camera/IMG_1.jpg, resolution=4000×3000, f_number=1.8, iso=200, exposure_time=0.008\n"
            + "Row: 1 _id=1235, _data=/storage/emulated/0/Pictures/a b.png, resolution=NULL, f_number=NULL, iso=NULL, exposure_time=NULL\n";

        var map = ThumbnailStore.ParseThumbnailMap(output, MediaType.images).ToDictionary();

        Assert.HasCount(2, map);

        var photo = map["/storage/emulated/0/DCIM/Camera/IMG_1.jpg"];
        Assert.AreEqual("1234.jpg", photo.Id);
        Assert.AreEqual(".thumbnails", photo.LocalFolder);
        Assert.AreEqual(new MediaResolution(4000, 3000), photo.Resolution);
        Assert.AreEqual(1.8, photo.FNumber!.Value, 0.001);
        Assert.AreEqual(200, photo.ISO);
        Assert.AreEqual(DateTime.MinValue, photo.LastUpdate);

        // A name with a space, and no data
        var picture = map["/storage/emulated/0/Pictures/a b.png"];
        Assert.AreEqual("1235.jpg", picture.Id);
        Assert.IsNull(picture.Resolution);
        Assert.IsNull(picture.ISO);
    }

    [TestMethod]
    public void MediaDatabase_VideoRowsGiveDurationAndBitrate()
    {
        const string output = "Row: 0 _id=77, _data=/storage/emulated/0/Movies/clip.mp4, resolution=1920x1080, duration=61500, bitrate=8000000\n";

        var video = ThumbnailStore.ParseThumbnailMap(output, MediaType.video).Single().Value;

        Assert.AreEqual(MediaType.video, video.Type);
        Assert.AreEqual(new MediaResolution(1920, 1080), video.Resolution);
        Assert.AreEqual(TimeSpan.FromMilliseconds(61500), video.Duration);
        Assert.AreEqual(8000000, video.Bitrate);
        Assert.AreEqual("00:01:01", video.DurationString);
    }

    [TestMethod]
    public void PixelSizes()
    {
        Assert.AreEqual(ThumbnailStore.ContentIconPixelSize, ThumbnailStore.GetPixelSize(ThumbnailSize.Content));
        Assert.AreEqual(96, ThumbnailStore.GetPixelSize(ThumbnailSize.Large));
        Assert.IsTrue(ThumbnailStore.IsIconLayout(ThumbnailSize.ExtraLarge));
        Assert.IsFalse(ThumbnailStore.IsIconLayout(ThumbnailSize.Content));
    }

    [TestMethod]
    public void PushedMedia_EntriesKeepTheirDataThroughTheCsvAndThumbnails()
    {
        var pushed = new ThumbnailInfo("", MediaType.images, new MediaResolution(4000, 3000), null, DateTime.MinValue, FNumber: 1.8, ISO: 200, ExposureTime: 0.008);
        Assert.IsTrue(pushed.IsInfoOnly);
        Assert.AreEqual(pushed, ThumbnailInfo.FromCsv(pushed.ToCsv()));

        // A thumbnail from the device's media database takes the pushed data, which wins over what it lacks or has
        var device = new ThumbnailInfo("1234.jpg", MediaType.images, new MediaResolution(400, 300), null, DateTime.MinValue, ISO: 100);
        var merged = device.WithMediaInfo(pushed);
        Assert.IsFalse(merged.IsInfoOnly);
        Assert.AreEqual("1234.jpg", merged.Id);
        Assert.AreEqual(new MediaResolution(4000, 3000), merged.Resolution);
        Assert.AreEqual(200, merged.ISO);
        Assert.AreEqual(1.8, merged.FNumber);

        // Data the pushed file doesn't have is left as it was
        Assert.AreEqual(device, device.WithMediaInfo(new ThumbnailInfo("", MediaType.images, null, null, DateTime.MinValue)));
    }
}

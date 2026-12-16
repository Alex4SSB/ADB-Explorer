#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ADB_Test;

/// <summary>The preview pane with thumbnails off and on: the thumbnails note, its settings link, and media never read as text.</summary>
public partial class WpfDeviceUiTests
{
    private const string Photo = "photo.jpg";
    // Text bytes with no NUL: before media was excluded, the preview showed them in the text editor
    private const string Video = "clip.mp4";

    // A custom thumbnail pull and decode of a tiny photo
    private static readonly TimeSpan PreviewTimeout = TimeSpan.FromSeconds(10);

    private static string MediaFolder => $"{_root}-media";

    [TestMethod]
    public void Preview_ThumbsOff_PhotoShowsNoteAndLinkOpensIconsSettings()
    {
        OpenMedia("Off");

        try
        {
            Select(Photo);
            Assert.AreEqual("thumbsOff", WaitPreview(r => r == "thumbsOff"));

            Assert.AreEqual("ok", App.Send("thumbsettings"));
            var page = App.SendUntil("page", r => r.StartsWith("SettingsPage"), ActionTimeout);
            Assert.AreEqual($"SettingsPage group={ADB_Explorer.Strings.Resources.S_SETTINGS_GROUP_ICONS} sorted=False", page);
        }
        finally
        {
            App.Send("page explorer");
            App.Send("thumbsmode OnPhotoDir");
        }
    }

    [TestMethod]
    public void Preview_ThumbsTurnedOn_RedrawsAsPhoto()
    {
        OpenMedia("Off");

        try
        {
            Select(Photo);
            Assert.AreEqual("thumbsOff", WaitPreview(r => r == "thumbsOff"));

            Assert.AreEqual("ok", App.Send("thumbsmode IconViewOnly"));
            Assert.AreEqual("photo", WaitPreview(r => r == "photo"), "The preview didn't redraw with the photo");
        }
        finally
        {
            App.Send("thumbsmode OnPhotoDir");
        }
    }

    [TestMethod]
    public void Preview_Video_IsNeverReadAsText()
    {
        OpenMedia("Off");

        try
        {
            Select(Video);
            Assert.AreEqual("thumbsOff", WaitPreview(r => r == "thumbsOff"));

            // Video thumbnails are off in the test settings, so with thumbnails on it's no preview, not text
            Assert.AreEqual("ok", App.Send("thumbsmode IconViewOnly"));
            var preview = WaitPreview(r => r.StartsWith("message"));
            StringAssert.StartsWith(preview, "message");
        }
        finally
        {
            App.Send("thumbsmode OnPhotoDir");
        }
    }

    /// <summary>Puts a photo and a fake video in a folder of their own, sets the thumbnail mode, and opens the folder with the preview pane.</summary>
    private static void OpenMedia(string thumbsMode)
    {
        Shell($"mkdir -p '{MediaFolder}' && printf '%s' '{TinyJpegBase64()}' | base64 -d > '{MediaFolder}/{Photo}' && echo not-a-video > '{MediaFolder}/{Video}'");

        Assert.AreEqual("ok", App.Send($"thumbsmode {thumbsMode}"));
        Assert.AreEqual("ok", App.Send("pane preview"));
        GoTo(MediaFolder, 2);
    }

    private static string WaitPreview(Func<string, bool> done) => App.SendUntil("preview", done, PreviewTimeout);

    private static string TinyJpegBase64()
    {
        var pixels = new byte[16 * 16 * 3];
        Array.Fill(pixels, (byte)0x80);

        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(16, 16, 96, 96, PixelFormats.Rgb24, null, pixels, 16 * 3)));

        using var stream = new MemoryStream();
        encoder.Save(stream);

        return Convert.ToBase64String(stream.ToArray());
    }
}

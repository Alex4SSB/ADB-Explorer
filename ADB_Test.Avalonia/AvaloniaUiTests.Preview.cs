using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

/// <summary>The preview pane with thumbnails off and on: the thumbnails note, its settings link, and media never read as text.</summary>
public partial class AvaloniaUiTests
{
    private const string Photo = "photo.png";
    // Text bytes with no NUL: before media was excluded, the preview showed them in the text editor
    private const string Video = "clip.mp4";

    // A 1x1 PNG, decodable by Skia
    private const string TinyPngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    private static string MediaFolder => $"{_root}-media";

    [TestMethod]
    public void Preview_ThumbsOff_PhotoShowsNoteAndLinkOpensIconsSettings()
    {
        WithMedia(() =>
        {
            Select(Photo);
            var pane = App.SendUntil("pane", r => r.Contains("preview=ThumbsOff"), PaneTimeout);
            StringAssert.Contains(pane, "preview=ThumbsOff", pane);

            Assert.AreEqual("ok", App.Send("thumbsettings"));
            var settings = App.SendUntil("settingsgroup", r => r.StartsWith("page=Settings"), ActionTimeout);
            // The test app runs in English, as the other settings tests assume
            Assert.AreEqual("page=Settings group=Icons searching=False", settings);

            Assert.AreEqual("ok", App.Send("page None"));
        });
    }

    [TestMethod]
    public void Preview_ThumbsTurnedOn_RedrawsAsPhoto()
    {
        WithMedia(() =>
        {
            Select(Photo);
            App.SendUntil("pane", r => r.Contains("preview=ThumbsOff"), PaneTimeout);

            SetThumbsMode("IconViewOnly");
            var pane = App.SendUntil("pane", r => r.Contains("preview=Photo"), PaneTimeout);
            StringAssert.Contains(pane, "preview=Photo", pane);
        });
    }

    [TestMethod]
    public void Preview_Video_IsNeverReadAsText()
    {
        WithMedia(() =>
        {
            Select(Video);
            var off = App.SendUntil("pane", r => r.Contains("preview=ThumbsOff"), PaneTimeout);
            StringAssert.Contains(off, "preview=ThumbsOff", off);

            // Video thumbnails are off by default, so with thumbnails on it's no preview, not text
            SetThumbsMode("IconViewOnly");
            var on = App.SendUntil("pane", r => r.Contains("preview=Message"), PaneTimeout);
            StringAssert.Contains(on, "preview=Message", on);
        });
    }

    /// <summary>Opens a folder holding a photo and a fake video with the preview pane and thumbnails off, then restores everything.</summary>
    private static void WithMedia(Action test)
    {
        Shell($"mkdir -p '{MediaFolder}' && printf '%s' '{TinyPngBase64}' | base64 -d > '{MediaFolder}/{Photo}' && echo not-a-video > '{MediaFolder}/{Video}'");
        SetThumbsMode("Off");

        try
        {
            WithPane("preview", () =>
            {
                GoTo(MediaFolder, 2);
                test();
            });
        }
        finally
        {
            App.Send("page None");
            App.Send("thumbsmode Off");
            Shell($"rm -rf '{MediaFolder}'");
        }
    }

    /// <summary>The command answers with the mode it replaced, or an error.</summary>
    private static void SetThumbsMode(string mode)
    {
        var reply = App.Send($"thumbsmode {mode}");

        Assert.IsFalse(reply.StartsWith("error"), reply);
    }
}

using System.Globalization;
using ADB_Explorer.Platform.Linux;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class LinuxMimeIconsTests
{
    private const string Globs2 = """
        # This file was automatically generated
        50:image/png:*.png
        50:application/gzip:*.gz
        50:application/x-compressed-tar:*.tar.gz
        50:text/x-makefile:Makefile:cs
        50:text/x-c++src:*.C:cs
        50:text/x-csrc:*.c:cs
        10:text/x-readme:README*
        50:application/vnd.android.package-archive:*.apk
        """;

    private const string GenericIcons = """
        image/png:image-x-generic
        application/vnd.android.package-archive:package-x-generic
        """;

    private const string Icons = "application/x-compressed-tar:package-x-tar\n";

    private static MimeIcons Create() => new([Globs2], [GenericIcons], [Icons]);

    [TestMethod]
    public void MatchesSuffixCaseInsensitively()
    {
        var mime = Create();

        Assert.AreEqual("image/png", mime.MimeTypeOf("photo.png"));
        Assert.AreEqual("image/png", mime.MimeTypeOf("PHOTO.PNG"));
    }

    [TestMethod]
    public void LongestSuffixWins()
    {
        Assert.AreEqual("application/x-compressed-tar", Create().MimeTypeOf("backup.tar.gz"));
    }

    [TestMethod]
    public void CaseSensitiveGlobsMatchExactCaseOnly()
    {
        var mime = Create();

        Assert.AreEqual("text/x-c++src", mime.MimeTypeOf("main.C"));
        Assert.AreEqual("text/x-csrc", mime.MimeTypeOf("main.c"));
        Assert.AreEqual("text/x-makefile", mime.MimeTypeOf("Makefile"));
        Assert.AreEqual(MimeIcons.FallbackMimeType, mime.MimeTypeOf("makefile"));
    }

    [TestMethod]
    public void ComplexGlobsAndFallback()
    {
        var mime = Create();

        Assert.AreEqual("text/x-readme", mime.MimeTypeOf("README.md"));
        Assert.AreEqual(MimeIcons.FallbackMimeType, mime.MimeTypeOf("no_extension"));
    }

    [TestMethod]
    public void IconNamesFollowTheSpecOrder()
    {
        var mime = Create();

        CollectionAssert.AreEqual(
            new[] { "application-vnd.android.package-archive", "package-x-generic", "application-x-generic", "text-x-generic", "unknown" },
            mime.IconNames("app.apk"));
        CollectionAssert.AreEqual(
            new[] { "package-x-tar", "application-x-compressed-tar", "application-x-generic", "text-x-generic", "unknown" },
            mime.IconNames("a.tar.gz"));
        CollectionAssert.AreEqual(
            new[] { "image-png", "image-x-generic", "application-x-generic", "text-x-generic", "unknown" },
            mime.IconNames("a.png"));
    }

    private const string PngXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <mime-type xmlns="http://www.freedesktop.org/standards/shared-mime-info" type="image/png">
          <comment>PNG image</comment>
          <comment xml:lang="de">PNG-Bild</comment>
          <comment xml:lang="pt_BR">Imagem PNG</comment>
        </mime-type>
        """;

    [TestMethod]
    public void DescriptionPicksTheCultureLanguage()
    {
        Assert.AreEqual("Imagem PNG", MimeIcons.ParseComment(PngXml, new CultureInfo("pt-BR")));
        Assert.AreEqual("PNG-Bild", MimeIcons.ParseComment(PngXml, new CultureInfo("de-AT")));
        Assert.AreEqual("PNG image", MimeIcons.ParseComment(PngXml, new CultureInfo("fr-FR")));
        Assert.AreEqual("PNG image", MimeIcons.ParseComment(PngXml, CultureInfo.InvariantCulture));
    }
}

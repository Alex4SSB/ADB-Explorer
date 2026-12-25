using System;
using System.Collections.Generic;
using System.Linq;
using ADB_Explorer.Platform.Linux;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class LinuxDesktopThemeTests
{
    [TestMethod]
    public void CinnamonAndMateUseTheirOwnSchemas()
    {
        Assert.AreEqual("org.cinnamon.desktop.interface", DesktopAppearance.InterfaceSchema("X-Cinnamon"));
        Assert.AreEqual("org.mate.interface", DesktopAppearance.InterfaceSchema("MATE"));
        Assert.IsNull(DesktopAppearance.InterfaceSchema("ubuntu:GNOME"));
        Assert.IsNull(DesktopAppearance.InterfaceSchema(null));
    }

    [TestMethod]
    public void ParsesGSettingsStrings()
    {
        Assert.AreEqual("Mint-Y-Aqua", DesktopAppearance.ParseGSettingsString("'Mint-Y-Aqua'\n"));
        Assert.IsNull(DesktopAppearance.ParseGSettingsString("''"));
        Assert.IsNull(DesktopAppearance.ParseGSettingsString(null));
    }

    [TestMethod]
    public void IconThemeChainFollowsInherits()
    {
        Dictionary<string, string[]> inherits = new()
        {
            ["Mint-Y-Aqua"] = ["Mint-Y", "Adwaita", "hicolor"],
            ["Mint-Y"] = ["Adwaita", "gnome", "hicolor"],
        };

        var chain = IconThemePaths.Chain("Mint-Y-Aqua", name => inherits.GetValueOrDefault(name, [])).ToList();

        CollectionAssert.AreEqual(new[] { "Mint-Y-Aqua", "Mint-Y", "Adwaita", "gnome", "hicolor" }, chain);
    }

    [TestMethod]
    public void IconThemesAreFoundInTheXdgDataDirs()
    {
        var roots = IconThemePaths.Roots("/home/user", ["/home/user/.local/share", "/snap/app/x1/data-dir", "/usr/share"])
            .Select(root => root.Replace('\\', '/'));

        // Windows joins paths with a backslash, so the same folders differ until normalized
        if (OperatingSystem.IsWindows())
            roots = roots.Distinct();

        CollectionAssert.AreEqual(new[]
        {
            "/home/user/.local/share/icons", "/home/user/.icons", "/snap/app/x1/data-dir/icons",
            "/usr/share/icons", "/usr/local/share/icons",
        }, roots.ToList());
    }

    [TestMethod]
    public void ParsesInheritsOfTheIconThemeGroup()
    {
        string[] lines = ["[Icon Theme]", "Name=Mint-Y-Aqua", "Inherits=Mint-Y, Adwaita,hicolor", "", "[places/16]", "Inherits=x"];

        CollectionAssert.AreEqual(new[] { "Mint-Y", "Adwaita", "hicolor" }, IconThemePaths.ParseInherits(lines));
    }

    [TestMethod]
    public void ReadsContextFirstThemeDirectories()
    {
        string[] lines =
        [
            "[Icon Theme]", "Directories=places/48,places/48@2x,places/scalable", "ScaledDirectories=places/48@2x",
            "[places/48]", "Size=48", "Type=Fixed",
            "[places/48@2x]", "Size=48", "Scale=2", "Type=Fixed",
            "[places/scalable]", "Size=64", "Type=Scalable",
        ];

        var directories = IconThemePaths.ParseDirectories(lines);

        CollectionAssert.AreEqual(
            new[] { new IconThemeDirectory("places/48", 48, false), new IconThemeDirectory("places/48@2x", 96, false), new IconThemeDirectory("places/scalable", 64, true) },
            directories.ToArray());
    }

    [TestMethod]
    public void ReadsTheRubberbandRule()
    {
        const string css = """
            @define-color theme_selected_bg_color #35a854;
            /* comment { rubberband } */
            .view .rubberband-child { background-color: red; }
            .view.rubberband, .rubberband, rubberband { border: 1px solid #35a854; background-color: rgba(53, 168, 84, 0.2); }
            """;

        var band = GtkRubberband.Parse(css);

        Assert.IsNotNull(band);
        Assert.AreEqual(new CssColor(0x35, 0xA8, 0x54, 1), band.Border);
        Assert.AreEqual(new CssColor(53, 168, 84, 0.2), band.Fill);
        Assert.AreEqual(0, band.CornerRadius);
    }

    [TestMethod]
    public void ResolvesNamedColorsAndAlpha()
    {
        const string css = """
            @define-color theme_selected_bg_color #4a90d9;
            rubberband { border: 1px solid @theme_selected_bg_color; background-color: alpha(@theme_selected_bg_color, 0.2); border-radius: 3px; }
            """;

        var band = GtkRubberband.Parse(css);

        Assert.IsNotNull(band);
        Assert.AreEqual(new CssColor(0x4A, 0x90, 0xD9, 1), band.Border);
        Assert.AreEqual(0.2, band.Fill!.Value.Alpha, 0.0001);
        Assert.AreEqual(3, band.CornerRadius);
    }

    [TestMethod]
    public void NoRuleIsNoRubberband() => Assert.IsNull(GtkRubberband.Parse(".view { color: red; }"));

    private const string AdwaitaSheet = """
        :root { --standalone-color-oklab: min(l, 0.5) a b; }
        @media (prefers-color-scheme: dark) { :root { --standalone-color-oklab: max(l, 0.85) a b; } }
        @media (prefers-contrast: more) { :root { --accent-bg-color: RGB(255 255 255 / 75%); --standalone-color-oklab: Max(l, 0.85) a b; } }
        :root { --accent-bg-color: @accent_bg_color; --accent-color: oklab(
            from var(--accent-bg-color) var(--standalone-color-oklab)); }
        rubberband { border: 1px solid var(--accent-color); background-color: color-mix(in srgb, var(--accent-color) 20%, transparent); }
        """;

    private const string FileManagerSheet = """
        rubberband {
          border-radius: 6px;
        }

        .files-list-view listview,
        .files-grid-view gridview {
          --accent-bg-color: #959595;
          --accent-color: oklab(from var(--accent-bg-color) var(--standalone-color-oklab));
        }
        """;

    [TestMethod]
    public void ComputesAdwaitaRubberbandFromTheFileManagersAccent()
    {
        var gray = AdwaitaRubberband.ToOklab(new CssColor(0x95, 0x95, 0x95, 1));

        foreach (var (dark, lightness) in new[] { (true, Math.Max(gray.L, 0.85)), (false, Math.Min(gray.L, 0.5)) })
        {
            var band = AdwaitaRubberband.Compute([AdwaitaSheet], [FileManagerSheet], dark, new DesktopAccent(0.9, 0.3, 0));

            Assert.IsNotNull(band, $"dark={dark}");
            var expected = AdwaitaRubberband.FromOklab(lightness, gray.A, gray.B, 1);
            Assert.AreEqual(expected, band.Border, $"dark={dark}");
            Assert.AreEqual(expected with { Alpha = 0.2 }, band.Fill!.Value with { Alpha = Math.Round(band.Fill.Value.Alpha, 4) }, $"dark={dark}");
            Assert.AreEqual(6, band.CornerRadius);
        }
    }

    [TestMethod]
    public void AdwaitaRubberbandFollowsTheDesktopAccentWithoutAnOverride()
    {
        var band = AdwaitaRubberband.Compute([AdwaitaSheet], [], dark: false, new DesktopAccent(53 / 255.0, 132 / 255.0, 228 / 255.0));

        Assert.IsNotNull(band);
        var accent = AdwaitaRubberband.ToOklab(new CssColor(53, 132, 228, 1));
        Assert.AreEqual(AdwaitaRubberband.FromOklab(Math.Min(accent.L, 0.5), accent.A, accent.B, 1), band.Border);
        Assert.AreEqual(0, band.CornerRadius);
    }

    [TestMethod]
    public void PicksTheSchemesSheets()
    {
        Dictionary<string, string> sheets = new()
        {
            ["/s/base.css"] = "base",
            ["/s/defaults-dark.css"] = "dark",
            ["/s/defaults-light.css"] = "light",
            ["/s/base-hc.css"] = "hc",
            ["/s/default-dark-yaru-default.css"] = "yaru dark",
            ["/s/default-dark-yaru-red.css"] = "yaru red",
            ["/s/default-light-yaru-default.css"] = "yaru light",
        };

        CollectionAssert.AreEquivalent(new[] { "base", "dark", "yaru dark" }, AdwaitaRubberband.SelectSheets(sheets, dark: true).ToArray());
        CollectionAssert.AreEquivalent(new[] { "base", "light", "yaru light" }, AdwaitaRubberband.SelectSheets(sheets, dark: false).ToArray());
    }

    /// <summary>On Linux with ADBX_TEST_NAUTILUS and ADBX_TEST_LIBADWAITA set: the real binaries' band.</summary>
    [TestMethod]
    public void ReadsTheRubberbandFromRealBinaries()
    {
        var program = System.Environment.GetEnvironmentVariable("ADBX_TEST_NAUTILUS");
        var library = System.Environment.GetEnvironmentVariable("ADBX_TEST_LIBADWAITA");
        if (!System.OperatingSystem.IsLinux() || string.IsNullOrEmpty(program) || string.IsNullOrEmpty(library))
            Assert.Inconclusive("Set ADBX_TEST_NAUTILUS and ADBX_TEST_LIBADWAITA on Linux");

        foreach (var dark in new[] { true, false })
        {
            var band = AdwaitaRubberband.ForFiles(program, library, dark, null);
            Assert.IsNotNull(band, $"dark={dark}");
            Assert.IsNotNull(band.Border);
            Assert.IsNotNull(band.Fill);
        }
    }

    /// <summary>On a system with Mint-Y-Sand: its folder comes from its own context-first folders, not Adwaita.</summary>
    [TestMethod]
    public void FindsMintYFolderIcons()
    {
        if (!System.IO.Directory.Exists("/usr/share/icons/Mint-Y-Sand"))
            Assert.Inconclusive("Mint-Y-Sand isn't installed");

        var folder = ThemeIcon.FindFile("Mint-Y-Sand", 48, "folder");
        var documents = ThemeIcon.FindFile("Mint-Y-Sand", 48, "folder-documents");

        StringAssert.StartsWith(folder, "/usr/share/icons/Mint-Y-Sand/places/48/");
        StringAssert.StartsWith(documents, "/usr/share/icons/Mint-Y");
    }

    [TestMethod]
    public void ReadsEveryBitmapOfAnIcon()
    {
        // Two images: 2x2 at 24 bits with the top-left pixel masked out, 1x1 at 8 bits from a palette
        static byte[] Dib(int size, int bpp, byte[] palette, byte[] pixels, byte[] mask)
        {
            var header = new byte[40];
            BitConverter.GetBytes(40).CopyTo(header, 0);
            BitConverter.GetBytes(size).CopyTo(header, 4);
            BitConverter.GetBytes(size * 2).CopyTo(header, 8);
            BitConverter.GetBytes((short)1).CopyTo(header, 12);
            BitConverter.GetBytes((short)bpp).CopyTo(header, 14);
            return [.. header, .. palette, .. pixels, .. mask];
        }

        // Bottom row first; each row padded to 4 bytes
        var big = Dib(2, 24, [], [0, 0, 255, 0, 255, 0, 0, 0, /* top: */ 255, 0, 0, 255, 255, 255, 0, 0], [0, 0, 0, 0, /* top: */ 0x80, 0, 0, 0]);
        var palette = new byte[256 * 4];
        palette[4 * 7 + 1] = 200;
        var small = Dib(1, 8, palette, [7, 0, 0, 0], [0, 0, 0, 0]);

        List<byte> ico = [0, 0, 1, 0, 2, 0];
        var offset = 6 + 32;
        foreach (var (size, data) in new[] { (2, big), (1, small) })
        {
            ico.AddRange([(byte)size, (byte)size, 0, 0, 1, 0, 0, 0]);
            ico.AddRange(BitConverter.GetBytes(data.Length));
            ico.AddRange(BitConverter.GetBytes(offset));
            offset += data.Length;
        }

        ico.AddRange(big);
        ico.AddRange(small);

        var (frames, pngs) = IcoFrames.Read([.. ico]);

        Assert.HasCount(2, frames);
        Assert.IsEmpty(pngs);
        CollectionAssert.AreEqual(new uint[] { 0x000000FF, 0xFFFFFFFF, 0xFFFF0000, 0xFF00FF00 }, frames[0].Pixels);
        CollectionAssert.AreEqual(new uint[] { 0xFF00C800 }, frames[1].Pixels);
        CollectionAssert.AreEqual(new nint[] { 1, 1, unchecked((nint)0xFF00C800u) }, IcoFrames.NetWmIcon([frames[1]]));
    }
}

using System.Linq;
using ADB_Explorer.Platform.Linux;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class LinuxDesktopAppearanceTests
{
    private const string ReadAllReply =
        "({'org.freedesktop.appearance': {'contrast': <uint32 0>, 'color-scheme': <uint32 1>, 'reduced-motion': <uint32 0>, "
        + "'accent-color': <(0.92941176891326904, 0.35686275362968445, 0.0)>}},)\n";

    [TestMethod]
    public void ParsesSchemeAccentAndContrast()
    {
        var appearance = DesktopAppearance.ParseAppearance(ReadAllReply);

        Assert.AreEqual(DesktopColorScheme.Dark, appearance.ColorScheme);
        Assert.IsFalse(appearance.HighContrast);
        Assert.IsNotNull(appearance.Accent);
        Assert.AreEqual(0.929, appearance.Accent.Value.Red, 0.001);
        Assert.AreEqual(0.357, appearance.Accent.Value.Green, 0.001);
        Assert.AreEqual(0.0, appearance.Accent.Value.Blue, 0.001);
    }

    [TestMethod]
    public void MissingValuesKeepDefaults()
    {
        var appearance = DesktopAppearance.ParseAppearance("({'org.freedesktop.appearance': {'color-scheme': <uint32 2>, 'contrast': <uint32 1>}},)");

        Assert.AreEqual(DesktopColorScheme.Light, appearance.ColorScheme);
        Assert.IsTrue(appearance.HighContrast);
        Assert.IsNull(appearance.Accent);
        Assert.AreEqual(DesktopAppearance.DefaultButtonLayout, appearance.ButtonLayout);
    }

    [TestMethod]
    public void ParsesReadReplyString()
    {
        Assert.AreEqual("Ubuntu Sans 11", DesktopAppearance.ParseString("(<<'Ubuntu Sans 11'>>,)\n"));
        Assert.AreEqual(":minimize,maximize,close", DesktopAppearance.ParseString("(<<':minimize,maximize,close'>>,)"));
        Assert.IsNull(DesktopAppearance.ParseString(null));
    }

    [TestMethod]
    public void SplitsFontDescription()
    {
        Assert.AreEqual(("Ubuntu Sans", 11.0), DesktopAppearance.ParseFont("Ubuntu Sans 11"));
        Assert.AreEqual(("Cantarell", 10.5), DesktopAppearance.ParseFont("Cantarell Bold 10.5"));
        Assert.AreEqual(("Inter", (double?)null), DesktopAppearance.ParseFont("Inter"));
    }

    [TestMethod]
    public void RecognizesRelevantSettingChanges()
    {
        const string prefix = "/org/freedesktop/portal/desktop: org.freedesktop.portal.Settings.SettingChanged ";

        Assert.IsTrue(DesktopAppearanceMonitor.IsRelevantChange(prefix + "('org.freedesktop.appearance', 'color-scheme', <uint32 2>)"));
        Assert.IsTrue(DesktopAppearanceMonitor.IsRelevantChange(prefix + "('org.gnome.desktop.interface', 'font-name', <'Cantarell 11'>)"));
        Assert.IsTrue(DesktopAppearanceMonitor.IsRelevantChange(prefix + "('org.gnome.desktop.wm.preferences', 'button-layout', <'close:'>)"));
        Assert.IsFalse(DesktopAppearanceMonitor.IsRelevantChange(prefix + "('org.gnome.desktop.interface', 'cursor-size', <24>)"));
        Assert.IsFalse(DesktopAppearanceMonitor.IsRelevantChange("/org/freedesktop/portal/desktop: org.freedesktop.portal.Request.Response (uint32 0, @a{sv} {})"));
    }

    [TestMethod]
    public void ParsesSymbolicIcon()
    {
        var icon = SymbolicIcon.Parse("<svg viewBox=\"0 0 16 16\" xmlns=\"http://www.w3.org/2000/svg\"><path d=\"M4 4v8h8V4zm1 1h6v6H5z\" fill=\"gray\"/></svg>");

        Assert.IsNotNull(icon);
        Assert.AreEqual(16, icon.Width);
        Assert.AreEqual("M4 4v8h8V4zm1 1h6v6H5z", icon.Paths.Single().Data);
        Assert.AreEqual(1, icon.Paths.Single().Opacity);
    }

    [TestMethod]
    public void ParsesScaledSymbolicIconWithOpacity()
    {
        const string svg = "<svg viewBox=\"0 0 4.2333 4.2333\" xmlns=\"http://www.w3.org/2000/svg\"><g transform=\"scale(.26458)\">"
            + "<path d=\"m4 6v6h6v-6z\"/><path d=\"m6 4v1h5v5h1v-6z\" opacity=\".5\"/></g></svg>";
        var icon = SymbolicIcon.Parse(svg);

        Assert.IsNotNull(icon);
        Assert.AreEqual(16, icon.Width, 0.01);
        Assert.AreEqual(0.5, icon.Paths[1].Opacity);
        Assert.IsNull(SymbolicIcon.Parse("not svg"));
    }

    [TestMethod]
    public void SplitsButtonLayout()
    {
        var (left, right) = DesktopAppearance.ParseButtonLayout("close,minimize:appmenu");
        CollectionAssert.AreEqual(new[] { "close", "minimize" }, left.ToArray());
        Assert.AreEqual(0, right.Count);

        (left, right) = DesktopAppearance.ParseButtonLayout("appmenu:minimize,maximize,close");
        Assert.AreEqual(0, left.Count);
        CollectionAssert.AreEqual(new[] { "minimize", "maximize", "close" }, right.ToArray());
    }

    [TestMethod]
    public void HighContrastFromPortalOrThemeName()
    {
        // GNOME: the portal's contrast, with dark style on; GTK still draws the light theme
        var gnome = DesktopAppearance.Default with { HighContrast = true, ColorScheme = DesktopColorScheme.Dark, GtkTheme = "HighContrast" };
        Assert.IsTrue(gnome.IsHighContrast);
        Assert.IsFalse(gnome.IsHighContrastInverse);

        // Cinnamon: contrast stays 0, only the theme name says so
        var cinnamon = DesktopAppearance.Default with { GtkTheme = "HighContrastInverse" };
        Assert.IsTrue(cinnamon.IsHighContrast);
        Assert.IsTrue(cinnamon.IsHighContrastInverse);

        var normal = DesktopAppearance.Default with { ColorScheme = DesktopColorScheme.Dark, GtkTheme = "Yaru-dark" };
        Assert.IsFalse(normal.IsHighContrast);
        Assert.IsFalse(normal.IsHighContrastInverse);
    }
}

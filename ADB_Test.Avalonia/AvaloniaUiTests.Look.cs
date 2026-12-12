using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    /// <summary>The window offers the taskbar every size of the app icon, not one bitmap to scale (xprop doesn't print 256).</summary>
    [TestMethod]
    public void Look_WindowHasEveryIconSize()
    {
        var icon = App.WindowProperty("_NET_WM_ICON");
        if (icon.Length == 0)
            Assert.Inconclusive("xprop isn't installed");

        var sizes = string.Join(' ', icon.Split('\n').Where(l => l.Contains("Icon (", StringComparison.Ordinal)).Select(l => l.Trim().TrimEnd(':')));
        foreach (var size in new[] { 16, 24, 32, 48, 64, 128 })
        {
            StringAssert.Contains(sizes, $"Icon ({size} x {size})", $"No {size} px icon in: {sizes}");
        }
    }

    /// <summary>In light themes the side pane is white, as the settings page, so a hovered row stands out.</summary>
    [TestMethod]
    public void Look_LightSidebarIsWhite()
    {
        var look = App.Send("sidebarlook");
        if (Field(look, "variant") != "light")
            Assert.Inconclusive($"Not a light theme: {look}");

        Assert.AreEqual("#ffffffff", Field(look, "pane"), look);
    }
}

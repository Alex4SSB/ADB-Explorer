using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    /// <summary>The settings search, as the Windows app's: cards of every group by their text, and none for nonsense.</summary>
    [TestMethod]
    public void Settings_SearchFindsCardsAcrossGroups()
    {
        Assert.AreEqual("ok", App.Send("page Settings"));

        try
        {
            var found = App.Send("settingssearch adb");
            Assert.AreNotEqual("", found, "Nothing found for adb");
            Assert.IsTrue(found.Split('|').Any(d => d.Contains("adb", StringComparison.OrdinalIgnoreCase)), found);

            Assert.AreEqual("", App.Send("settingssearch qqqzzzxx"));
            Assert.AreEqual("", App.Send("settingssearch "));
        }
        finally
        {
            App.Send("settingssearch ");
            App.Send("page None");
        }
    }
}

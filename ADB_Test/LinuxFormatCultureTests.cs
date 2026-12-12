using System.Collections.Generic;
using ADB_Explorer.Platform.Linux;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class LinuxFormatCultureTests
{
    private static System.Func<string, string?> Env(Dictionary<string, string> values) => name => values.GetValueOrDefault(name);

    [TestMethod]
    public void RegionComesFromLcTime_OverLang()
    {
        var culture = LinuxFormatCulture.Resolve(Env(new() { ["LANG"] = "en_US.UTF-8", ["LC_TIME"] = "en_IL.UTF-8" }), null);

        Assert.AreEqual("en-IL", culture?.Name);
    }

    [TestMethod]
    public void LcAllWins_AndCIsIgnored()
    {
        Assert.AreEqual("de-DE", LinuxFormatCulture.Resolve(Env(new() { ["LC_ALL"] = "de_DE.UTF-8", ["LC_TIME"] = "en_IL.UTF-8" }), null)?.Name);
        Assert.AreEqual("en-IL", LinuxFormatCulture.Resolve(Env(new() { ["LC_ALL"] = "C", ["LANG"] = "en_IL.UTF-8" }), null)?.Name);
        Assert.IsNull(LinuxFormatCulture.Resolve(Env(new() { ["LANG"] = "C.UTF-8" }), null));
    }

    [TestMethod]
    public void ClockFormatSwitchesTimePatterns()
    {
        var us24 = LinuxFormatCulture.Resolve(Env(new() { ["LANG"] = "en_US.UTF-8" }), "24h")!;
        Assert.AreEqual("H:mm:ss", us24.DateTimeFormat.LongTimePattern);

        Assert.AreEqual("h:mm:ss tt", LinuxFormatCulture.Clock("HH:mm:ss", twentyFourHour: false));
        Assert.AreEqual("H:mm", LinuxFormatCulture.Clock("h:mm tt", twentyFourHour: true));
    }

    [TestMethod]
    public void LocaleNamesBecomeCultureNames()
    {
        Assert.AreEqual("en-IL", LinuxFormatCulture.ToCultureName("en_IL.UTF-8"));
        Assert.AreEqual("sr-RS", LinuxFormatCulture.ToCultureName("sr_RS@latin"));
        Assert.IsNull(LinuxFormatCulture.ToCultureName("POSIX"));
    }
}

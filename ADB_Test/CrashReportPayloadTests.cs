using System;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class CrashReportPayloadTests
{
    private sealed class TestPlatform : CrashReportPlatform
    {
        public override string AppDataPath => "";
        public override Version AppVersion => new(1, 2, 3);
        public override string AppDisplayName => "ADB Explorer";
        public override string Environment => "deb";
        public override string OsName => "Linux";
        public override Assembly CollectorUrlAssembly => typeof(TestPlatform).Assembly;
        public override string SettingsFileHint => "~/.config/adb-explorer/settings.json";
        public override string? ViewNameFromType(string declaringTypeFullName) => null;
        public override string? CurrentViewName() => "Settings";
        public override void AddLayoutContext(JsonObject context) => context["tabCount"] = 2;
    }

    [ClassInitialize]
    public static void SetPlatform(TestContext _) => CrashReportService.Platform = new TestPlatform();

    [TestMethod]
    public void Payload_CarriesThePlatformsIdentityAndContext()
    {
        var inner = new NullReferenceException("Object reference not set to an instance of an object.");
        var outer = new TargetInvocationException("Exception has been thrown by the target of an invocation.", inner);

        var json = CrashReportService.BuildPayloadJson(outer, CrashReportService.GetReportableException(outer));
        var root = JsonNode.Parse(json)!;
        var meta = root["meta"]!;

        Assert.AreEqual("1.2.3", meta["app"]!["version"]!.GetValue<string>());
        Assert.AreEqual("deb", meta["app"]!["environment"]!.GetValue<string>());
        Assert.AreEqual("Linux", meta["browser"]!["name"]!.GetValue<string>());
        Assert.AreEqual("/settings", meta["page"]!["id"]!.GetValue<string>());

        var exception = root["exceptions"]![0]!;
        Assert.AreEqual("System.NullReferenceException", exception["type"]!.GetValue<string>());
        Assert.AreEqual(2, exception["context"]!["tabCount"]!.GetValue<int>());
        StringAssert.Contains(exception["context"]!["wrapperException"]!["type"]!.GetValue<string>(), "TargetInvocationException");

        // Compact, as Faro takes it, with no escaped non-ASCII
        Assert.IsFalse(json.Contains('\n'));
        Assert.AreEqual(JsonValueKind.Object, JsonDocument.Parse(json).RootElement.ValueKind);
    }

    [TestMethod]
    public void DialogText_NamesThePlatform()
    {
        var message = CrashDialogText.FormatMessage("boom");

        StringAssert.Contains(message, "boom");
        StringAssert.Contains(message, "A full stack trace has been saved to:");
    }
}

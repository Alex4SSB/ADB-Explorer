using ADB_Explorer.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public static class TestAssemblySetup
{
    /// <summary>
    /// The app's exit hook kills the adb server when the test host exits (with its Wi-Fi transports), unless the settings say not to.
    /// Classes that set their own settings keep <c>KillAdbOnExit = false</c> too.
    /// </summary>
    [AssemblyInitialize]
    public static void Initialize(TestContext _) => Data.Settings = new AppSettings { KillAdbOnExit = false };
}

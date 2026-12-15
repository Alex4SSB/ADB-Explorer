using System.Reflection;
using System.Text.Json.Nodes;

namespace ADB_Explorer.Services;

/// <summary>What each app tells the shared <see cref="CrashReportService"/>: its identity, folders and open views.</summary>
public abstract class CrashReportPlatform
{
    public abstract string AppDataPath { get; }

    public abstract Version AppVersion { get; }

    public abstract string AppDisplayName { get; }

    /// <summary>How the app was installed, as reports group it: "store", "deb" or "portable".</summary>
    public abstract string Environment { get; }

    /// <summary>The OS name in a report's browser block: "Windows" or "Linux".</summary>
    public abstract string OsName { get; }

    /// <summary>The OS version in a report's browser block.</summary>
    public virtual string OsVersion => System.Environment.OSVersion.Version.ToString();

    /// <summary>Whether this build may send reports; the Windows Deploy build only does when installed from the Store.</summary>
    public virtual bool AllowsReporting => true;

    /// <summary>The assembly that embeds <c>FaroCollector.url</c> in release builds.</summary>
    public abstract Assembly CollectorUrlAssembly { get; }

    /// <summary>The view a stack frame's type belongs to, such as "Explorer", or null when it isn't a view's.</summary>
    public abstract string? ViewNameFromType(string declaringTypeFullName);

    /// <summary>The view open now, for an exception whose stack names none.</summary>
    public abstract string? CurrentViewName();

    /// <summary>Where the settings file is, as the crash dialog names it when reports can't be sent.</summary>
    public abstract string SettingsFileHint { get; }

    /// <summary>The crash dialog's note on the saved crash log, or empty for none.</summary>
    public virtual string CrashLogHint(string crashLogPath) => $"""

A full stack trace has been saved to:
{crashLogPath}
""";

    /// <summary>Adds the tabs and split state (never paths). Called from any thread; failures are skipped.</summary>
    public virtual void AddLayoutContext(JsonObject context) { }
}

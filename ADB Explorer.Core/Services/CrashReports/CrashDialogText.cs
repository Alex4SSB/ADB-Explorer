namespace ADB_Explorer.Services;

/// <summary>The crash dialogs' text, shared by both apps. Crash report strings are not translated.</summary>
public static class CrashDialogText
{
    public const string Title = "Unhandled Exception";
    public const string Send = "Send Report";
    public const string Dismiss = "Dismiss";
    public const string SendingTitle = "Sending crash report";
    public const string Sending = "Sending crash report...";

    public const string PrivacyUrl = "https://github.com/Alex4SSB/ADB-Explorer/blob/master/Privacy.md";

    public const string SentDebug =
        "Thank you. Your crash report is being sent.\n\n" +
        "In Grafana Explore → Loki, run:\n" +
        "{service_name=\"ADB Explorer\", kind=\"exception\"}";

    public const string SentRelease =
        """
        Thank you. Your crash report is being sent to Grafana Cloud.

        Task failed successfully...
        """;

    public static string SendFailedDebug =>
        $"Unable to send the crash report. Make sure Grafana Alloy is running on this {(CrashReportService.Platform.OsName == "Windows" ? "PC" : "computer")}, then try again.";

    public const string SendFailedRelease =
        "Unable to send the crash report. Check your internet connection and try again.";

    public static string SentMessage => CrashReportService.UsesLocalCollector ? SentDebug : SentRelease;

    public static string SendFailedMessage => CrashReportService.UsesLocalCollector ? SendFailedDebug : SendFailedRelease;

    public static string FormatMessage(string exceptionMessage)
    {
        var platform = CrashReportService.Platform;
        var optOutHint = CrashReportService.IsConfigured
            ? "To disable this dialog, turn off \"Show crash report dialog\" in Settings → About."
            : $"To disable this message, set '\"ShowMessageOnCrash\": false' in {platform.SettingsFileHint}";

        var crashLogHint = platform.CrashLogHint(CrashReportService.LocalCrashLogPath);

        if (!CrashReportService.IsConfigured)
        {
            return $"""
An unhandled exception occurred, and the application has crashed.
{optOutHint}
{crashLogHint}

{exceptionMessage}
""";
        }

        return $"""
An unhandled exception occurred, and the application has crashed.

If you choose Send Report, diagnostic data is sent to Grafana Cloud (Grafana Labs) to help fix bugs. This may include the exception message, stack trace, app and {platform.OsName} version, and which view was open. Sending is optional — choose Dismiss to send nothing.
Privacy Policy: {PrivacyUrl}
{crashLogHint}

{optOutHint}

{exceptionMessage}
""";
    }
}

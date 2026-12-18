namespace ADB_Explorer.Services;

/// <summary>What the title bar's transfer indicator shows: adb's disk rates and whether the server still answers.</summary>
public static class AdbActivity
{
    public readonly record struct Sample(
        bool ServerUnresponsive,
        string LastResponse,
        string ReadRate,
        string WriteRate,
        bool IsReadActive,
        bool IsWriteActive);

    public static bool ServerUnresponsive =>
        CoreData.Settings.PollDevices
        && DateTime.Now.Subtract(AdbService.LastServerResponse) > AdbExplorerConst.SERVER_RESPONSE_TIMEOUT
        && !AdbService.IsCommandActive
        && !SyncTransferTracker.HasRecentActivity(AdbExplorerConst.SERVER_RESPONSE_TIMEOUT);

    /// <summary>Pull = device→PC = PC disk write; Push = PC→device = PC disk read.</summary>
    public static Sample Take()
    {
        var (pullRate, pushRate) = SyncTransferTracker.Snapshot();
        var unresponsive = ServerUnresponsive;
        double? silence = DateTime.Now.Subtract(AdbService.LastServerResponse).TotalSeconds;
        var lastResponse = $"{Strings.Resources.S_TOOLTIP_UNRESPONSIVE}: {silence.ToTime(digits: 0)}";

        var writeRate = DisplayRate(pullRate);
        var readRate = DisplayRate(pushRate);

        if (unresponsive)
            return new(true, lastResponse, readRate, writeRate, false, false);

        var isCommandActive = AdbService.IsCommandActive;
        var writeActive = isCommandActive || (pullRate > AdbExplorerConst.DISK_WRITE_THRESHOLD && pullRate < AdbExplorerConst.MAX_DISK_DISPLAY_RATE);
        var readActive = isCommandActive || (pushRate > AdbExplorerConst.DISK_READ_THRESHOLD && pushRate < AdbExplorerConst.MAX_DISK_DISPLAY_RATE);

        return new(false, lastResponse, readRate, writeRate, readActive, writeActive);
    }

    private static string DisplayRate(long rate)
    {
        var shown = rate is > 0 and < AdbExplorerConst.MAX_DISK_DISPLAY_RATE ? rate : 0;
        return shown.BytesToSize(true) + "/s";
    }
}

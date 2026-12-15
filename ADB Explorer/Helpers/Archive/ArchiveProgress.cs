namespace ADB_Explorer.Helpers;

/// <summary>
/// Reports archive verbose progress on a file operation using elapsed time (no speed estimate).
/// The operation's <see cref="FileOperation.FilePath"/> display name is left unchanged.
/// </summary>
internal sealed class ArchiveOpProgressSession : IArchiveProgressSink
{
    private readonly FileOperation _op;

    public ArchiveOpProgressSession(FileOperation op, IReadOnlyDictionary<string, long> memberBytes, int phases = 1)
    {
        _op = op;
        Progress = new ArchiveVerboseProgress(memberBytes, phases);
        Start = DateTime.Now;
        Report();
    }

    public static ArchiveOpProgressSession FromToc(
        FileOperation op,
        string deviceId,
        string archivePath,
        CancellationToken cancellationToken,
        int phases = 1)
    {
        var toc = ArchiveListing.GetOrFetchToc(deviceId, archivePath, cancellationToken);
        return new(op, ArchiveVerboseProgress.MemberBytesFromEntries(toc.Entries), phases);
    }

    public ArchiveVerboseProgress Progress { get; }

    public DateTime Start { get; }

    public void OnLine(string line)
    {
        Progress.OnVerboseLine(line, DetectKind(line));
        Report();
    }

    public void OnTarLine(string line)
    {
        Progress.OnVerboseLine(line);
        Report();
    }

    public void OnUnzipLine(string line)
    {
        Progress.OnVerboseLine(line, ArchiveVerboseKind.Unzip);
        Report();
    }

    private static ArchiveVerboseKind DetectKind(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith("inflating:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("extracting:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("creating:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Archive:", StringComparison.OrdinalIgnoreCase))
            return ArchiveVerboseKind.Unzip;

        return ArchiveVerboseKind.Tar;
    }

    public void BeginPhase()
    {
        Progress.BeginPhase();
        Report();
    }

    public void OnCommandFinished()
    {
        Progress.OnCommandFinished();
        Report();
    }

    public void Finish()
    {
        Progress.Finish();
        Report();
    }

    private void Report()
    {
        var label = _op.FilePath?.FullName ?? "";
        var info = new AdbSyncProgressInfo(label, Progress.Percentage, null, Progress.CompletedBytes);
        _op.StatusInfo = new InProgSyncProgressViewModel(
            info,
            Start,
            Progress.TotalBytes,
            Progress.CompletedBytes,
            showElapsedTime: true);
    }
}

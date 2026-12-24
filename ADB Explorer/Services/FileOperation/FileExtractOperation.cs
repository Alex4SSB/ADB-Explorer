namespace ADB_Explorer.Services;

/// <summary>
/// Extracts a selected archive member (file or directory) to a real device path.
/// Used when pasting archive clipboard items onto the device.
/// </summary>
public class FileExtractOperation : AbstractShellFileOperation
{
    public string ArchiveSourcePath { get; }
    public string ArchiveInternalPath { get; }
    public bool IsArchiveDirectory { get; }

    /// <inheritdoc cref="FileMoveOperation.ReplacesTarget"/>
    public bool ReplacesTarget { get; init; }

    /// <inheritdoc cref="FileMoveOperation.SkippedInside"/>
    public IReadOnlyList<string> SkippedInside { get; init; } = [];

    /// <inheritdoc cref="FileMoveOperation.IsShared"/>
    public bool IsShared { get; init; }

    public FileExtractOperation(
        FileClass source,
        SyncFile targetPath,
        LogicalDeviceViewModel device,
        Dispatcher dispatcher)
        : base(source, device, dispatcher)
    {
        if (!ArchivePath.TryParse(source.FullPath, out var archivePath, out var internalPath, device.ID))
            throw new ArgumentException("Source is not an archive path.", nameof(source));

        ArchiveSourcePath = archivePath;
        ArchiveInternalPath = internalPath;
        IsArchiveDirectory = source.IsDirectory;
        TargetPath = targetPath;
        OperationName = OperationType.Extract;
    }

    protected override ValidationHashMode ValidationMode
        => TransferValidation.SharedMode((Device.ID, ArchiveFormats.GetFamily(ArchiveSourcePath)), (Device.ID, ArchiveFamily.None));

    protected override IReadOnlyList<TransferredFile> ListTransferred(CancellationToken cancellationToken)
        => TransferValidation.PlacedFiles(Device.ID, [new(new(ArchiveInternalPath, ArchiveSourcePath), IsArchiveDirectory, TargetPath.FullPath, SkippedInside)], cancellationToken);

    public override void Start()
    {
        BeginInProgress();

        var token = CancelTokenSource!.Token;
        var operationTask = Task.Run(() =>
        {
            var toc = ArchiveListing.GetOrFetchToc(Device.ID, ArchiveSourcePath, CancelTokenSource!.Token);
            var memberBytes = ArchiveVerboseProgress.MemberBytesForSelection(
                toc.Entries,
                ArchiveInternalPath,
                IsArchiveDirectory);
            var session = new ArchiveOpProgressSession(this, memberBytes);

            ArchiveExtract.ExtractSelection(
                Device.ID,
                ArchiveSourcePath,
                ArchiveInternalPath,
                IsArchiveDirectory,
                TargetPath.FullPath,
                CancelTokenSource!.Token,
                session.OnLine,
                ReplacesTarget,
                SkippedInside,
                IsShared);

            session.Finish();
            ValidateWhenDone(token);
        }, token);

        TrackTask(operationTask, "Extract failed");
    }
}

using Vanara.Windows.Shell;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

/// <summary>
/// Adds or replaces members inside a tar archive via extract + repack.
/// Supports device-side paste (copy/move) and Windows push into the archive.
/// </summary>
public class FileArchiveModifyOperation : AbstractShellFileOperation
{
    public string TarArchivePath { get; }
    public string InternalDestDir { get; }
    public IReadOnlyList<FileClass> DeviceSources { get; }
    public IReadOnlyList<ShellItem> WindowsSources { get; }
    public bool IsMove { get; }

    /// <summary>What the user chose for items whose names are taken in the archive.</summary>
    public MergeConflicts.MergeAnswers? Answers { get; private init; }

    private FileArchiveModifyOperation(
        FileClass displaySource,
        SyncFile targetPath,
        LogicalDeviceViewModel device,
        Dispatcher dispatcher,
        string tarArchivePath,
        string internalDestDir,
        IReadOnlyList<FileClass> deviceSources,
        IReadOnlyList<ShellItem> windowsSources,
        OperationType operationType,
        bool isMove)
        : base(displaySource, device, dispatcher)
    {
        TarArchivePath = tarArchivePath;
        InternalDestDir = ArchivePath.NormalizeInternal(internalDestDir);
        DeviceSources = deviceSources;
        WindowsSources = windowsSources;
        IsMove = isMove;
        TargetPath = targetPath;
        OperationName = operationType;
        AltTarget = new(ArchivePath.Join(tarArchivePath, InternalDestDir));
    }

    public static FileArchiveModifyOperation FromDevicePaste(
        IReadOnlyList<FileClass> sources,
        string archiveTargetComposite,
        LogicalDeviceViewModel device,
        Dispatcher dispatcher,
        DragDropEffects cutType,
        MergeConflicts.MergeAnswers? answers = null)
    {
        if (sources.Count == 0)
            throw new ArgumentException("No sources.", nameof(sources));

        if (!ArchivePath.TryParse(archiveTargetComposite, out var archivePath, out var internalDest, device.ID))
            throw new ArgumentException("Target is not an archive path.", nameof(archiveTargetComposite));

        var display = sources[0];
        var target = new SyncFile(
            ArchivePath.Join(archivePath, string.IsNullOrEmpty(internalDest)
                ? display.FullName
                : FileHelper.ConcatPaths(internalDest, display.FullName)),
            display.Type);

        return new(
            display,
            target,
            device,
            dispatcher,
            archivePath,
            internalDest,
            sources,
            [],
            cutType is DragDropEffects.Move ? OperationType.Move : OperationType.Copy,
            isMove: cutType is DragDropEffects.Move)
        {
            Answers = answers,
        };
    }

    public static FileArchiveModifyOperation FromWindowsPush(
        IReadOnlyList<ShellItem> sources,
        string archiveTargetComposite,
        LogicalDeviceViewModel device,
        Dispatcher dispatcher,
        MergeConflicts.MergeAnswers? answers = null)
    {
        if (sources.Count == 0)
            throw new ArgumentException("No sources.", nameof(sources));

        if (!ArchivePath.TryParse(archiveTargetComposite, out var archivePath, out var internalDest, device.ID))
            throw new ArgumentException("Target is not an archive path.", nameof(archiveTargetComposite));

        var first = sources[0];
        var display = new FileClass(first);
        var target = new SyncFile(
            ArchivePath.Join(archivePath, string.IsNullOrEmpty(internalDest)
                ? first.Name
                : FileHelper.ConcatPaths(internalDest, first.Name)),
            first.IsFolder ? FileType.Folder : FileType.File);

        return new(
            display,
            target,
            device,
            dispatcher,
            archivePath,
            internalDest,
            [],
            sources,
            OperationType.Push,
            isMove: false)
        {
            Answers = answers,
        };
    }

    protected override ValidationHashMode ValidationMode
        => TransferValidation.SharedMode((SourceDeviceId, ArchiveFamily.None), (Device.ID, ArchiveFormats.GetFamily(TarArchivePath)));

    protected override IReadOnlyList<TransferredFile>? ListTransferred(CancellationToken cancellationToken)
    {
        FileSpot folder = new(InternalDestDir, TarArchivePath);
        List<TransferredFile> files = [.. TransferValidation.PlacedFiles(Device.ID, DeviceSources.Select(item =>
            new PlacedItem(item.FullPath, item.IsDirectory, folder.Below(item.FullName), Answers?.SkippedInside(item.FullPath, item.FullName) ?? [])), cancellationToken)];

        foreach (var item in WindowsSources)
        {
            // As SilentPush sends it
            var source = SyncFile.FromShell(item, includeContent: true);
            if (Answers?.Filter(source.FullPath, source, '/') is false)
                continue;

            // Virtual files have no path to read them from again
            if (source.IsVirtual)
                return null;

            files.AddRange(TransferValidation.PushedFiles(source, folder.Below(item.Name)));
        }

        return files;
    }

    public override void Start()
    {
        BeginInProgress();

        var token = CancelTokenSource!.Token;
        var operationTask = Task.Run(() =>
        {
            var session = ArchiveOpProgressSession.FromToc(
                this,
                Device.ID,
                TarArchivePath,
                CancelTokenSource!.Token,
                phases: 2);

            ArchiveEditing.AddTarMembers(
                Device.ID,
                TarArchivePath,
                InternalDestDir,
                dest => PopulateOverlay(dest, CancelTokenSource!.Token),
                CancelTokenSource!.Token,
                session.OnLine,
                session.BeginPhase);

            session.Finish();
            ValidateWhenDone(token);

            // A folder with skipped files stays, as they aren't in the archive
            var moved = DeviceSources.Where(f => Answers?.SkippedInside(f.FullPath, f.FullName) is not { Length: > 0 }).ToList();
            if (IsMove && moved.Count > 0 && MayRemoveSource)
                ShellFileOperation.SilentDelete(Device, moved);
        }, token);

        TrackTask(operationTask, "Archive modify failed");
    }

    private void PopulateOverlay(string overlayDest, CancellationToken cancellationToken)
    {
        if (WindowsSources.Count > 0)
        {
            foreach (var item in WindowsSources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ShellFileOperation.SilentPush(Device, item, FileHelper.ConcatPaths(overlayDest, item.Name), cancellationToken, Answers);
            }

            return;
        }

        foreach (var item in DeviceSources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dest = FileHelper.ConcatPaths(overlayDest, item.FullName);

            // Always copy into the staging tree; move deletes sources only after a successful repack.
            // Without answers, what's here was already chosen (it comes from another device).
            var replaces = Answers?.IsReplaced(item.FullPath, item.FullName) is not false;
            if (!DeviceFileCommands.Place(Device.ID, item.FullPath, dest, isMove: false, out var error, replaces, Answers?.SkippedInside(item.FullPath, item.FullName)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw new IOException(error.Trim());
            }
        }
    }
}

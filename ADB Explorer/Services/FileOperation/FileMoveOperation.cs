namespace ADB_Explorer.Services;

public class FileMoveOperation : AbstractShellFileOperation
{
    public string RecycleName = "";
    public string IndexerPath = "";
    public DateTime? DateModified;
    public readonly bool isLink;

    public FileMoveOperation(FileClass filePath, SyncFile targetPath, LogicalDeviceViewModel device, Dispatcher dispatcher, DragDropEffects cutType = DragDropEffects.None)
        : base(filePath, device, dispatcher)
    {
        if (cutType is DragDropEffects.Copy or DragDropEffects.Link)
            OperationName = OperationType.Copy;
        else if (targetPath.FullPath.StartsWith(AdbExplorerConst.RECYCLE_PATH))
        {
            OperationName = OperationType.Recycle;
            AltTarget = new(Navigation.SpecialLocation.RecycleBin);
        }
        else if (filePath.TrashIndex is not null)
        {
            OperationName = OperationType.Restore;
            AltSource = new(Navigation.SpecialLocation.RecycleBin);
        }
        else
            OperationName = OperationType.Move;

        TargetPath = targetPath;
        isLink = cutType is DragDropEffects.Link;
    }

    /// <summary>The user agreed to replace what has the item's name at the target.</summary>
    public bool ReplacesTarget { get; init; }

    /// <summary>Files in the folder the user chose to skip, relative to it; a move leaves them at the source.</summary>
    public IReadOnlyList<string> SkippedInside { get; init; } = [];

    /// <summary>Other folders of this name go to the same target, maybe at the same time, and merge there.</summary>
    public bool IsShared { get; init; }

    /// <summary>A link has nothing to compare, and a move on the device leaves nothing to compare with.</summary>
    private bool IsFileCopy => OperationName is OperationType.Copy && !isLink;

    protected override ValidationHashMode ValidationMode
        => IsFileCopy ? TransferValidation.SharedMode((Device.ID, ArchiveFamily.None)) : ValidationHashMode.None;

    protected override IReadOnlyList<TransferredFile> ListTransferred(CancellationToken cancellationToken)
        => TransferValidation.PlacedFiles(Device.ID, [new(FilePath.FullPath, FilePath.IsDirectory, TargetPath.FullPath, SkippedInside)], cancellationToken);

    public override void Start()
    {
        BeginInProgress();

        if (OperationName is OperationType.Recycle)
        {
            TrashIndexer indexer = new(RecycleBin.NewRecycleName(), FilePath.FullPath, DateTime.Now);
            RecycleName = indexer.RecycleName;
            DateModified = indexer.DateModified;
            TargetPath.UpdatePath(FileHelper.ConcatPaths(TargetPath.ParentPath, RecycleName));
            IndexerPath = indexer.IndexerPath;

            // Core's recycle: writes the index entry, and puts back what a failed move left halfway
            var script = RecycleBin.RecycleScript(indexer, RecycleBin.MayHoldLinks(FilePath.FullPath, Device.ID));
            TrackShellResult(AdbService.ExecuteVoidShellCommand(Device.ID, CancelTokenSource!.Token, script));
            return;
        }
        else if (OperationName is OperationType.Restore)
        {
            RecycleName = FilePath.TrashIndex!.RecycleName;
            IndexerPath = FilePath.TrashIndex!.IndexerPath;

            // Core's restore: creates the folder and merges into an existing one
            TrackShellResult(AdbService.ExecuteVoidShellCommand(Device.ID, CancelTokenSource!.Token, RecycleBin.RestoreScript(FilePath.FullPath, TargetPath.FullPath, FilePath.TrashIndex)));
            return;
        }

        if (OperationName is OperationType.Copy)
            DateModified = DateTime.Now;

        if (isLink)
        {
            TrackShellResult(AdbService.ExecuteVoidShellCommand(Device.ID, CancelTokenSource!.Token, "ln", "-s",
                AdbService.EscapeAdbShellString(FilePath.FullPath),
                AdbService.EscapeAdbShellString(TargetPath.FullPath)));

            return;
        }

        // Core's: merges a folder into an existing one, past the files the user chose to skip
        var place = DeviceFileCommands.PlaceScript(FilePath.FullPath, TargetPath.FullPath, OperationName is OperationType.Move, ReplacesTarget, SkippedInside, IsShared);
        var token = CancelTokenSource!.Token;
        var copy = AdbService.ExecuteVoidShellCommand(Device.ID, token, place);
        TrackShellResult(IsFileCopy && ValidatesWhenDone ? CopyAndValidate(copy, token) : copy);
    }

    private async Task<string> CopyAndValidate(Task<string> copy, CancellationToken cancellationToken)
    {
        var result = await copy.ConfigureAwait(false);
        if (result == "")
            ValidateWhenDone(cancellationToken);

        return result;
    }

    private void TrackShellResult(Task<string> operationTask)
    {
        TrackTask(operationTask, "Move failed", SetParsedShellResult);
    }
}

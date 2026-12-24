using Vanara.Windows.Shell;
using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

internal static partial class FileActionLogic
{
    /// <summary>
    /// Copies top-level members of the selected archive onto the clipboard (context menu only).
    /// </summary>
    public static void CopyArchiveContents()
    {
        if (!TryGetSelectedNavigableArchive(out var archive) || archive is null)
            return;

        var device = Data.ActiveDevice;
        var archivePath = archive.FullPath;
        var token = Data.DeviceCts.Token;

        Task.Run(() =>
        {
            List<FileClass> members;
            try
            {
                members = [.. ArchiveListing.ListEntries(device.ID, archivePath, "", token)
                    .Select(FileClass.GenerateAndroidFile)];
            }
            catch (Exception e)
            {
#if !DEPLOY
                DebugLog.PrintLine($"Copy archive contents failed: {e.Message}");
#endif
                return;
            }

            if (members.Count == 0)
                return;

            App.SafeInvoke(() =>
            {
                CutFiles(members, isCopy: true);
                UpdateFileActions();
            });
        }, token);
    }

    /// <summary>
    /// Extracts top-level members of a selected archive, or of a clipboard archive file, into the current folder.
    /// </summary>
    public static void ExtractArchiveHere()
    {
        if (ActionDevice is not { } device)
            return;

        string? archivePath = null;
        var targetFolder = ActionPath;

        if (TryGetSelectedNavigableArchive(out var selectedArchive))
        {
            archivePath = selectedArchive.FullPath;
            targetFolder = ActionPath;
        }
        else if (FileActionRules.CopiedArchive(Data.CopyPaste, device) is { } copied)
        {
            archivePath = copied;
            targetFolder = GetUiPasteTargetPath();
        }

        if (archivePath is null
            || ArchivePath.IsArchivePath(targetFolder, device.ID)
            || !DriveHelper.IsModificationAllowedAt(targetFolder, device.ID))
            return;

        var token = Data.DeviceCts.Token;

        Task.Run(() =>
        {
            List<FileClass> members;
            try
            {
                members = [.. ArchiveListing.ListEntries(device.ID, archivePath, "", token)
                    .Select(FileClass.GenerateAndroidFile)];
            }
            catch (Exception e)
            {
#if !DEPLOY
                DebugLog.PrintLine($"Extract archive here failed: {e.Message}");
#endif
                return;
            }

            if (members.Count == 0)
                return;

            App.SafeInvoke(() => Data.CopyPaste.VerifyAndPaste(
                DragDropEffects.Copy,
                targetFolder,
                members,
                App.AppDispatcher,
                device,
                Data.CurrentPath));
        }, token);
    }

    /// <summary>
    /// True when the self clipboard holds member paths from <see cref="CopyArchiveContents"/>
    /// for the currently selected archive.
    /// </summary>
    private static bool TryGetSelectedNavigableArchive(out FileClass? archive)
    {
        archive = FileActionRules.SelectedArchive(new ActionContext(ActionList)) as FileClass;

        return archive is not null;
    }
}

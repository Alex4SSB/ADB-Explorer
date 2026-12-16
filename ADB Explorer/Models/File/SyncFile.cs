using Vanara.Windows.Shell;

namespace ADB_Explorer.Models;

/// <summary>The Windows shell side of <see cref="SyncFile"/>: items described by a <see cref="ShellItem"/>, and pulls into Windows folders.</summary>
public static class SyncFileShell
{
    extension(SyncFile)
    {
        public static SyncFile FromShell(ShellItem windowsPath, bool includeContent = false)
        {
            var described = ShellPaths.Describe(windowsPath);
            var (size, modified) = FileHelper.GetShellSizeDate(windowsPath, described.IsFolder);
            SyncFile item = new(described, windowsPath, size, modified);

            if (!windowsPath.IsFileSystem)
            {
                item.IsVirtual = true;
                if (!item.IsDirectory)
                    item.OpenContent = () => ShellItemFiles.OpenContent(item.ShellItem, item.FullPath);
            }

            if (includeContent && item.IsDirectory)
                item.Children = [.. GetFolderTree((ShellFolder)windowsPath)];

            return item;
        }

        public static SyncFile MergeToWindowsPath(SyncFile syncFile, string windowsPath)
        {
            SyncFile copy = new(syncFile);

            copy.UpdatePath(FileHelper.ConcatPaths(windowsPath, FileHelper.WindowsTargetName(syncFile.FullName), '\\'));
            copy.PathType = AbstractFile.FilePathType.Windows;

            return copy;
        }
    }

    private static IEnumerable<SyncFile> GetFolderTree(ShellFolder rootFolder)
    {
        foreach (var child in rootFolder)
        {
            SyncFile syncFile;
            try
            {
                syncFile = SyncFile.FromShell(child);
                syncFile.ProgressUpdates = [new AdbSyncProgressInfo(child.ParsingName, null, null, null)];

                if (child.IsNonArchiveFolder())
                    syncFile.Children = [.. GetFolderTree((ShellFolder)child)];
            }
            catch
            {
                continue;
            }

            yield return syncFile;
        }
    }
}

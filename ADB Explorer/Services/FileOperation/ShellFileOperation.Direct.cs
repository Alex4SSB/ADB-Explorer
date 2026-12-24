using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using Vanara.Windows.Shell;

namespace ADB_Explorer.Services;

public static partial class ShellFileOperation
{
    public static void SilentDelete(LogicalDeviceViewModel device, IEnumerable<FilePath> items)
        => SilentDelete(device, items.Select(item => item.FullPath).ToArray());

    public static void SilentDelete(LogicalDeviceViewModel device, params string[] items)
        => DeviceFileCommands.Delete(device.ID, items, out _);

    public static bool SilentCopy(LogicalDeviceViewModel device, string fullPath, string targetPath, out string stderr, bool throwOnError = false)
    {
        var copied = DeviceFileCommands.Copy(device.ID, fullPath, targetPath, recursive: false, out stderr);
        if (!copied && throwOnError)
            throw new Exception(stderr);

        return copied;
    }

    public static bool SilentCopy(LogicalDeviceViewModel device, string fullPath, string targetPath, bool throwOnError = false)
        => SilentCopy(device, fullPath, targetPath, out _, throwOnError);

    public static bool SilentMove(LogicalDeviceViewModel device, FilePath item, string targetPath) => SilentMove(device, item.FullPath, targetPath);

    public static bool SilentMove(LogicalDeviceViewModel device, string fullPath, string targetPath, bool throwOnError = true)
    {
        var moved = DeviceFileCommands.Move(device.ID, fullPath, targetPath, out var stderr);
        if (!moved && throwOnError)
            throw new Exception(stderr);

        return moved;
    }

    /// <summary>
    /// Pushes a Windows file or folder tree to <paramref name="androidDestPath"/> via AdvancedSharpAdbClient sync
    /// (no classic <c>adb push</c>).
    /// </summary>
    public static void SilentPush(
        LogicalDeviceViewModel device,
        ShellItem windowsItem,
        string androidDestPath,
        CancellationToken cancellationToken = default,
        MergeConflicts.MergeAnswers? answers = null)
    {
        if (windowsItem.IsFileSystem && !File.Exists(windowsItem.ParsingName) && !Directory.Exists(windowsItem.ParsingName))
            throw new FileNotFoundException(Strings.Resources.S_SYNC_FILE_NOT_FOUND, windowsItem.ParsingName);
        
        var source = SyncFile.FromShell(windowsItem, includeContent: true);
        if (answers?.Filter(source.FullPath, source, '/') is false)
            return;

        try
        {
            IEnumerable<SyncFile> files = [source, .. source.AllChildren()];

            var folders = files.Where(f => f.IsDirectory && f != source)
                .Select(f => FileHelper.ConcatPaths(androidDestPath, FileHelper.ExtractRelativePath(f.FullPath, source.FullPath)))
                .ToHashSet();

            if (source.IsDirectory)
                folders.Add(androidDestPath);

            IEnumerable<string> displaced = [androidDestPath, .. answers?.DisplacedBy(source.FullPath, FileHelper.GetParentPath(androidDestPath)) ?? []];
            if (!DeviceFileCommands.ClearOtherKinds(device.ID, displaced, folders.Contains, out var error))
                throw new IOException(error.Trim());

            if (source.IsDirectory)
            {
                var dirPaths = FolderHelper.GetBottomMostFolders(files)
                    .Select(f => FileHelper.ConcatPaths(
                        androidDestPath,
                        FileHelper.ExtractRelativePath(f.FullPath, source.FullPath, false)));

                MakeDirs(device.ID, dirPaths).GetAwaiter().GetResult();
            }

            UnixFileStatus fileMode = UnixFileStatus.AllPermissions | UnixFileStatus.Regular;
            var useSyncV2 = device.SupportsSyncV2;
            var isCanceled = false;
            using var cancelReg = cancellationToken.Register(() => isCanceled = true);

            foreach (var item in files.Where(f => !f.IsDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var targetPath = source.IsDirectory
                    ? FileHelper.ConcatPaths(androidDestPath, FileHelper.ExtractRelativePath(item.FullPath, source.FullPath))
                    : androidDestPath;

                using SyncService service = new(device.DeviceData);
                using var stream = item.OpenRead();

                var lastWriteTime = item.DateModified ?? DateTime.Now;
                service.Push(stream, targetPath, fileMode, lastWriteTime, _ => { }, useSyncV2, in isCanceled);

                // A virtual file's stream has no length
                SyncTransferTracker.AddPushBytes(stream.CanSeek ? stream.Length : item.Size ?? 0);
            }
        }
        finally
        {
            source.ClearAll();
        }
    }

    public static async Task MakeDir(LogicalDeviceViewModel device, string fullPath)
        => await MakeDirs(device.ID, [fullPath]);

    public static async Task TryMakeDir(LogicalDeviceViewModel device, string fullPath)
    {
        try
        {
            await MakeDir(device, fullPath);
        }
        catch
        {
        }
    }

    public static async Task MakeDirs(LogicalDeviceViewModel device, IEnumerable<string> paths)
        => await MakeDirs(device.ID, paths);

    public static Task MakeDirs(string deviceId, IEnumerable<string> paths)
        => DeviceFileCommands.MakeDirs(deviceId, paths);

    public static Task MakeFile(LogicalDeviceViewModel device, string fullPath)
        => DeviceFileCommands.MakeFile(device.ID, fullPath);

    /// <summary>Appends a line; printf, as the device's echo would interpret backslashes in it.</summary>
    public static string ReadAllText(LogicalDeviceViewModel device, params string[] paths)
    {
        if (paths.Length == 0)
            return string.Empty;

        var exitCode = AdbService.ExecuteDeviceAdbShellCommand(device.ID,
                                                               "cat",
                                                               out string stdout,
                                                               out string stderr,
                                                               CancellationToken.None, [.. paths.Select(path => AdbService.EscapeAdbShellString(path))]);

        if (exitCode != 0)
            throw new Exception(stderr);

        return stdout;
    }
}

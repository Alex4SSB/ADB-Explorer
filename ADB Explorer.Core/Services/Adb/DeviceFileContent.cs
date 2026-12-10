using AdvancedSharpAdbClient;

namespace ADB_Explorer.Services;

/// <summary>Reads a device file into memory and writes one back, over the sync protocol, as the preview pane does.</summary>
public static class DeviceFileContent
{
    /// <summary>The file's bytes, or null when the pull fails or is cancelled.</summary>
    public static async Task<MemoryStream?> ReadAsync(LogicalDeviceViewModel device, string path, CancellationToken cancellationToken = default)
    {
        // An archive member is extracted to a staging folder and read from there
        if (ArchivePath.TryParse(path, out var archive, out var member, device.ID) && member.Length > 0)
        {
            var stagingRoot = ArchiveStaging.CreateStagingRoot(device.ID, cancellationToken);
            try
            {
                var staged = PathHelper.ConcatPaths(stagingRoot, PathHelper.GetFullName(member));
                ArchiveExtraction.ExtractSelection(device.ID, archive, member, isDirectory: false, staged, cancellationToken);

                return await ReadAsync(device, staged, cancellationToken);
            }
            catch
            {
                return null;
            }
            finally
            {
                ArchiveStaging.CleanupStaging(device.ID, stagingRoot);
            }
        }

        MemoryStream stream = new();
        using (SyncService service = new(device.Device.DeviceData))
        {
            try
            {
                await service.PullAsync(path, stream, cancellationToken: cancellationToken);
                SyncTransferTracker.AddPullBytes(stream.Position);
            }
            catch
            {
                return null;
            }
        }

        stream.Position = 0;
        return stream;
    }

    /// <summary>Replaces the file with <paramref name="content"/>, keeping <paramref name="permissions"/> (0755 when unknown).</summary>
    public static async Task WriteAsync(LogicalDeviceViewModel device, string path, UnixFileMode? permissions, Stream content, CancellationToken cancellationToken = default)
    {
        content.Position = 0;

        // A tar member is replaced by repacking its archive around the new content
        if (ArchivePath.TryParse(path, out var archive, out var member, device.ID) && member.Length > 0)
        {
            ArchiveEditing.EditTar(device.ID, archive, root =>
            {
                var target = PathHelper.ConcatPaths(root, member);
                WriteAsync(device, target, permissions, content, cancellationToken).GetAwaiter().GetResult();
            }, cancellationToken);

            return;
        }

        using SyncService service = new(device.Device.DeviceData);
        await service.PushAsync(content, path, permissions ?? (UnixFileMode)0x1ED, DateTime.Now, cancellationToken: cancellationToken);
        SyncTransferTracker.AddPushBytes(content.Length);
    }
}

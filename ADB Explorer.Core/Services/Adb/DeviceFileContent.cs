using AdvancedSharpAdbClient;

namespace ADB_Explorer.Services;

/// <summary>Reads a device file into memory and writes one back, over the sync protocol, as the preview pane does.</summary>
public static class DeviceFileContent
{
    /// <summary>The file's bytes, or null when the pull fails or is cancelled.</summary>
    public static async Task<MemoryStream?> ReadAsync(LogicalDeviceViewModel device, string path, CancellationToken cancellationToken = default)
    {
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

        using SyncService service = new(device.Device.DeviceData);
        await service.PushAsync(content, path, permissions ?? (UnixFileMode)0x1ED, DateTime.Now, cancellationToken: cancellationToken);
        SyncTransferTracker.AddPushBytes(content.Length);
    }
}

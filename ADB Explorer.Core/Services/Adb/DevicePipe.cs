using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;

namespace ADB_Explorer.Services;

/// <summary>Copies a file from one device to another, in both apps: pulled and pushed at the same time through a <see cref="SyncPipe"/>.</summary>
public static class DevicePipe
{
    /// <param name="onProgress">Given each side's progress, true for the pull; both sides report at the same time.</param>
    /// <returns>Why the file failed, or null once it made it to the target.</returns>
    public static Exception? CopyFile(
        LogicalDeviceViewModel sourceDevice,
        string sourcePath,
        LogicalDeviceViewModel targetDevice,
        string targetPath,
        long? size,
        DateTime? modified,
        Action<bool, SyncProgressChangedEventArgs> onProgress,
        CancellationToken cancellationToken)
    {
        var isCanceled = cancellationToken.IsCancellationRequested;
        using var registration = cancellationToken.Register(() => isCanceled = true);

        var pipe = new SyncPipe(size);
        Exception? pullError = null;
        Exception? pushError = null;

        // Its own thread, as the push below holds this pool thread for as long as the pull runs
        var pull = Task.Factory.StartNew(() =>
        {
            try
            {
                using SyncService source = new(sourceDevice.DeviceData);
                source.Pull(sourcePath, pipe.Writer, args => onProgress(true, args), sourceDevice.SupportsSyncV2, in isCanceled);

                // A canceled pull just stops, and ending the pipe normally would commit a truncated file
                if (isCanceled)
                    throw new OperationCanceledException();
            }
            catch (Exception e)
            {
                pullError = e;
            }
            finally
            {
                pipe.Complete(pullError);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        try
        {
            using SyncService target = new(targetDevice.DeviceData);
            var fileMode = UnixFileStatus.AllPermissions | UnixFileStatus.Regular;
            target.Push(pipe.Reader, targetPath, fileMode, modified ?? DateTime.Now, args => onProgress(false, args), targetDevice.SupportsSyncV2, in isCanceled);
        }
        catch (Exception e)
        {
            pushError = e;
        }
        finally
        {
            // A pull stuck on a full pipe fails instead of waiting for a push that's gone
            pipe.CloseReader();
        }

        pull.Wait(CancellationToken.None);

        if (pullError is null && pushError is null)
            return null;

        // A source lost mid-file leaves the bytes pushed so far on some devices (sync v2)
        if (pullError is not null && pipe.BytesRead > 0)
            DeviceFileCommands.Delete(targetDevice.ID, [targetPath], out _);

        // A failed push fails the pull too (its pipe closes), so the push's error is the one that explains it.
        // A failed pull reaches the push as an error carrying the pull's message.
        return pushError ?? pullError;
    }
}

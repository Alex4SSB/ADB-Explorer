namespace ADB_Explorer.Services;

/// <summary>Pasting a picture from the system clipboard as a new PNG file: when it's possible, its name, and its local copy.</summary>
public static class ClipboardImage
{
    private static readonly string StagingRoot = Path.Combine(Path.GetTempPath(), "ADB Explorer", "ClipboardPaste");

    /// <summary>Whether the location takes a pasted picture, as it takes a new file.</summary>
    public static bool CanPaste(FileActionsEnableBase actions, bool hasImage, LogicalDeviceViewModel? device)
        => hasImage && actions.NewEnabled && !actions.IsExplorerEditing && device is not null;

    /// <summary>
    /// Whether it can be pasted with these items selected: none, or one that holds others.
    /// The keyboard takes several selected items as none, as with files.
    /// </summary>
    public static bool CanPasteAt(IReadOnlyCollection<FileClassBase> selection, string? deviceId, bool isKeyboard)
    {
        if (selection.Count == 0 || (isKeyboard && selection.Count > 1))
            return true;

        return selection.Count == 1 && ArchiveEditing.IsPasteTarget(selection.First(), deviceId ?? "");
    }

    /// <summary>A name as Windows' screenshot tools give, e.g. "Screenshot 2025-11-22 223048.png", not taken in the folder.</summary>
    public static string FileName(IEnumerable<string> existingNames)
        => PathHelper.DuplicateFile(existingNames, $"{Strings.Resources.S_SCREENSHOT} {DateTime.Now:yyyy-MM-dd HHmmss}.png");

    /// <summary>Where to save the picture until it's pushed, in a folder of its own.</summary>
    public static string NewStagingFile()
    {
        var folder = Path.Combine(StagingRoot, $"{Guid.NewGuid()}");
        Directory.CreateDirectory(folder);

        return Path.Combine(folder, "image.png");
    }

    /// <summary>Gives the local copy the new file's name, for its operation to show, where the PC allows such a name.</summary>
    /// <returns>Its path from now on.</returns>
    public static string NameStagingFile(string path, string name)
    {
        // Windows refuses most of these names, but would take a colon as another file's stream
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return path;

        try
        {
            var named = Path.Combine(Path.GetDirectoryName(path)!, name);
            File.Move(path, named);

            return named;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return path;
        }
    }

    public static void DeleteStagingFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || Path.GetDirectoryName(path) is not { } folder || Path.GetDirectoryName(folder) != StagingRoot)
            return;

        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left in the temp folder
        }
    }

    /// <summary>
    /// Once the push ends, keeps the picture as the file's thumbnail, instead of pulling it back, and deletes the local copy.
    /// Call before the push is queued, so nothing loads a thumbnail of the unfinished file.
    /// </summary>
    /// <param name="writeImage">Saves the picture to the given path, and returns its size.</param>
    public static void FinishWith(FileOperationBase push, LogicalDeviceViewModel device, FileClassBase file, string stagingPath, Func<string, MediaResolution> writeImage)
    {
        var usesThumbs = CoreData.Settings.MaxCustomThumbWeight > 0;
        var isReserved = usesThumbs && ThumbnailStore.TryReserveCustomThumbnailSeed(device.SerialNumber, file);

        push.WhenFinished(status =>
        {
            try
            {
                if (status is FileOperationBase.OperationStatus.Completed && usesThumbs)
                    ThumbnailStore.SeedCustomThumbnail(device, file, writeImage);
            }
            catch (Exception)
            {
                // The thumbnail is pulled from the device later instead
            }

            if (isReserved)
                ThumbnailStore.ReleaseCustomThumbnailSeed(device.SerialNumber, file);

            // A failed push can be retried
            if (status is not FileOperationBase.OperationStatus.Failed)
                DeleteStagingFile(stagingPath);
        });
    }
}

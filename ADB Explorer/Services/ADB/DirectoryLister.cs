namespace ADB_Explorer.Services;

/// <summary>The Core folder listing with the Windows app's items, dialogs, drive restrictions and archive support.</summary>
public class DirectoryLister(LogicalDeviceViewModel device, Func<FileClass, FileClass>? fileManipulator = null)
    : DirectoryLister<FileClass>(device, FileClass.GenerateAndroidFile)
{
    protected override FileClass PrepareItem(FileClass item) => fileManipulator?.Invoke(item) ?? item;

    protected override DriveRestrictions GetRestrictions(string path) => DriveHelper.GetRestrictions(path, Device);

    protected override FileClass BuildLocation(string path, LocationInfo? info, FileClass? source, ShellIdentity? identity, DriveRestrictions restrictions)
        => FileClass.BuildCurrentLocation(path, info, source, identity, restrictions, Device.ID);

    protected override IEnumerable<FileStat> SearchArchiveEntries(string rootPath, string query, CancellationToken cancellationToken)
        => ArchiveHelper.SearchArchiveEntries(Device.ID, rootPath, query, cancellationToken);

    protected override void OnLocationResolved(FileClass location, string path, bool listingComplete)
    {
        if (ArchivePath.IsArchivePath(path, Device.ID)
            && ArchivePath.TryParse(path, out var archivePath, out var internalPath, Device.ID))
        {
            location.EffectiveAccess = ArchiveHelper.CanModify(FileHelper.GetFullName(archivePath), Device.ID)
                ? AccessMask.Read | AccessMask.Write
                : AccessMask.Read;

            if (string.IsNullOrEmpty(internalPath)
                && ArchiveListing.TryGetArchiveSummary(archivePath, out var summary))
            {
                location.CompressedSize = summary.CompressedSize;
                location.CompressionRatio = summary.Ratio;
            }
        }

        if (listingComplete)
            location.FolderViewModel.SetSizeFromListing(FileList);
    }

    protected override void OnLocationApplied() => FileActionLogic.UpdateFileActions();

    /// <summary>A size taken from the listing follows items added or removed later (paste, delete...).</summary>
    protected override void OnListChangedAfterComplete(FileClass location) => location.FolderViewModel.SetSizeFromListing(FileList);

    protected override void ShowListingError(Exception e)
    {
        var message = e.Message;
        if (!string.IsNullOrEmpty(message))
            message += "\n\n";

        App.SafeInvoke(() => DialogService.ShowMessage(message + Strings.Resources.S_LS_ERROR,
                                                       Strings.Resources.S_LS_ERROR_TITLE,
                                                       DialogService.DialogIcon.Critical,
                                                       true,
                                                       copyToClipboard: true,
                                                       error: DialogError.ListDirectoryFailed));
    }
}

namespace ADB_Explorer.Models;

public partial class FileClassBase
{
    /// <summary>
    /// Fills what the selection stat would from the listing, once the owner ids have known names.
    /// Returns false when the stat is still needed.
    /// </summary>
    public bool TryResolveExtraInfoFromListing(LogicalDeviceViewModel? device)
    {
        if (!HasListingStat
            || device is null
            || OwnerUid is not int uid
            || OwnerGid is not int gid
            || !device.TryGetUnixNames(uid, gid, out var user, out var group))
            return false;

        var zone = device.TimeZone;

        User = user;
        Group = group;

        if (LastAccessTime is { } accessTime)
            LastAccessTime = InTimeZone(accessTime, zone);

        // With noatime the access time is never updated, so it stays the time the file was created.
        if (DrivePaths.HasNoAccessTime(FullPath, device))
            CreationTime = LastAccessTime;

        if (ModifiedTime is DateTime modified)
            ModifiedTimeWithOffset = InTimeZone(new DateTimeOffset(modified), zone);

        if (!IsDirectory && Size is long size && size >= 0)
            ShellLsSize ??= size;

        IsCreationTimeResolved = true;
        return true;
    }

    private static DateTimeOffset InTimeZone(DateTimeOffset time, TimeZoneInfo? zone)
    {
        if (zone is null)
            return time.ToLocalTime();

        return TimeZoneInfo.ConvertTime(time, zone);
    }

    /// <summary>Runs <c>stat</c> on the item for its owner, access and creation times, as the details pane shows them.</summary>
    public async Task UpdateExtraInfoAsync(CancellationToken cancellationToken)
    {
        var device = CoreData.GetActiveDevice();
        if (device is null)
            return;

        var path = FullPath;
        var info = await AdbService.GetFileExtraInfoAsync(device.ID, path, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
            return;

        PlatformServices.Dispatcher.Post(() =>
        {
            if (cancellationToken.IsCancellationRequested || path != FullPath || device != CoreData.GetActiveDevice())
                return;

            IsCreationTimeResolved = true;

            if (info is null)
                return;

            User = info.Value.User;
            Group = info.Value.Group;
            OwnerUid = info.Value.OwnerUid ?? OwnerUid;
            OwnerGid = info.Value.OwnerGid ?? OwnerGid;
            LastAccessTime = info.Value.AccessTime;

            // With noatime the access time is never updated, so it stays the time the file was created.
            if (DrivePaths.HasNoAccessTime(FullPath, device))
                CreationTime = info.Value.AccessTime;

            ModifiedTimeWithOffset = info.Value.ModifiedTime;
            ModifiedTime = info.Value.ModifiedTime.LocalDateTime;
            Permissions = info.Value.Permissions;
            device.RecordUnixIdentity(info.Value.User, info.Value.Group, info.Value.OwnerUid, info.Value.OwnerGid);

            if (!IsDirectory && info.Value.Size is long size && size >= 0)
            {
                ShellLsSize = size;
                Size ??= size;
            }
        });
    }
}

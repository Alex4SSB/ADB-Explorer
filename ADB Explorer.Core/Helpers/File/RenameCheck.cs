namespace ADB_Explorer.Helpers;

/// <summary>
/// Which naming rules a new name meets: the rename tooltip's checklist.
/// Shared by the file list and the tree, in both apps.
/// </summary>
public readonly record struct RenameCheck(bool UnixLegal, bool NamingLegal, bool WindowsLegal, bool DriveRootLegal, bool Unique)
{
    /// <summary>The name's legality under each rule set; <see cref="Unique"/> is left true for the caller to check.</summary>
    public static RenameCheck Legality(string name) => new(
        PathHelper.FileNameLegal(name, RenameTarget.Unix),
        PathHelper.FileNameLegal(name, RenameTarget.RestrictedNaming),
        PathHelper.FileNameLegal(name, RenameTarget.Windows),
        PathHelper.FileNameLegal(name, RenameTarget.WinRoot),
        Unique: true);

    /// <param name="siblings">The other names in the folder, without the renamed item's own.</param>
    public static RenameCheck Of(string name, IEnumerable<string> siblings, DriveRestrictions restrictions)
        => Legality(name) with { Unique = IsUnique(name, siblings, restrictions) };

    /// <summary>Whether no sibling has the name, ignoring case where the drive does.</summary>
    public static bool IsUnique(string name, IEnumerable<string> siblings, DriveRestrictions restrictions)
    {
        var comparison = Comparison(restrictions);

        return !siblings.Any(sibling => sibling.Equals(name, comparison));
    }

    public static StringComparison Comparison(DriveRestrictions restrictions) => restrictions.CaseInsensitiveNames
        ? StringComparison.InvariantCultureIgnoreCase
        : StringComparison.InvariantCulture;

    /// <summary>
    /// Whether the item's own folder has no other item with the name, read from the device: search results don't list it.
    /// True when the folder can't be read, so an inconclusive check doesn't block the rename.
    /// </summary>
    /// <exception cref="OperationCanceledException"/>
    public static bool IsUniqueOnDevice(string deviceId, string itemPath, string name, StringComparison comparison, CancellationToken token)
    {
        try
        {
            return !AdbService.ListDirectoryEntries(deviceId, PathHelper.GetParentPath(itemPath), token)
                .Any(entry => entry.FullPath != itemPath && entry.FullName.Equals(name, comparison));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return true;
        }
    }

    /// <summary>Whether a name passing these rules can be used: legal on the device, under its drive's naming rules, and unique.</summary>
    public static bool Allows(bool unixLegal, bool namingLegal, bool unique, DriveRestrictions restrictions)
        => unixLegal && (!restrictions.RestrictedNaming || namingLegal) && unique;

    /// <inheritdoc cref="Allows(bool, bool, bool, DriveRestrictions)"/>
    public bool Allows(DriveRestrictions restrictions) => Allows(UnixLegal, NamingLegal, Unique, restrictions);
}

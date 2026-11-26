namespace ADB_Explorer.Models;

/// <summary>
/// Where a file-browsing session is: device, folder, drive and search origin.
/// The Windows app's <c>FileList</c> adds its listing, selection and action state.
/// </summary>
public class FileListBase
{
    public LogicalDeviceViewModel? Device { get; set; }

    public string Path { get; set; } = "";

    public DriveViewModel? CurrentDrive { get; set; }

    /// <summary>Device path active when this session entered explorer search mode.</summary>
    public string? SearchOriginPath { get; set; }

    /// <summary>Whether the search root allowed modifications when search mode was entered.</summary>
    public bool SearchOriginCanWrite { get; set; }

    /// <summary>Optimized common parent for the current search-mode transfer batch.</summary>
    public string? SearchTransferParent { get; set; }

    /// <summary>
    /// Drive node in the tree, or a folder under the Root (`/`) drive.
    /// Cut/delete of these items is not offered from the tree.
    /// </summary>
    public bool ForbidDestructive { get; set; }

    /// <summary>
    /// Root (`/`) drive card. Paste is not offered onto that node.
    /// Folders under it follow the covering mount's writability.
    /// </summary>
    public bool ForbidPaste { get; set; }

    /// <summary>Saved-location node in the tree — a pinned shortcut, not a real browsable target.</summary>
    public bool ForbidNew { get; set; }

    /// <summary>
    /// When set, enablement uses this instead of the listing's current location.
    /// Tree lists have no listing of the parent folder.
    /// </summary>
    public bool? CanWrite { get; set; }
}

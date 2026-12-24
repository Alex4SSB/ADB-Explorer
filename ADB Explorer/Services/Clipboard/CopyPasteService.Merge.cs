using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Services;

public partial class CopyPasteService
{
    /// <param name="modifiedAfter">Considers only files modified after this device Unix time - the rest are known to be in <paramref name="targetPath"/> already.</param>
    public static SyncFile MergeFolderTree(FileClass folder, string targetPath, IEnumerable<string> filesToReplace, string? deviceId = null, long? modifiedAfter = null)
    {
        StringComparer comparer = StringComparer.InvariantCultureIgnoreCase;

        FolderTree[]? children;
        if (modifiedAfter is null)
            children = folder.GetChildren(deviceId);
        else
        {
            children = FileHelper.GetFolderTree([folder.FullPath], out _, deviceId: deviceId, modifiedAfter: modifiedAfter);

            // Nothing new - listing the whole folder below would undo the point
            if (children.Length == 0)
                return new(folder, children);
        }

        if (children is null || children.Length == 0)
            return folder.GetSyncFile(deviceId);

        var parent = folder.ParentPath;

        var remote = Directory.EnumerateFiles(targetPath, "*", SearchOption.AllDirectories)
            .Select(f => FileHelper.ConcatPaths(parent, FileHelper.ExtractRelativePath(f, targetPath)))
            .ToHashSet(comparer);

        var filesToReplaceSet = filesToReplace.ToHashSet(comparer);

        var tree = children.Where(c => !remote.Contains(c.Name) || filesToReplaceSet.Contains(c.Name)).ToList();

        return new(folder, tree);
    }

    /// <summary>
    /// Finds what collides, with the target or among the items, and asks what to do; no items when canceled.
    /// Matching folders are merged; only nested file collisions are prompted.
    /// </summary>
    /// <param name="device">The target's device, or the source's when the target is a Windows folder.</param>
    /// <param name="sourceDevice">The items' device, when that's another one.</param>
    public static async Task<MergeConflicts.MergeOutcome<FileClass>> MergeFiles(string targetPath, IEnumerable<FileClass> files, LogicalDeviceViewModel? device = null, LogicalDeviceViewModel? sourceDevice = null)
    {
        List<FileClass> items = [.. files];
        if (items.Count == 0)
            return new([], MergeConflicts.MergeAnswers.None);

        device ??= Data.ActiveDevice;
        var target = await MergeTarget.Create(targetPath, device);
        var isOtherDevice = sourceDevice is not null && sourceDevice.ID != device?.ID;

        var outcome = await MergeConflicts.Resolve(
            items,
            Describe,
            targetPath,
            target.GetDest,
            sourceIsLocal: null,
            targetIsLocal: target.Separator is '\\',
            device?.ID,
            target.Comparer,
            rows => PromptConflictResolution(GetCommonParentPath(items.Select(f => f.FullPath)), targetPath, rows, device?.ID),
            sourceDevice?.ID,
            target.GetName,
            isInPlace: f => !isOtherDevice && f.ParentPath == targetPath,
            FileMergeHelper.OpenVirtualFolder);

        return outcome ?? new([], MergeConflicts.MergeAnswers.None);
    }

    private static MergeConflicts.ConflictCandidate Describe(FileClass file)
    {
        long? size = file.Size;
        DateTime? mtimeUtc = file.IsDirectory ? null : file.ModifiedTime?.ToUniversalTime();

        if (!file.IsDirectory
            && file.PathType is FilePathType.Windows
            && File.Exists(file.FullPath))
        {
            try
            {
                var info = new FileInfo(file.FullPath);
                size ??= info.Length;
                mtimeUtc ??= info.LastWriteTimeUtc;
            }
            catch
            { }
        }

        return new(file.FullPath, file.FullName, file.IsDirectory, size, mtimeUtc);
    }

    /// <summary>The paste destination: separator, name comparer, and a lookup of what already exists there.</summary>
    private sealed class MergeTarget
    {
        public required string Path { get; init; }
        public required char Separator { get; init; }
        public required StringComparer Comparer { get; init; }
        public Dictionary<string, FileStat>? AndroidListing { get; init; }

        /// <summary>A device target with restricted naming, where names it refuses may arrive with lookalikes.</summary>
        public bool RestrictedNaming { get; init; }

        public static async Task<MergeTarget> Create(string targetPath, LogicalDeviceViewModel? device)
        {
            var sep = FileHelper.GetSeparator(targetPath);
            var restrictions = DriveHelper.GetRestrictions(targetPath, device);
            var caseSensitive = sep is '/' && restrictions.CaseInsensitiveNames is not true;
            StringComparer comparer = caseSensitive
                ? StringComparer.InvariantCulture
                : StringComparer.InvariantCultureIgnoreCase;

            // A folder that can't be listed has nothing known to collide with
            Dictionary<string, FileStat>? androidListing = null;
            if (sep is '/' && device is not null && !IsExplorerListing(targetPath, device))
                androidListing = await Task.Run(() => MergeConflicts.TryListDeviceFolder(device.ID, targetPath, comparer));

            return new()
            {
                Path = targetPath,
                Separator = sep,
                Comparer = comparer,
                AndroidListing = androidListing,
                RestrictedNaming = sep is '/' && restrictions.RestrictedNaming,
            };
        }

        /// <summary>The name an item gets at the target.</summary>
        public string GetName(string name)
            => Separator is '/' ? FileHelper.DeviceTargetName(name, RestrictedNaming) : FileHelper.WindowsTargetName(name);

        /// <summary>What exists at the target under the name the item would get there.</summary>
        public MergeConflicts.DestEntry GetDest(string name) => Separator is '/'
            ? FileMergeHelper.GetAndroidDestEntry(Path, GetName(name), AndroidListing)
            : MergeConflicts.GetLocalDestEntry(Path, GetName(name));
    }

    /// <summary>The names in a device folder; none when it can't be listed.</summary>
    private static async Task<IEnumerable<string>> GetNamesIn(string targetPath, LogicalDeviceViewModel device)
    {
        if (IsExplorerListing(targetPath, device))
            return Data.DirList?.FileList?.Select(f => f.FullName).ToList() ?? [];

        return (IEnumerable<string>?)(await Task.Run(() => MergeConflicts.TryListDeviceFolder(device.ID, targetPath, StringComparer.Ordinal)))?.Keys ?? [];
    }

    private static bool IsExplorerListing(string targetPath, LogicalDeviceViewModel? device)
    {
        var current = Data.ActiveDevice;
        if (current is null)
            return false;
        if (device is not null && device.ID != current.ID)
            return false;

        return string.Equals(Data.CurrentPath, targetPath, StringComparison.Ordinal);
    }

    private static string GetCommonParentPath(IEnumerable<string> fullPaths)
    {
        var parents = fullPaths
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => FileHelper.GetParentPath(p))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return parents.Count == 0 ? string.Empty : parents[0];
    }

    /// <returns>The keys of the conflicts to replace, or null when canceled.</returns>
    private static async Task<IReadOnlySet<string>?> PromptConflictResolution(
        string sourcePath,
        string targetPath,
        IReadOnlyList<ConflictComparisonInfo> comparisons,
        string? deviceId = null)
    {
        string destination = FileHelper.GetFullName(targetPath);
        if (Data.CurrentDisplayNames.TryGetValue((deviceId ?? Data.ActiveDevice?.ID, targetPath), out var drive))
            destination = drive;

        var message = Strings.Plurals.ConflictingItemsIn(comparisons.Count, destination);

        return await DialogService.ShowConflictResolution(message, comparisons.Count) switch
        {
            MergeConflicts.ConflictResolution.Replace => comparisons.Select(c => c.Key).ToHashSet(StringComparer.Ordinal),
            MergeConflicts.ConflictResolution.SkipConflicts => new HashSet<string>(),
            MergeConflicts.ConflictResolution.PerFile => await DialogService.ShowPerFileConflictResolution(
                comparisons,
                Strings.Plurals.ResolveConflicts(comparisons.Count),
                sourcePath,
                targetPath),
            _ => null,
        };
    }
}
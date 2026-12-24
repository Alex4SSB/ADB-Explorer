using static ADB_Explorer.Models.AbstractFile;

namespace ADB_Explorer.Helpers;

/// <summary>
/// What collides when items are put in a folder, in both apps: matching folders are merged, and only the files
/// in them that are taken are asked about.
/// </summary>
public static class MergeConflicts
{
    public const double IdenticalMtimeToleranceSeconds = 2.0;

    public enum ConflictResolution
    {
        Cancel,
        Replace,
        SkipConflicts,
        PerFile,
    }

    public readonly record struct DestEntry(bool Exists, bool IsDirectory, long? Size, DateTime? MtimeUtc);

    public readonly record struct ConflictCandidate(
        string Key,
        string Name,
        bool IsDirectory,
        long? Size,
        DateTime? MtimeUtc);

    /// <summary>
    /// True when both sides have size and mtime and they match (mtime within tolerance).
    /// Missing date on either side → not identical.
    /// </summary>
    public static bool AreIdenticalForMerge(
        long? srcSize,
        DateTime? srcMtimeUtc,
        long? destSize,
        DateTime? destMtimeUtc)
    {
        if (srcSize is null || destSize is null || srcSize != destSize)
            return false;

        if (srcMtimeUtc is null || destMtimeUtc is null)
            return false;

        var delta = Math.Abs((srcMtimeUtc.Value - destMtimeUtc.Value).TotalSeconds);
        return delta <= IdenticalMtimeToleranceSeconds;
    }

    public static DestEntry GetLocalDestEntry(string targetPath, string name)
    {
        var path = Path.Combine(targetPath, name);
        if (File.Exists(path))
        {
            var info = new FileInfo(path);
            return new(true, false, info.Length, info.LastWriteTimeUtc);
        }

        if (Directory.Exists(path))
            return new(true, true, null, null);

        return new(false, false, null, null);
    }

    public static Dictionary<string, FileStat>? TryListDeviceFolder(string deviceId, string targetPath, StringComparer comparer)
    {
        try
        {
            IEnumerable<FileStat> entries;
            if (ArchivePath.TryParse(targetPath, out var archive, out var inside, deviceId))
                entries = ArchiveListing.ListEntries(deviceId, archive, inside, CancellationToken.None);
            else
                entries = AdbService.ListDirectoryEntries(deviceId, targetPath, CancellationToken.None);

            return entries
                .GroupBy(e => e.FullName, comparer)
                .ToDictionary(g => g.Key, g => g.First(), comparer);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>What a listed device folder has under <paramref name="name"/>.</summary>
    public static DestEntry GetDeviceDestEntry(string name, IReadOnlyDictionary<string, FileStat> listing)
    {
        if (!listing.TryGetValue(name, out var stat))
            return default;

        var isDirectory = stat.Type is FileType.Folder;

        return new(true, isDirectory, isDirectory ? null : stat.Size, stat.ModifiedTime?.ToUniversalTime());
    }

    /// <summary>Whether an item goes to the target: nothing has its name there, a folder merges into it, or it's to be replaced.</summary>
    public static bool IsKept(string name, bool isDirectory, DestEntry dest, IReadOnlySet<string> replaced)
        => !dest.Exists || (isDirectory && dest.IsDirectory) || replaced.Contains(name);

    /// <summary>The files inside the folder <paramref name="name"/> that stay as they are, relative to it.</summary>
    public static string[] SkippedInside(string name, IReadOnlySet<string> replaced, IReadOnlySet<string> conflicts)
        => [.. conflicts.Where(path => path.StartsWith(name + "/", StringComparison.Ordinal) && !replaced.Contains(path)).Select(path => path[(name.Length + 1)..])];

    /// <summary>What was asked about, and what of it is replaced, by path relative to the target.</summary>
    public readonly record struct NameSets(IReadOnlySet<string> Replaced, IReadOnlySet<string> Conflicts);

    /// <summary>The items that go to the target, and what was answered about them.</summary>
    public readonly record struct MergeOutcome<T>(IReadOnlyList<T> Items, MergeAnswers Answers);

    /// <summary>
    /// The answers about items put in a folder. An item is told by its <see cref="ConflictCandidate.Key"/>, its path, as
    /// others may share its name.
    /// </summary>
    public sealed record MergeAnswers(IReadOnlySet<string> Replaced, IReadOnlySet<string> Conflicts)
    {
        /// <summary>Nothing was asked about.</summary>
        public static MergeAnswers None { get; } = new(new HashSet<string>(), new HashSet<string>());

        /// <summary>
        /// The answers of folders that share a name and merge at the target: the same path in each of them is another file.
        /// </summary>
        public IReadOnlyDictionary<string, NameSets>? Own { get; init; }

        /// <summary>The items left out because another one of their name goes instead.</summary>
        public int Dropped { get; init; }

        /// <summary>
        /// What each item replaces that is of another kind (a file by a folder, or the reverse), by its key: paths relative
        /// to the target, which a transfer has to delete first.
        /// </summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>>? Displaced { get; init; }

        /// <summary>The full paths an item needs deleted in <paramref name="targetPath"/> before it's transferred there.</summary>
        public IEnumerable<string> DisplacedBy(string key, string targetPath)
        {
            var separator = PathHelper.GetSeparator(targetPath);

            return (Displaced?.GetValueOrDefault(key) ?? []).Select(path => PathHelper.ConcatPaths(targetPath, path, separator));
        }

        /// <summary>The files and folders that aren't transferred.</summary>
        public int SkippedCount
        {
            get
            {
                var count = Dropped + CountSkipped(new(Replaced, Conflicts));

                return Own is null ? count : count + Own.Values.Sum(CountSkipped);
            }
        }

        private static int CountSkipped(NameSets sets) => sets.Conflicts.Count(path => !sets.Replaced.Contains(path));

        /// <summary>The answers that apply to one item.</summary>
        public NameSets SetsOf(string key)
            => Own?.TryGetValue(key, out var own) is true ? own : new(Replaced, Conflicts);

        /// <summary>Whether an item goes over something of another kind, or another file, that's in the target.</summary>
        public bool IsReplaced(string key, string name) => SetsOf(key).Replaced.Contains(name);

        /// <summary>Whether other folders are merged into the same one as this item.</summary>
        public bool IsShared(string key) => Own?.ContainsKey(key) is true;

        /// <summary>The files inside the folder <paramref name="name"/> that stay as they are, relative to it.</summary>
        public string[] SkippedInside(string key, string name)
        {
            var (replaced, conflicts) = SetsOf(key);

            return MergeConflicts.SkippedInside(name, replaced, conflicts);
        }

        /// <summary>Drops the files the user chose to skip from an item's tree; false when nothing is left.</summary>
        public bool Filter(string key, SyncFile tree, char separator)
        {
            var (replaced, conflicts) = SetsOf(key);

            return FilterSyncTreeByConflictResolution(tree, tree.FullName, replaced, conflicts, separator);
        }
    }

    /// <summary>
    /// Finds what collides, with the target or among the items themselves, asks about it, and leaves out what's skipped;
    /// null when the user cancels.
    /// </summary>
    /// <param name="ask">Shows the conflicts and returns the <see cref="ConflictComparisonInfo.Key"/>s to replace, or null for cancel.</param>
    /// <param name="sourceIsLocal">Whether the items are on this computer; told by their paths' shape when null.</param>
    /// <param name="targetName">The name an item gets in the target, where it isn't its own.</param>
    /// <param name="isInPlace">Items that are already in the target: they aren't asked about, and come first.</param>
    /// <param name="virtualFolder">Opens a local source folder that isn't on the disk.</param>
    public static async Task<MergeOutcome<T>?> Resolve<T>(
        IReadOnlyList<T> items,
        Func<T, ConflictCandidate> describe,
        string targetPath,
        Func<string, DestEntry> getDest,
        bool? sourceIsLocal,
        bool targetIsLocal,
        string? deviceId,
        StringComparer comparer,
        Func<IReadOnlyList<ConflictComparisonInfo>, Task<IReadOnlySet<string>?>> ask,
        string? sourceDeviceId = null,
        Func<string, string>? targetName = null,
        Func<T, bool>? isInPlace = null,
        Func<string, SyncFile?>? virtualFolder = null)
    {
        HashSet<string> none = [];
        List<T> inPlace = isInPlace is null ? [] : [.. items.Where(isInPlace)];
        List<(T Item, ConflictCandidate Candidate)> incoming = [.. items
            .Where(item => isInPlace?.Invoke(item) is not true)
            .Select(item => (Item: item, Candidate: describe(item)))
            .DistinctBy(i => i.Candidate.Key, StringComparer.Ordinal)];

        items = [.. inPlace, .. incoming.Select(i => i.Item)];

        var byName = incoming.GroupBy(i => targetName?.Invoke(i.Candidate.Name) ?? i.Candidate.Name, comparer).ToList();
        var single = byName.Where(g => g.Count() == 1).Select(g => g.First().Candidate).Where(c => getDest(c.Name).Exists).ToList();
        var shared = byName.Where(g => g.Count() > 1).Select(g => g.Select(i => i.Candidate).ToList()).ToList();
        if (single.Count == 0 && shared.Count == 0)
            return new(items, MergeAnswers.None);

        TreeSource trees = new(targetPath, targetIsLocal, deviceId, sourceDeviceId, sourceIsLocal, comparer, virtualFolder);
        Dictionary<string, List<string>> displaced = new(StringComparer.Ordinal);

        // Under the name the item gets in the target
        void Displace(ConflictCandidate candidate, string path)
        {
            if (!displaced.TryGetValue(candidate.Key, out var paths))
                displaced[candidate.Key] = paths = [];

            paths.Add((targetName?.Invoke(candidate.Name) ?? candidate.Name) + path[candidate.Name.Length..]);
        }

        var (comparisons, clashes) = await Task.Run(() =>
        {
            var expanded = ExpandConflicts(single, targetPath, getDest, targetIsLocal, deviceId, comparer,
                sourceDeviceId: sourceDeviceId, sourceIsLocal: sourceIsLocal, virtualFolder: virtualFolder, onUnasked: Displace);
            var groups = shared.Select(candidates => new NameClash(candidates, getDest(candidates[0].Name), trees)).ToList();

            return (expanded, groups);
        });

        List<ConflictComparisonInfo> rows = [.. comparisons.Concat(clashes.SelectMany(c => c.Rows)).OrderBy(r => r.Name, comparer)];
        IReadOnlySet<string> replaced = none;
        if (rows.Count > 0)
        {
            if (await ask(rows) is not { } answer)
                return null;

            replaced = answer;
        }

        var replaceSet = replaced.ToHashSet(comparer);
        var conflicts = comparisons.Select(c => c.Name).ToHashSet(comparer);
        var kept = incoming.Select(i => i.Candidate.Key).ToHashSet(StringComparer.Ordinal);
        kept.ExceptWith(shared.SelectMany(c => c).Select(c => c.Key));
        kept.ExceptWith(single.Where(c => !IsKept(c.Name, c.IsDirectory, getDest(c.Name), replaceSet)).Select(c => c.Key));

        // An item over one of another kind, itself or inside its folder
        var byOwnName = single.ToDictionary(c => c.Name, comparer);
        foreach (var name in comparisons.Where(c => c.IsDirectory && replaceSet.Contains(c.Name)).Select(c => c.Name))
        {
            var end = name.IndexOf(trees.Separator);
            Displace(byOwnName[end < 0 ? name : name[..end]], name);
        }

        Dictionary<string, NameSets> own = new(StringComparer.Ordinal);
        var dropped = 0;
        foreach (var clash in clashes)
        {
            var winners = clash.Decide(replaced, Displace);
            dropped += clash.Count - winners.Count;
            foreach (var (candidate, sets) in winners)
            {
                kept.Add(candidate.Key);
                own[candidate.Key] = sets;
            }
        }

        List<T> placed = [.. inPlace, .. incoming.Where(i => kept.Contains(i.Candidate.Key)).Select(i => i.Item)];

        MergeAnswers answers = new(replaceSet, conflicts)
        {
            Own = own.Count == 0 ? null : own,
            Dropped = dropped,
            Displaced = displaced.ToDictionary(d => d.Key, d => (IReadOnlyList<string>)d.Value, StringComparer.Ordinal),
        };

        return new(placed, answers);
    }

    /// <summary>Lists what's inside folders of the source and the target.</summary>
    private sealed record TreeSource(
        string TargetPath,
        bool TargetIsLocal,
        string? DeviceId,
        string? SourceDeviceId,
        bool? SourceIsLocal,
        StringComparer Comparer,
        Func<string, SyncFile?>? VirtualFolder,
        CancellationToken CancellationToken = default)
    {
        public char Separator => TargetIsLocal ? Path.DirectorySeparatorChar : '/';

        /// <summary>A Windows path tells itself apart from a device's; a Linux one doesn't.</summary>
        public bool IsLocal(string path) => SourceIsLocal ?? (path.Contains('\\') || (path.Length >= 2 && path[1] == ':'));

        public Dictionary<string, DestEntry> OfTarget(string folder)
            => TargetIsLocal ? IndexLocalTree(folder, Comparer) : IndexDeviceTree(folder, DeviceId, Comparer, CancellationToken);

        public Dictionary<string, DestEntry> OfSource(string folder)
        {
            if (IsLocal(folder))
                return IndexLocalTree(folder, Comparer, VirtualFolder);

            return IndexDeviceTree(folder, SourceDeviceId ?? DeviceId, Comparer, CancellationToken);
        }

        public string FolderOf(string path) => PathHelper.GetParentPath(path, IsLocal(path) ? null : SourceDeviceId ?? DeviceId);
    }

    /// <summary>
    /// Items of one name from different folders. The target's own entry, or else the first of them, is what the others are
    /// compared with; one of them takes the name, and folders merge with one file for each path in them.
    /// </summary>
    private sealed class NameClash
    {
        /// <summary>An entry at one path; no owner for the target's.</summary>
        private readonly record struct Holder(ConflictCandidate? Owner, string Path, DestEntry Entry);

        private readonly List<ConflictCandidate> _candidates;
        private readonly DestEntry _dest;
        private readonly TreeSource _trees;

        /// <summary>What holds the shared name, then what holds each path inside the merged folders.</summary>
        private readonly List<Holder> _top;
        private readonly Dictionary<string, List<Holder>> _inside;

        public int Count => _candidates.Count;

        public List<ConflictComparisonInfo> Rows { get; }

        public NameClash(List<ConflictCandidate> candidates, DestEntry dest, TreeSource trees)
        {
            _candidates = candidates;
            _dest = dest;
            _trees = trees;
            _inside = new(trees.Comparer);
            _top = [.. candidates.Select(c => new Holder(c, "", new(true, c.IsDirectory, c.Size, c.MtimeUtc)))];
            if (dest.Exists)
                _top.Insert(0, new(null, "", dest));

            // Folders merge only where a folder already holds the name
            if (_top[0].Entry.IsDirectory)
            {
                if (dest.Exists)
                    AddTree(null, trees.OfTarget(PathHelper.ConcatPaths(trees.TargetPath, candidates[0].Name, trees.Separator)));

                foreach (var folder in candidates.Where(c => c.IsDirectory))
                {
                    AddTree(folder, trees.OfSource(folder.Key));
                }
            }

            Rows = [.. RowsOf(_top), .. _inside.Values.SelectMany(RowsOf)];
        }

        private void AddTree(ConflictCandidate? owner, Dictionary<string, DestEntry> tree)
        {
            foreach (var (path, entry) in tree)
            {
                if (path.Length == 0)
                    continue;

                if (!_inside.TryGetValue(path, out var holders))
                    _inside[path] = holders = [];

                holders.Add(new(owner, path, entry));
            }
        }

        private string NameOf(Holder holder)
        {
            var name = holder.Owner?.Name ?? _candidates[0].Name;
            if (holder.Path.Length == 0)
                return name;

            return PathHelper.ConcatPaths(name, holder.Path.Replace('/', _trees.Separator), _trees.Separator);
        }

        private string KeyOf(Holder holder) => $"{NameOf(holder)}{AdbExplorerConst.ADB_FIELD_SEP}{holder.Owner?.Key}";

        /// <summary>A folder merges into a folder, and inside a merged one it takes a file's place unasked.</summary>
        private static bool IsAsked(Holder holder, Holder first)
            => !holder.Entry.IsDirectory || (holder.Path.Length == 0 && !first.Entry.IsDirectory);

        private IEnumerable<ConflictComparisonInfo> RowsOf(List<Holder> holders)
        {
            var first = holders[0];
            foreach (var holder in holders.Skip(1).Where(h => IsAsked(h, first)))
            {
                var (source, dest) = (holder.Entry, first.Entry);
                var isDirectory = source.IsDirectory || dest.IsDirectory;
                var identical = !isDirectory && AreIdenticalForMerge(source.Size, source.MtimeUtc, dest.Size, dest.MtimeUtc);

                yield return new(
                    NameOf(holder),
                    isDirectory,
                    source.IsDirectory ? null : source.Size,
                    source.IsDirectory ? null : source.MtimeUtc,
                    dest.IsDirectory ? null : dest.Size,
                    dest.IsDirectory ? null : dest.MtimeUtc,
                    identical)
                {
                    Key = KeyOf(holder),
                    Group = NameOf(first),
                    SourceFolder = _trees.FolderOf(holder.Owner!.Value.Key),
                    DestFolder = first.Owner is { } owner ? _trees.FolderOf(owner.Key) : null,
                };
            }
        }

        /// <summary>The one that ends up at the path: the last that was chosen, or the first when none was.</summary>
        private Holder WinnerOf(List<Holder> holders, IReadOnlySet<string> replaced)
        {
            var winner = holders[0];
            foreach (var holder in holders.Skip(1))
            {
                bool wins;
                if (IsAsked(holder, holders[0]))
                    wins = replaced.Contains(KeyOf(holder));
                else
                    wins = !winner.Entry.IsDirectory;

                if (wins)
                    winner = holder;
            }

            return winner;
        }

        /// <summary>The items that are transferred, each with the answers inside it.</summary>
        /// <param name="displace">Told what an item replaces in the target that is of another kind.</param>
        public List<(ConflictCandidate Candidate, NameSets Sets)> Decide(IReadOnlySet<string> replaced, Action<ConflictCandidate, string> displace)
        {
            void CheckKind(List<Holder> holders, Holder winner)
            {
                if (holders[0].Owner is not null || winner.Entry.IsDirectory == holders[0].Entry.IsDirectory)
                    return;

                // Each folder that merges there, as any of them may be the first to arrive
                foreach (var holder in holders.Where(h => h == winner || (h.Entry.IsDirectory && winner.Entry.IsDirectory)))
                {
                    displace(holder.Owner!.Value, NameOf(holder));
                }
            }

            var top = WinnerOf(_top, replaced);
            CheckKind(_top, top);
            var isMerged = _top[0].Entry.IsDirectory && top.Entry.IsDirectory;
            if (!isMerged)
            {
                if (top.Owner is not { } only)
                    return [];

                HashSet<string> name = new(_trees.Comparer);
                if (_dest.Exists)
                    name.Add(only.Name);

                return [(only, new(name, name))];
            }

            List<ConflictCandidate> folders = [.. _candidates.Where(c => c.IsDirectory)];
            var sets = folders.ToDictionary(
                c => c.Key,
                _ => (Replaced: new HashSet<string>(_trees.Comparer), Conflicts: new HashSet<string>(_trees.Comparer)),
                StringComparer.Ordinal);

            // Where a file takes a folder's place, nothing of that folder is transferred
            HashSet<string> filePaths = new(_trees.Comparer);
            foreach (var (path, holders) in _inside.Where(p => p.Value.Count > 1))
            {
                var winner = WinnerOf(holders, replaced);
                CheckKind(holders, winner);
                if (!winner.Entry.IsDirectory && holders.Any(h => h.Entry.IsDirectory))
                    filePaths.Add(path);

                foreach (var holder in holders.Where(h => h.Owner is not null && !h.Entry.IsDirectory))
                {
                    var isWinner = holder == winner;
                    if (isWinner && holder == holders[0])
                        continue;

                    var (chosen, conflicts) = sets[holder.Owner!.Value.Key];
                    conflicts.Add(NameOf(holder));
                    if (isWinner)
                        chosen.Add(NameOf(holder));
                }
            }

            if (filePaths.Count > 0)
            {
                foreach (var holder in _inside.Values.SelectMany(h => h).Where(h => h.Owner is not null && !h.Entry.IsDirectory && IsInsideAny(h.Path, filePaths)))
                {
                    sets[holder.Owner!.Value.Key].Conflicts.Add(NameOf(holder));
                }
            }

            return [.. folders.Select(c => (c, new NameSets(sets[c.Key].Replaced, sets[c.Key].Conflicts)))];
        }

        private static bool IsInsideAny(string path, HashSet<string> parents)
        {
            for (var end = path.LastIndexOf('/'); end > 0; end = path.LastIndexOf('/', end - 1))
            {
                if (parents.Contains(path[..end]))
                    return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Expands top-level collisions into file-level conflicts. Matching folders are merged
    /// (not listed); only nested file collisions and type mismatches are returned.
    /// </summary>
    /// <param name="sourceIsLocal">Whether the items are on this computer; told by their paths' shape when null.</param>
    /// <param name="virtualFolder">Opens a local source folder that isn't on the disk.</param>
    /// <param name="onUnasked">Told of a folder inside a candidate that replaces a file, which isn't asked about.</param>
    public static IReadOnlyList<ConflictComparisonInfo> ExpandConflicts(
        IEnumerable<ConflictCandidate> candidates,
        string targetPath,
        Func<string, DestEntry> getTopDest,
        bool targetIsLocal,
        string? deviceId,
        StringComparer comparer,
        CancellationToken cancellationToken = default,
        string? sourceDeviceId = null,
        bool? sourceIsLocal = null,
        Func<string, SyncFile?>? virtualFolder = null,
        Action<ConflictCandidate, string>? onUnasked = null)
    {
        TreeSource trees = new(targetPath, targetIsLocal, deviceId, sourceDeviceId, sourceIsLocal, comparer, virtualFolder, cancellationToken);
        var results = new List<ConflictComparisonInfo>();

        foreach (var candidate in candidates)
        {
            var sourceFolder = trees.FolderOf(candidate.Key);
            var dest = getTopDest(candidate.Name);
            if (!dest.Exists)
                continue;

            if (candidate.IsDirectory && dest.IsDirectory)
            {
                results.AddRange(CollectFolderMergeConflicts(candidate, trees, onUnasked).Select(row => row with { SourceFolder = sourceFolder }));
                continue;
            }

            // File vs file, or a folder and a file, where replacing deletes the one that's there.
            var identical = !dest.IsDirectory
                && !candidate.IsDirectory
                && AreIdenticalForMerge(candidate.Size, candidate.MtimeUtc, dest.Size, dest.MtimeUtc);

            results.Add(new ConflictComparisonInfo(
                candidate.Name,
                candidate.IsDirectory || dest.IsDirectory,
                candidate.Size,
                candidate.MtimeUtc,
                dest.IsDirectory ? null : dest.Size,
                dest.IsDirectory ? null : dest.MtimeUtc,
                identical)
            {
                SourceFolder = sourceFolder,
            });
        }

        return [.. results.OrderBy(r => r.Name, comparer)];
    }

    private static List<ConflictComparisonInfo> CollectFolderMergeConflicts(ConflictCandidate folder, TreeSource trees, Action<ConflictCandidate, string>? onUnasked)
    {
        var targetSep = trees.Separator;
        var destIndex = trees.OfTarget(PathHelper.ConcatPaths(trees.TargetPath, folder.Name, targetSep));
        if (destIndex.Count == 0)
            return [];

        var sourceIndex = trees.OfSource(folder.Key);
        var results = new List<ConflictComparisonInfo>();

        foreach (var (relativeKey, source) in sourceIndex)
        {
            if (string.IsNullOrEmpty(relativeKey))
                continue;

            if (!destIndex.TryGetValue(relativeKey, out var dest))
                continue;

            if (source.IsDirectory && dest.IsDirectory)
                continue; // nested folders merge silently

            var displayName = PathHelper.ConcatPaths(
                folder.Name,
                relativeKey.Replace('/', targetSep),
                targetSep);

            // Source folder vs dest file: auto-replace without prompting.
            if (source.IsDirectory)
            {
                onUnasked?.Invoke(folder, displayName);
                continue;
            }

            var identical = !dest.IsDirectory
                && AreIdenticalForMerge(source.Size, source.MtimeUtc, dest.Size, dest.MtimeUtc);

            results.Add(new ConflictComparisonInfo(
                displayName,
                dest.IsDirectory,
                source.Size,
                source.MtimeUtc,
                dest.IsDirectory ? null : dest.Size,
                dest.IsDirectory ? null : dest.MtimeUtc,
                identical));
        }

        return results;
    }

    private static Dictionary<string, DestEntry> IndexLocalTree(string destFolderPath, StringComparer comparer, Func<string, SyncFile?>? virtualFolder = null)
    {
        var index = new Dictionary<string, DestEntry>(comparer);
        if (!Directory.Exists(destFolderPath))
            return IndexVirtualTree(virtualFolder?.Invoke(destFolderPath), comparer);

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(destFolderPath, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(destFolderPath, dir).Replace('\\', '/');
                index[relative] = new(true, true, null, null);
            }

            foreach (var file in Directory.EnumerateFiles(destFolderPath, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(destFolderPath, file).Replace('\\', '/');
                var info = new FileInfo(file);
                index[relative] = new(true, false, info.Length, info.LastWriteTimeUtc);
            }
        }
        catch
        { }

        return index;
    }

    /// <summary>A source folder with no path on disk: a FileContents tree, or what the app's own lookup opens (in a zip, on a phone over MTP).</summary>
    private static Dictionary<string, DestEntry> IndexVirtualTree(SyncFile? root, StringComparer comparer)
    {
        var index = new Dictionary<string, DestEntry>(comparer);
        if (root is null)
            return index;

        foreach (var node in root.AllChildren())
        {
            var relative = PathHelper.ExtractRelativePath(node.FullPath, root.FullPath).Replace('\\', '/');
            index[relative] = new(true, node.IsDirectory, node.Size, node.SourceModified?.ToUniversalTime());
        }

        return index;
    }

    /// <summary>What's under a folder of an archive, from its table of contents.</summary>
    internal static Dictionary<string, DestEntry> IndexArchiveFolder(IEnumerable<ArchiveEntry> entries, string inside, StringComparer comparer)
    {
        var index = new Dictionary<string, DestEntry>(comparer);
        var prefix = inside.Length == 0 ? "" : inside.TrimEnd('/') + "/";

        foreach (var entry in entries)
        {
            var path = ArchivePath.NormalizeInternal(entry.Path);
            if (path.Length <= prefix.Length || !path.StartsWith(prefix, StringComparison.Ordinal))
                continue;

            long? size = entry.IsDirectory ? null : entry.Size;
            index[path[prefix.Length..]] = new(true, entry.IsDirectory, size, entry.Modified?.ToUniversalTime());
        }

        return index;
    }

    private static Dictionary<string, DestEntry> IndexDeviceTree(
        string destFolderPath,
        string? deviceId,
        StringComparer comparer,
        CancellationToken cancellationToken)
    {
        var index = new Dictionary<string, DestEntry>(comparer);
        if (string.IsNullOrEmpty(deviceId))
            return index;

        try
        {
            if (ArchivePath.TryParse(destFolderPath, out var archive, out var inside, deviceId))
                return IndexArchiveFolder(ArchiveListing.GetOrFetchToc(deviceId, archive, cancellationToken).Entries, inside, comparer);

            var tree = FolderTrees.Get(deviceId, [destFolderPath], out _, isFolder: true, cancellationToken);
            foreach (var entry in tree)
            {
                var relative = PathHelper.ExtractRelativePath(entry.Name, destFolderPath).Replace('\\', '/');
                if (string.IsNullOrEmpty(relative) || relative == entry.Name)
                    continue;

                if (entry.IsFolder)
                    index[relative] = new(true, true, null, null);
                else
                    index[relative] = new(true, false, entry.Size, entry.Date.FromUnixTime(asLocal: false));
            }
        }
        catch
        { }

        return index;
    }

    /// <summary>
    /// Removes leaves that the user chose to skip (or that conflict and were not selected for replace).
    /// New (non-conflicting) leaves are kept. Returns whether anything remains.
    /// </summary>
    public static bool FilterSyncTreeByConflictResolution(
        SyncFile source,
        string topLevelName,
        IReadOnlySet<string> replaceRelativePaths,
        IReadOnlySet<string> conflictRelativePaths,
        char targetSep)
    {
        if (source is null)
            return false;

        if (!source.IsDirectory)
        {
            if (!conflictRelativePaths.Contains(topLevelName))
                return true;

            return replaceRelativePaths.Contains(topLevelName);
        }

        if (source.Children.Count == 0)
            return true;

        return FilterSyncChildrenByResolution(
            source,
            source.FullPath,
            topLevelName,
            replaceRelativePaths,
            conflictRelativePaths,
            targetSep);
    }

    private static bool FilterSyncChildrenByResolution(
        SyncFile folder,
        string sourceRoot,
        string topLevelName,
        IReadOnlySet<string> replaceRelativePaths,
        IReadOnlySet<string> conflictRelativePaths,
        char targetSep)
    {
        var kept = new List<SyncFile>();
        foreach (var child in folder.Children.ToList())
        {
            if (child.IsDirectory)
            {
                var wasEmpty = child.Children.Count == 0;
                if (FilterSyncChildrenByResolution(
                        child,
                        sourceRoot,
                        topLevelName,
                        replaceRelativePaths,
                        conflictRelativePaths,
                        targetSep))
                {
                    kept.Add(child);
                }
                else if (wasEmpty)
                {
                    // Empty folders are auto-replaced / always kept when merging.
                    kept.Add(child);
                }
            }
            else
            {
                var relative = PathHelper.ExtractRelativePath(child.FullPath, sourceRoot)
                    .Replace('/', targetSep)
                    .Replace('\\', targetSep);
                var key = PathHelper.ConcatPaths(topLevelName, relative, targetSep);

                if (!conflictRelativePaths.Contains(key))
                {
                    kept.Add(child); // new file under merge
                    continue;
                }

                if (replaceRelativePaths.Contains(key))
                    kept.Add(child);
            }
        }

        folder.Children.Clear();
        folder.Children.AddRange(kept);
        return kept.Count > 0;
    }
}

namespace ADB_Explorer.Services;

/// <summary>A file an operation read, and where it put it.</summary>
/// <param name="ShownPath">Its path in the operation's own tree, when that's neither (a file extracted on its way).</param>
public readonly record struct TransferredFile(FileSpot Source, FileSpot Target, string? ShownPath = null);

/// <summary>An item copied, moved or extracted on a device.</summary>
/// <param name="Skipped">Files in the folder, relative to it, that were left out.</param>
public readonly record struct PlacedItem(FileSpot Source, bool IsFolder, FileSpot Target, IReadOnlyCollection<string> Skipped);

public enum ValidationState
{
    Passed,
    Mismatch,
    Missing,
    Unreadable,

    /// <summary>The source has nothing to compare with: it's gone, or can't be read.</summary>
    NoSource,
}

public readonly record struct ValidatedFile(TransferredFile File, ValidationState State)
{
    /// <summary>What an operation's tree shows for the file.</summary>
    public FileOpProgressInfo UpdateFor(string path) => State switch
    {
        ValidationState.Passed => new HashSuccessInfo(path),
        ValidationState.Mismatch => new HashFailInfo(path),
        ValidationState.Missing => new HashFailInfo(path, false),
        ValidationState.Unreadable => new HashFailInfo(path, Strings.Resources.S_VALIDATE_UNREADABLE),
        _ => new HashFailInfo(path, Strings.Resources.S_VALIDATE_NO_SOURCE),
    };
}

/// <summary>What comparing an operation's files with their sources gave.</summary>
/// <param name="IsPossible">Whether the files could be compared at all.</param>
public sealed record ValidationResult(IReadOnlyList<ValidatedFile> Files, bool IsPossible = true)
{
    public static readonly ValidationResult NotPossible = new([], false);

    /// <summary>There were no files to compare, just folders.</summary>
    public bool IsEmpty => IsPossible && Files.Count == 0;

    public bool IsPassed => IsPossible && Files.Count > 0 && Files.All(file => file.State is ValidationState.Passed);

    public IEnumerable<ValidatedFile> Failed => Files.Where(file => file.State is not ValidationState.Passed);

    /// <summary>Files are known to be wrong or missing at the target, rather than just not comparable.</summary>
    public bool HasDifferences => Files.Any(file => file.State is ValidationState.Mismatch or ValidationState.Missing);

    /// <summary>What the operation shows as its status.</summary>
    public string Message()
    {
        if (!IsPossible || Files.Count == 0)
            return Strings.Resources.S_FILEOP_NOT_VALIDATED;

        if (Files is not [var single])
        {
            var failed = Failed.Count();

            return FileOpStatusFormatter.StatusString(typeof(HashFailInfo), Files.Count - failed, failed, total: true);
        }

        return single.UpdateFor("") is HashFailInfo fail
            ? string.Format(Strings.Resources.S_VALIDATION_ERROR, fail.Message)
            : Strings.Resources.S_FILEOP_VALIDATED;
    }
}

/// <summary>Compares the files an operation put on its target with their sources.</summary>
public static class TransferValidation
{
    /// <summary>The first hash all the places' files can have.</summary>
    /// <param name="places">The device (or null for this computer) and the kind of archive the files are in.</param>
    public static ValidationHashMode SharedMode(params IEnumerable<(string? DeviceId, ArchiveFamily Family)> places)
        => SharedModes(places).FirstOrDefault(ValidationHashMode.None);

    /// <inheritdoc cref="SharedMode(IEnumerable{ValueTuple{string, ArchiveFamily}})"/>
    public static ValidationHashMode SharedMode(IEnumerable<TransferredFile> files, string? sourceDevice, string? targetDevice)
        => SharedMode(Places(files, sourceDevice, targetDevice));

    private static IEnumerable<ValidationHashMode> SharedModes(IEnumerable<(string? DeviceId, ArchiveFamily Family)> places)
    {
        List<(string? DeviceId, ArchiveFamily Family)> all = [.. places];
        ValidationHashMode[] modes = [ValidationHashMode.Crc32, ValidationHashMode.Md5];

        return modes.Where(mode => all.TrueForAll(place => FileHashes.IsSupported(place.DeviceId, place.Family, mode)));
    }

    private static IEnumerable<(string?, ArchiveFamily)> Places(IEnumerable<TransferredFile> files, string? sourceDevice, string? targetDevice)
        => files.SelectMany(file => new[] { (sourceDevice, file.Source.Family), (targetDevice, file.Target.Family) }).Distinct();

    /// <summary>Hashes the files on both sides and compares them.</summary>
    /// <param name="sourceDevice">The device the sources are on, or null for this computer.</param>
    /// <param name="targetDevice">The device the targets are on, or null for this computer.</param>
    public static ValidationResult Validate(IReadOnlyList<TransferredFile> files, string? sourceDevice, string? targetDevice, CancellationToken cancellationToken)
    {
        if (files.Count == 0)
            return new([]);

        // A command that's there may still lack an option, so the next hash is tried when one gives nothing
        foreach (var mode in SharedModes(Places(files, sourceDevice, targetDevice)).ToList())
        {
            var source = Task.Run(() => FileHashes.Get(sourceDevice, files.Select(file => file.Source), mode, cancellationToken), cancellationToken);
            var target = Task.Run(() => FileHashes.Get(targetDevice, files.Select(file => file.Target), mode, cancellationToken), cancellationToken);

            try
            {
                Task.WaitAll(source, target);
            }
            catch (AggregateException) when (cancellationToken.IsCancellationRequested)
            {
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (source.Result is not { } sourceHashes || target.Result is not { } targetHashes)
                continue;

            if (Compare(files, sourceHashes, targetHashes) is { IsPossible: true } result)
                return result;
        }

        return ValidationResult.NotPossible;
    }

    /// <summary>Compares the hashes of each file. With none from the source, nothing was compared.</summary>
    public static ValidationResult Compare(IReadOnlyList<TransferredFile> files, IReadOnlyDictionary<FileSpot, FileHash> source, IReadOnlyDictionary<FileSpot, FileHash> target)
    {
        List<ValidatedFile> results = [];
        foreach (var file in files)
        {
            var expected = source.GetValueOrDefault(file.Source, FileHash.Missing);
            var actual = target.GetValueOrDefault(file.Target, FileHash.Missing);

            // An archive keeps a link as a link, with no content to compare
            if (expected.State is FileHashState.Link || actual.State is FileHashState.Link)
                continue;

            results.Add(new(file, StateOf(expected, actual)));
        }

        if (results.Count > 0 && results.TrueForAll(file => file.State is ValidationState.NoSource))
            return ValidationResult.NotPossible;

        return new(results);
    }

    private static ValidationState StateOf(FileHash expected, FileHash actual)
    {
        // That it's missing is known even when the source can't be read
        if (actual.State is FileHashState.Missing)
            return ValidationState.Missing;

        if (expected.State is not FileHashState.Hashed)
            return ValidationState.NoSource;

        if (actual.State is not FileHashState.Hashed)
            return ValidationState.Unreadable;

        return expected.Value == actual.Value ? ValidationState.Passed : ValidationState.Mismatch;
    }

    /// <summary>Validates the files, sending those that differ or are missing again until they pass or the retries run out.</summary>
    /// <param name="resend">Sends files again; returns those that made it, whose hashes are then checked.</param>
    public static async Task<ValidationResult> ValidateAndResend(
        IReadOnlyList<TransferredFile> files,
        string? sourceDevice,
        string? targetDevice,
        int retries,
        Func<IReadOnlyList<TransferredFile>, Task<IReadOnlyList<TransferredFile>>> resend,
        CancellationToken cancellationToken)
        => await Resend(Validate(files, sourceDevice, targetDevice, cancellationToken), retries, resend,
            sent => Validate(sent, sourceDevice, targetDevice, cancellationToken));

    internal static async Task<ValidationResult> Resend(
        ValidationResult result,
        int retries,
        Func<IReadOnlyList<TransferredFile>, Task<IReadOnlyList<TransferredFile>>> resend,
        Func<IReadOnlyList<TransferredFile>, ValidationResult> validate)
    {
        var isResent = false;
        for (; retries > 0; retries--)
        {
            List<TransferredFile> failed = [.. result.Failed.Where(file => file.State is not ValidationState.NoSource).Select(file => file.File)];
            if (failed.Count == 0)
                break;

            // What couldn't be sent or checked again keeps its failure
            Dictionary<TransferredFile, ValidationState> checkedAgain;
            try
            {
                var sent = await resend(failed);
                if (sent.Count == 0)
                    break;

                isResent = true;
                checkedAgain = validate(sent).Files
                    .Where(file => file.State is ValidationState.Passed or ValidationState.Mismatch or ValidationState.Missing)
                    .ToDictionary(file => file.File, file => file.State);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                break;
            }

            result = result with
            {
                Files = [.. result.Files.Select(file => file with { State = checkedAgain.GetValueOrDefault(file.File, file.State) })],
            };
        }

        // Names that differ only in case share a file on some targets, so sending one again may have replaced another
        if (isResent && result.IsPassed)
            return validate([.. result.Files.Select(file => file.File)]);

        return result;
    }

    /// <summary>The files that items placed on a device consist of: the item itself, or all in the folder but the skipped ones.</summary>
    public static IReadOnlyList<TransferredFile> PlacedFiles(string deviceId, IEnumerable<PlacedItem> items, CancellationToken cancellationToken)
        => [.. items.SelectMany(item => PlacedFiles(deviceId, item, cancellationToken))];

    private static IReadOnlyList<TransferredFile> PlacedFiles(string deviceId, PlacedItem item, CancellationToken cancellationToken)
    {
        var source = item.Source;
        if (!item.IsFolder)
            return [new(source, item.Target)];

        IEnumerable<string> files;
        if (source.Archive is null)
        {
            files = ListFiles(deviceId, source.Path, cancellationToken);
        }
        else
        {
            var entries = ArchiveListing.GetOrFetchToc(deviceId, source.Archive, cancellationToken).Entries;
            files = ArchiveExtraction.GetDescendantEntries(entries, source.Path).Where(entry => !entry.IsDirectory).Select(entry => entry.Path).Distinct();
        }

        return Pairs(source, files, item.Target, item.Skipped);
    }

    /// <summary>The files in a device folder. It throws when they can't all be told, so those left out don't pass as validated.</summary>
    private static IEnumerable<string> ListFiles(string deviceId, string folder, CancellationToken cancellationToken)
    {
        var tree = FolderTrees.Get(deviceId, [folder], out var leftOut, cancellationToken: cancellationToken);

        // Links have nothing to compare, so only what's left out when they're listed too couldn't be read
        if (leftOut > 0)
            FolderTrees.Get(deviceId, [folder], out leftOut, cancellationToken: cancellationToken, includeOther: true);

        if (leftOut > 0 || (tree.Length == 0 && AdbService.PathsExist(deviceId, folder).Length == 0))
            throw new IOException($"Couldn't list all of {folder}");

        return tree.Where(entry => !entry.IsFolder).Select(entry => entry.Name);
    }

    /// <summary>Copies or extracts a file on a device again. An archive is only written as a whole, so nothing is put in one.</summary>
    /// <returns>Whether it's there again.</returns>
    public static bool PlaceAgain(string deviceId, TransferredFile file, CancellationToken cancellationToken)
    {
        if (file.Target.Archive is not null)
            return false;

        if (file.Source.Archive is not { } archive)
            return DeviceFileCommands.Copy(deviceId, file.Source.Path, file.Target.Path, recursive: false, out _);

        try
        {
            ArchiveExtraction.ExtractSelection(deviceId, archive, file.Source.Path, false, file.Target.Path, cancellationToken);

            return true;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>The files in a local tree, each with its place at or under <paramref name="target"/>.</summary>
    public static IReadOnlyList<TransferredFile> PushedFiles(SyncFile source, FileSpot target)
    {
        if (!source.IsDirectory)
            return [new(source.FullPath, target)];

        var root = source.FullPath.TrimEnd('/', '\\').Length;

        return [.. source.AllChildren().Where(file => !file.IsDirectory)
            .Select(file => new TransferredFile(file.FullPath, target.Below(file.FullPath[root..].Replace('\\', '/').TrimStart('/'))))];
    }

    /// <summary>Each of a folder's files with its place under <paramref name="target"/>.</summary>
    internal static IReadOnlyList<TransferredFile> Pairs(FileSpot folder, IEnumerable<string> files, FileSpot target, IReadOnlyCollection<string> skipped)
    {
        var left = skipped.ToHashSet(StringComparer.Ordinal);
        var root = folder.Path.TrimEnd('/');

        return [.. files.Select(path => (Path: path, Relative: path[root.Length..].TrimStart('/')))
            .Where(file => !left.Contains(file.Relative))
            .Select(file => new TransferredFile(folder with { Path = file.Path }, target.Below(file.Relative)))];
    }
}

using System.IO.Hashing;

namespace ADB_Explorer.Services;

/// <summary>A file on this computer or a device: its path, or its path inside <paramref name="Archive"/>.</summary>
public readonly record struct FileSpot(string Path, string? Archive = null)
{
    public static implicit operator FileSpot(string path) => new(path);

    public ArchiveFamily Family => Archive is null ? ArchiveFamily.None : ArchiveFormats.GetFamily(Archive);

    /// <summary>A file below this folder.</summary>
    public FileSpot Below(string relative) => this with { Path = Path.Length == 0 ? relative : $"{Path.TrimEnd('/')}/{relative}" };
}

public enum FileHashState
{
    Hashed,
    Missing,
    Unreadable,

    /// <summary>A link in an archive, which has no content of its own.</summary>
    Link,
}

public readonly record struct FileHash(FileHashState State, string Value = "")
{
    public static readonly FileHash Missing = new(FileHashState.Missing);
    public static readonly FileHash Unreadable = new(FileHashState.Unreadable);
    public static readonly FileHash Link = new(FileHashState.Link);

    public static FileHash Of(string value) => new(FileHashState.Hashed, value.ToUpperInvariant());
}

/// <summary>Hashes files on this computer, on a device and inside its archives, many per shell command.</summary>
public static class FileHashes
{
    // Windows takes 32,767 characters in a command line
    private const int MAX_COMMAND_LENGTH = 24_000;

    // adb refuses commands over 4 KB for Android 6 and below
    private const int MAX_OLD_COMMAND_LENGTH = 3_500;

    /// <summary>Whether files of a kind (plain, or in an archive) can be hashed; without a device, those on this computer.</summary>
    public static bool IsSupported(string? deviceId, ArchiveFamily family, ValidationHashMode mode)
    {
        if (mode is ValidationHashMode.None)
            return false;

        if (deviceId is null)
            return family is ArchiveFamily.None;

        return family switch
        {
            // A zip's listing has each file's CRC-32
            ArchiveFamily.Zip => mode is ValidationHashMode.Crc32 && ShellCommands.UnzipExists(deviceId),
            ArchiveFamily.Tar => ShellCommands.SupportsHashMode(deviceId, mode) && ShellCommands.TarExists(deviceId) && ShellCommands.TarHashPipelineSupported(deviceId),
            _ => ShellCommands.SupportsHashMode(deviceId, mode),
        };
    }

    /// <summary>Each file's hash, or why it has none; null when the device doesn't answer.</summary>
    /// <param name="deviceId">The device the files are on, or null for this computer.</param>
    public static IReadOnlyDictionary<FileSpot, FileHash>? Get(string? deviceId, IEnumerable<FileSpot> files, ValidationHashMode mode, CancellationToken cancellationToken)
    {
        List<FileSpot> spots = [.. files.Distinct()];
        ConcurrentDictionary<FileSpot, FileHash> hashes = [];

        if (deviceId is null)
        {
            Parallel.ForEach(spots, new() { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Environment.ProcessorCount },
                spot => hashes[spot] = HashLocal(spot.Path, mode));

            return hashes;
        }

        foreach (var group in spots.GroupBy(spot => spot.Archive))
        {
            List<string> paths = [.. group.Select(spot => spot.Path)];
            var found = group.Key is { } archive
                ? HashMembers(deviceId, archive, paths, mode, cancellationToken)
                : HashDeviceFiles(deviceId, paths, mode, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            if (found is null)
                return null;

            foreach (var (path, hash) in found)
            {
                hashes[new(path, group.Key)] = hash;
            }
        }

        return hashes;
    }

    private static FileHash HashLocal(string path, ValidationHashMode mode)
    {
        if (!File.Exists(path))
            return FileHash.Missing;

        try
        {
            using var stream = File.OpenRead(path);

            return HashOf(stream, mode);
        }
        catch (Exception)
        {
            return FileHash.Unreadable;
        }
    }

    private static FileHash HashOf(Stream stream, ValidationHashMode mode)
    {
        if (mode is ValidationHashMode.Md5)
            return FileHash.Of(Convert.ToHexString(MD5.HashData(stream)));

        Crc32 crc = new();
        crc.Append(stream);

        return FileHash.Of($"{crc.GetCurrentHashAsUInt32():X8}");
    }

    private static Dictionary<string, FileHash>? HashDeviceFiles(string deviceId, List<string> paths, ValidationHashMode mode, CancellationToken cancellationToken)
    {
        if (HashCommand(deviceId, mode) is not { } command)
            return null;

        Dictionary<string, FileHash> hashes = new(StringComparer.Ordinal);
        RunInBatches(deviceId, command, paths, path => AdbService.EscapeAdbShellString(path), batch => [.. batch], line =>
        {
            // cksum -HNPL and md5sum print "HASH PATH", with the path as it was given
            var start = line.IndexOf('/');
            if (start > 0 && AsHash(line[..start]) is { } hash)
                hashes[line[start..]] = hash;
        }, cancellationToken);

        // What has no hash is gone, or can't be read
        List<string> rest = [.. paths.Where(path => !hashes.ContainsKey(path))];
        if (rest.Count == 0)
            return hashes;

        const string root = "/";
        if (hashes.Count == 0 && AdbService.PathsExist(deviceId, root).Length == 0)
            return null;

        var gone = DeviceFileCommands.FindGone(deviceId, rest);

        // With every file there but none hashed, the command lacks an option
        if (hashes.Count == 0 && gone.Count == 0)
            return null;

        foreach (var path in rest)
        {
            hashes[path] = gone.Contains(path) ? FileHash.Missing : FileHash.Unreadable;
        }

        return hashes;
    }

    private static Dictionary<string, FileHash>? HashMembers(string deviceId, string archive, List<string> members, ValidationHashMode mode, CancellationToken cancellationToken)
    {
        ArchiveToc toc;
        try
        {
            // Not the cached listing: the archive may have just been written, or be another device's
            toc = ArchiveListing.FetchTableOfContents(deviceId, archive, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        var hashes = FromListing(toc.Entries, members);
        if (ArchiveFormats.GetFamily(archive) is not ArchiveFamily.Tar)
            return hashes;

        List<string> files = [.. hashes.Where(entry => entry.Value.State is FileHashState.Unreadable).Select(entry => entry.Key)];
        if (files.Count == 0)
            return hashes;

        if (HashCommand(deviceId, mode) is not { } command)
            return null;

        // Extracting by name needs the prefix the archive has
        var prefix = toc.UsesDotSlashPrefix ? "./" : "";
        bool IsNoneHashed() => files.TrueForAll(file => hashes[file].State is FileHashState.Unreadable);

        // Android 9's tar takes --to-command without telling of it in its help, so it's tried first anyway
        HashViaToCommand(deviceId, archive, files, prefix, command, hashes, cancellationToken);
        if (IsNoneHashed())
        {
            HashViaStdout(deviceId, archive, files, prefix, command, hashes, cancellationToken);

            // Its -O writes past a pipe, which leaves nothing to hash
            var empty = HashOf(Stream.Null, mode);
            var hasContent = toc.Entries.Where(entry => entry.Size > 0).Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
            foreach (var file in files.Where(file => hashes[file] == empty && hasContent.Contains(ArchivePath.NormalizeInternal(file))))
            {
                hashes[file] = FileHash.Unreadable;
            }
        }

        return IsNoneHashed() ? null : hashes;
    }

    /// <summary>What a listing tells of the members: a zip's CRC-32 values. A tar's files are left as unreadable.</summary>
    internal static Dictionary<string, FileHash> FromListing(IReadOnlyList<ArchiveEntry> entries, IEnumerable<string> members)
    {
        Dictionary<string, ArchiveEntry> byPath = new(StringComparer.Ordinal);
        foreach (var entry in entries.Where(entry => !entry.IsDirectory))
        {
            // The last of several entries of a name is the one extracted
            byPath[entry.Path] = entry;
        }

        Dictionary<string, FileHash> hashes = new(StringComparer.Ordinal);
        foreach (var member in members)
        {
            if (!byPath.TryGetValue(ArchivePath.NormalizeInternal(member), out var entry))
                hashes[member] = FileHash.Missing;
            else if (entry.IsLink)
                hashes[member] = FileHash.Link;
            else
                hashes[member] = AsHash(entry.Crc) ?? FileHash.Unreadable;
        }

        return hashes;
    }

    /// <summary>One pass over the archive, with each file piped to the hash command.</summary>
    private static void HashViaToCommand(string deviceId, string archive, List<string> files, string prefix, string command, Dictionary<string, FileHash> hashes, CancellationToken cancellationToken)
    {
        // md5sum prints a name for its input too, so only the first word is taken
        var pipe = $"""--to-command=set -- $({command}); printf "%s %s\n" "$1" "$TAR_FILENAME" """.TrimEnd();
        List<string> args = ["-xf", AdbService.EscapeAdbShellString(archive), AdbService.EscapeAdbShellString(pipe)];

        // Too many to name are all hashed
        var names = files.Select(file => AdbService.EscapeAdbShellString(prefix + file)).ToList();
        if (names.Sum(Length) < MAX_OLD_COMMAND_LENGTH - args.Sum(Length))
            args.AddRange(names);

        AdbService.ExecuteDeviceAdbShellCommand(deviceId, "tar", out var stdout, out _, cancellationToken, [.. args]);

        var wanted = files.ToDictionary(ArchivePath.NormalizeInternal, StringComparer.Ordinal);
        foreach (var line in Lines(stdout))
        {
            var space = line.IndexOf(' ');
            if (space > 0 && AsHash(line[..space]) is { } hash && wanted.TryGetValue(ArchivePath.NormalizeInternal(line[(space + 1)..]), out var file))
                hashes[file] = hash;
        }
    }

    /// <summary>For a tar without --to-command: each file is extracted to the output on its own.</summary>
    private static void HashViaStdout(string deviceId, string archive, List<string> files, string prefix, string command, Dictionary<string, FileHash> hashes, CancellationToken cancellationToken)
    {
        var tar = ShellCommands.TranslateCommand("tar");
        var indexes = Enumerable.Range(0, files.Count).ToList();

        RunInBatches(deviceId, "sh", indexes,
            i => $"""set -- $({tar} -xOf {Quote(archive)} {Quote(prefix + files[i])} | {command}); echo "$1 {i}"; """,
            batch => ["-c", AdbService.EscapeAdbShellString(string.Concat(batch))],
            line =>
            {
                if (line.Split(' ') is [var value, var index] && AsHash(value) is { } hash && int.TryParse(index, out var i))
                    hashes[files[i]] = hash;
            }, cancellationToken);
    }

    /// <summary>Runs a command over as many items at a time as fit in it.</summary>
    /// <param name="format">An item, as the command gets it.</param>
    /// <param name="toArgs">The arguments for a batch of formatted items.</param>
    private static void RunInBatches<T>(string deviceId, string command, List<T> items, Func<T, string> format, Func<IReadOnlyList<string>, string[]> toArgs, Action<string> onLine, CancellationToken cancellationToken)
    {
        var limit = MAX_COMMAND_LENGTH;
        for (var start = 0; start < items.Count && !cancellationToken.IsCancellationRequested;)
        {
            List<string> batch = [];
            var length = 0;
            while (start + batch.Count < items.Count)
            {
                var item = format(items[start + batch.Count]);
                length += Length(item);
                if (batch.Count > 0 && length > limit)
                    break;

                batch.Add(item);
            }

            var exitCode = AdbService.ExecuteDeviceAdbShellCommand(deviceId, command, out var stdout, out var stderr, cancellationToken, toArgs(batch));
            if (exitCode != 0 && limit > MAX_OLD_COMMAND_LENGTH && stderr.Contains("too long", StringComparison.OrdinalIgnoreCase))
            {
                limit = MAX_OLD_COMMAND_LENGTH;
                continue;
            }

            foreach (var line in Lines(stdout))
            {
                onLine(line);
            }

            start += batch.Count;
        }
    }

    private static int Length(string arg) => Encoding.UTF8.GetByteCount(arg) + 1;

    private static IEnumerable<string> Lines(string output) => output.Split('\n').Select(line => line.TrimEnd('\r'));

    /// <summary>For a script that is itself escaped on its way to the device.</summary>
    private static string Quote(string text) => $"'{text.Replace("'", @"'\''")}'";

    private static string? HashCommand(string deviceId, ValidationHashMode mode) => mode switch
    {
        ValidationHashMode.Crc32 => ShellCommands.GetCrc32Command(deviceId),
        ValidationHashMode.Md5 => ShellCommands.GetMd5SumCommand(deviceId),
        _ => null,
    };

    /// <summary>The text as a hash, or null when it isn't one (an error message).</summary>
    private static FileHash? AsHash(string? text)
    {
        var value = text?.Trim();
        if (value is not { Length: >= 8 } || !value.All(char.IsAsciiHexDigit))
            return null;

        return FileHash.Of(value);
    }
}

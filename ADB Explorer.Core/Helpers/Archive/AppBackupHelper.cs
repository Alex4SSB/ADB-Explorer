using System.Text.RegularExpressions;
using static ADB_Explorer.Models.AbstractFile;
using static ADB_Explorer.Models.AdbExplorerConst;

namespace ADB_Explorer.Helpers;

public readonly record struct AppBackupSources(
    string ApkParent,
    IReadOnlyList<string> ApkFileNames,
    string? ObbPackageName,
    IReadOnlyDictionary<string, long> MemberBytes);

/// <summary>Receives tar/unzip verbose lines while an archive command runs, for progress.</summary>
public interface IArchiveProgressSink
{
    void OnLine(string line);

    /// <summary>One command ended; its last member is done.</summary>
    void OnCommandFinished();

    void Finish();
}

/// <summary>
/// App backups: a gzip tar of an app's APKs and its OBB folder, made on the device,
/// and their restore (install) from such an archive on the device.
/// </summary>
public static partial class AppBackupHelper
{
    [GeneratedRegex(@"\[(\d+)\]")]
    private static partial Regex SessionId();

    public static bool IsApkBackup(string? path) => PathHelper.IsApkBackup(path);

    public static bool IsInstallApkName(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName))
            return false;

        return Array.IndexOf(INSTALL_APK, PathHelper.GetExtension(fileName).ToUpperInvariant()) > -1;
    }

    public static IReadOnlyList<string> FilterInstallApkNames(IEnumerable<string> names)
        => [.. names.Where(IsInstallApkName)];

    public static string ObbDirectory(string packageName)
        => PathHelper.ConcatPaths(OBB_ROOT, packageName);

    public static string BackupFileName(string packageName)
        => $"{packageName}{APK_BACKUP_EXTENSION.ToLowerInvariant()}";

    public static string DeviceTempArchivePath()
        => PathHelper.ConcatPaths(TEMP_PATH, $"{Guid.NewGuid():N}.tar.gz");

    /// <summary>
    /// APK members are top-level <c>*.apk</c>/<c>*.apex</c>. Any other top-level folder is OBB
    /// (stored as <c>-C /sdcard/Android/obb &lt;package&gt;</c>).
    /// </summary>
    public static (IReadOnlyList<string> ApkMembers, IReadOnlyList<string> ObbPackages) SplitBackupMembers(
        IEnumerable<string> archivePaths)
    {
        List<string> apks = [];
        HashSet<string> obb = new(StringComparer.Ordinal);

        foreach (var raw in archivePaths)
        {
            var path = ArchivePath.NormalizeInternal(raw);
            if (string.IsNullOrEmpty(path) || path == ".")
                continue;

            var slash = path.IndexOf('/');
            var top = slash < 0 ? path : path[..slash];
            if (IsInstallApkName(top))
                apks.Add(top);
            else
                obb.Add(top);
        }

        return ([.. apks.Distinct(StringComparer.Ordinal)], [.. obb]);
    }

    public static string BuildCreateArchiveScript(
        string tarCommand,
        string archivePath,
        string apkParent,
        IReadOnlyList<string> apkFileNames,
        string? obbPackageName,
        bool verbose = false)
    {
        apkFileNames ??= [];

        var parts = new List<string>
        {
            tarCommand,
            "-czf",
            AdbService.EscapeAdbShellString(archivePath),
        };

        if (verbose)
            parts.Add("-v");

        if (apkFileNames.Count > 0)
        {
            parts.Add("-C");
            parts.Add(AdbService.EscapeAdbShellString(apkParent));
            parts.AddRange(apkFileNames.Select(name => AdbService.EscapeAdbShellString(name)));
        }

        if (!string.IsNullOrEmpty(obbPackageName))
        {
            parts.Add("-C");
            parts.Add(AdbService.EscapeAdbShellString(OBB_ROOT));
            parts.Add(AdbService.EscapeAdbShellString(obbPackageName));
        }

        if (apkFileNames.Count == 0 && string.IsNullOrEmpty(obbPackageName))
            parts.AddRange(["-T", "/dev/null"]);

        return string.Join(' ', parts);
    }

    public static string NormalizeTarVerboseMember(string? line)
        => ArchiveVerboseProgress.NormalizeMember(line);

    /// <summary>An OBB entry's path relative to <see cref="AdbExplorerConst.OBB_ROOT"/>.</summary>
    public static string ObbRelativePath(string fullPath)
        => fullPath.StartsWith(OBB_ROOT + "/", StringComparison.Ordinal) ? fullPath[(OBB_ROOT.Length + 1)..] : fullPath;

    public static AppBackupSources CollectSources(string deviceId, string packageName, string packagePath, CancellationToken cancellationToken)
    {
        var parent = PathHelper.GetParentPath(packagePath);
        List<string> apkNames = [];
        Dictionary<string, long> memberBytes = new(StringComparer.Ordinal);

        try
        {
            foreach (var entry in AdbService.ListDirectoryEntries(deviceId, parent, cancellationToken))
            {
                if (entry.Type is not FileType.File || !IsInstallApkName(entry.FullName))
                    continue;

                apkNames.Add(entry.FullName);
                memberBytes[entry.FullName] = entry.Size ?? 0;
            }
        }
        catch
        {
            // Listing /data/app can fail on some devices; fall back to the listed APK path.
        }

        if (apkNames.Count == 0)
        {
            var listed = PathHelper.GetFullName(packagePath);
            if (IsInstallApkName(listed))
            {
                apkNames = [listed];
                memberBytes[listed] = AdbService.TryGetFileSize(deviceId, packagePath, cancellationToken) ?? 0;
            }
        }

        var obbDir = ObbDirectory(packageName);
        var obbExists = AdbService.PathsExist(deviceId, obbDir).Length > 0;
        if (obbExists)
        {
            memberBytes.TryAdd(packageName, 0);
            try
            {
                var tree = FolderTrees.Get(deviceId, [obbDir], out _, true, cancellationToken, null, includeOther: true);
                foreach (var entry in tree)
                {
                    var key = NormalizeTarVerboseMember(ObbRelativePath(entry.Name));
                    if (string.IsNullOrEmpty(key))
                        continue;

                    memberBytes[key] = entry.Size ?? 0;
                }
            }
            catch
            {
                // OBB listing is best-effort; tar -v still reports members without sizes.
            }
        }

        return new(parent, apkNames, obbExists ? packageName : null, memberBytes);
    }

    /// <summary>
    /// Packs an app's APKs (and OBB) into a gzip tar at <paramref name="archivePath"/> on the device.
    /// A failed archive is removed. <paramref name="progress"/> gets the members' sizes.
    /// </summary>
    public static void CreateBackup(
        string deviceId,
        string packageName,
        string packagePath,
        string archivePath,
        CancellationToken cancellationToken,
        Func<IReadOnlyDictionary<string, long>, IArchiveProgressSink>? progress = null)
    {
        var sources = CollectSources(deviceId, packageName, packagePath, cancellationToken);
        var sink = progress?.Invoke(sources.MemberBytes);

        var script = BuildCreateArchiveScript(
            ShellCommands.TranslateCommand("tar"), archivePath, sources.ApkParent, sources.ApkFileNames, sources.ObbPackageName, verbose: sink is not null);
        ArchiveEditing.RunCreateScript(deviceId, archivePath, script, cancellationToken, sink is null ? null : sink.OnLine);

        sink?.Finish();
    }

    /// <summary>
    /// Installs the APKs of a backup archive already on the device and restores its OBB.
    /// The archive itself is left for the caller to remove.
    /// </summary>
    public static void Restore(
        string deviceId,
        string archivePath,
        CancellationToken cancellationToken,
        Func<IReadOnlyDictionary<string, long>, IArchiveProgressSink>? progress = null)
    {
        string? stagingRoot = null;
        try
        {
            var toc = ArchiveListing.GetOrFetchToc(deviceId, archivePath, cancellationToken);
            var (apkMembers, obbPackages) = SplitBackupMembers(toc.Entries.Select(e => e.Path));
            var sink = progress?.Invoke(ArchiveVerboseProgress.MemberBytesFromEntries(toc.Entries));
            Action<string>? onLine = sink is null ? null : sink.OnLine;

            if (apkMembers.Count > 0)
            {
                stagingRoot = ArchiveStaging.CreateStagingRoot(deviceId, cancellationToken);
                var contentRoot = PathHelper.ConcatPaths(stagingRoot, "content");
                ArchiveExtraction.ExtractTarMembers(deviceId, archivePath, contentRoot, apkMembers, cancellationToken, onLine);
                sink?.OnCommandFinished();

                if (obbPackages.Count == 0)
                    sink?.Finish();

                InstallDeviceApks(deviceId, [.. apkMembers.Select(name => PathHelper.ConcatPaths(contentRoot, name))], cancellationToken);
            }

            foreach (var package in obbPackages)
            {
                try
                {
                    ArchiveExtraction.ExtractTarMembers(deviceId, archivePath, OBB_ROOT, [package], cancellationToken, onLine);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    throw new IOException($"{Strings.Resources.S_APK_BACKUP_OBB_FAILED}\n{ObbDirectory(package)}\n{e.Message}", e);
                }
            }

            sink?.Finish();
        }
        finally
        {
            if (!string.IsNullOrEmpty(stagingRoot))
                ArchiveStaging.CleanupStaging(deviceId, stagingRoot, CancellationToken.None);
        }
    }

    /// <summary>Removes a temporary backup archive from the device and forgets its listing.</summary>
    public static void DeleteTempArchive(string deviceId, string archivePath)
    {
        DeviceFileCommands.Delete(deviceId, [archivePath], out _);
        ArchiveListing.InvalidateToc(archivePath);
    }

    /// <summary>Installs APKs on the device: one with <c>pm install</c>, several as one install session (splits).</summary>
    public static void InstallDeviceApks(string deviceId, IReadOnlyList<string> apkPaths, CancellationToken cancellationToken)
    {
        if (apkPaths.Count == 0)
            throw new ArgumentException("At least one APK is required.", nameof(apkPaths));

        if (apkPaths.Count == 1)
        {
            var single = AdbService.ExecuteVoidShellCommand(
                deviceId,
                cancellationToken,
                "pm",
                "install",
                "-r",
                "-d",
                AdbService.EscapeAdbShellString(apkPaths[0])).GetAwaiter().GetResult();

            if (!string.IsNullOrEmpty(single))
                throw new IOException(single);

            return;
        }

        var createExit = AdbService.ExecuteDeviceAdbShellCommand(
            deviceId,
            "pm",
            out var createStdout,
            out var createStderr,
            cancellationToken,
            "install-create",
            "-r",
            "-d");

        AdbService.ThrowIfFailed(createExit, createStdout, createStderr);

        var sessionMatch = SessionId().Match(createStdout);
        if (!sessionMatch.Success)
            sessionMatch = SessionId().Match(createStderr);

        if (!sessionMatch.Success)
            throw new IOException(string.IsNullOrWhiteSpace(createStdout) ? createStderr : createStdout);

        var session = sessionMatch.Groups[1].Value;

        try
        {
            foreach (var apk in apkPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var splitName = PathHelper.GetFullName(apk);
                var ext = PathHelper.GetExtension(splitName);
                if (!string.IsNullOrEmpty(ext))
                    splitName = splitName[..^ext.Length];

                var pathEsc = AdbService.EscapeAdbShellString(apk);
                var nameEsc = AdbService.EscapeAdbShellString(splitName);
                var script = $"pm install-write -S $(stat -c%s {pathEsc}) {session} {nameEsc} < {pathEsc}";

                var writeExit = AdbService.ExecuteDeviceAdbShellCommand(
                    deviceId,
                    "sh",
                    out var writeStdout,
                    out var writeStderr,
                    cancellationToken,
                    "-c",
                    AdbService.EscapeAdbShellString(script));

                AdbService.ThrowIfFailed(writeExit, writeStdout, writeStderr);
            }

            var commit = AdbService.ExecuteVoidShellCommand(
                deviceId,
                cancellationToken,
                "pm",
                "install-commit",
                session).GetAwaiter().GetResult();

            if (!string.IsNullOrEmpty(commit))
                throw new IOException(commit);
        }
        catch
        {
            _ = AdbService.ExecuteDeviceAdbShellCommand(
                deviceId,
                "pm",
                out _,
                out _,
                CancellationToken.None,
                "install-abandon",
                session);
            throw;
        }
    }
}

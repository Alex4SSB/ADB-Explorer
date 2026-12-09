namespace ADB_Explorer.Helpers;

/// <summary>Searches the names of entries inside the archives below a folder, for a search that includes archives.</summary>
public static class ArchiveSearch
{
    /// <summary>Archive-entry names matching <paramref name="query"/>, across archives found under <paramref name="path"/>.
    /// Filenames only - never reads entry contents.</summary>
    public static IEnumerable<FileStat> SearchEntries(string deviceId, string path, string query, bool caseSensitive, CancellationToken cancellationToken)
    {
        var archiveFiles = AdbService.FindFilesRecursive(deviceId, path, ArchiveFormats.ArchiveExcludeGlobs, cancellationToken);

        foreach (var archivePath in archiveFiles)
        {
            if (cancellationToken.IsCancellationRequested)
                yield break;

            if (!ArchiveFormats.IsNavigableArchive(PathHelper.GetFullName(archivePath), deviceId))
                continue;

            ArchiveToc toc;
            try
            {
                toc = ArchiveListing.GetOrFetchToc(deviceId, archivePath, cancellationToken);
            }
            catch
            {
                continue;
            }

            foreach (var entry in toc.Entries)
            {
                if (cancellationToken.IsCancellationRequested)
                    yield break;

                var entryName = PathHelper.GetFullName(entry.Path);
                if (!SearchQuery.Matches(entryName, query, caseSensitive))
                    continue;

                yield return new FileStat(
                    entryName,
                    ArchivePath.Join(archivePath, entry.Path),
                    entry.IsDirectory ? AbstractFile.FileType.Folder : AbstractFile.FileType.File,
                    false,
                    entry.IsDirectory ? null : entry.Size,
                    entry.Modified,
                    entry.Permissions);
            }
        }
    }
}

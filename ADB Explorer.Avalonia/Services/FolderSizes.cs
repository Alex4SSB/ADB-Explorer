using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>A folder's counted size and content.</summary>
public sealed record FolderSize(long Size, int Folders, int Files)
{
    public string SizeText => Size.BytesToSize(true);

    /// <summary>As the Windows app's FolderViewModel.ContentText.</summary>
    public string ContentText => string.Format(Strings.Resources.S_FOLDER_CONTENT_VALUE, Strings.Plurals.Folders(Folders), Strings.Plurals.Files(Files));
}

/// <summary>
/// The Windows app's "View size": folders counted on the device when asked, shared by the list's Size
/// column and the details pane. As there, a count lasts until the folder's parent is listed again.
/// </summary>
public static class FolderSizes
{
    private static readonly Dictionary<string, FolderSize> _counted = new(StringComparer.Ordinal);

    private static readonly HashSet<string> _counting = new(StringComparer.Ordinal);

    /// <summary>Raised on the UI thread with the folder's key when its count starts, ends or is forgotten.</summary>
    public static event Action<string>? Changed;

    private static string Key(string deviceId, string path) => $"{deviceId}\u001F{path}";

    public static FolderSize? Get(string deviceId, string path) => _counted.GetValueOrDefault(Key(deviceId, path));

    public static bool IsCounting(string deviceId, string path) => _counting.Contains(Key(deviceId, path));

    /// <summary>Whether <paramref name="key"/>, from <see cref="Changed"/>, is this folder's.</summary>
    public static bool IsKeyOf(string key, string deviceId, string path) => key == Key(deviceId, path);

    /// <summary>Forgets the counts of a folder's children, as its new listing has new items in the Windows app.</summary>
    public static void ForgetChildrenOf(string deviceId, string parent)
    {
        var prefix = Key(deviceId, parent.TrimEnd('/') + "/");
        foreach (var key in _counted.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            _counted.Remove(key);
            Changed?.Invoke(key);
        }
    }

    /// <summary>Counts a folder off the UI thread; a folder that can't be read offers the link again.</summary>
    public static async Task CountAsync(string deviceId, string path)
    {
        var key = Key(deviceId, path);
        if (!_counting.Add(key))
            return;

        Changed?.Invoke(key);

        try
        {
            _counted[key] = await Task.Run(() =>
            {
                int other = 0;
                AbstractFile.FolderTree[] tree;
                if (ArchivePath.TryParse(path, out var archive, out var inside, deviceId))
                    tree = FolderTrees.InArchive(deviceId, archive, inside);
                else
                    tree = FolderTrees.Get(deviceId, [path], out other);

                // Anything that isn't a folder counts as a file, links and unknown types included
                return new FolderSize(tree.Where(t => !t.IsFolder).Sum(t => t.Size ?? 0),
                                      tree.Count(t => t.IsFolder),
                                      tree.Count(t => !t.IsFolder) + other);
            });
        }
        catch (Exception)
        {
            // Not counted
        }

        Dispatcher.UIThread.VerifyAccess();
        _counting.Remove(key);
        Changed?.Invoke(key);
    }
}

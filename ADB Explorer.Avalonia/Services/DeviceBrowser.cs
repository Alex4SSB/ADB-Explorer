using System.Collections.Concurrent;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using ADB_Explorer.AvaloniaUI.Models;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>Device list and folder listing over the adb server, for the proof of concept.</summary>
public sealed class DeviceBrowser
{
    private const string LsV2Feature = "ls_v2";

    private const uint TypeMask = 0xF000;
    private const uint DirectoryType = 0x4000;
    private const uint SymlinkType = 0xA000;

    private readonly AdbClient _client = new();

    private readonly ConcurrentDictionary<string, bool> _lsV2 = new();

    /// <summary>Starts the adb server if none is running, and returns the adb path used.</summary>
    public string StartServer()
    {
        var adb = AdbLocator.Find()
            ?? throw new FileNotFoundException("adb was not found. Put it on PATH, set ADB_PATH, or install the Android SDK platform tools.");

        AdbServer.Instance.StartServer(adb, restartServerIfNewer: false);

        return adb;
    }

    public IReadOnlyList<DeviceItem> GetDevices()
        => [.. _client.GetDevices()
            .Where(d => d.State == DeviceState.Online)
            .Select(d => new DeviceItem(d))];

    /// <summary>The folder's entries, folders first; throws if adbd can't list it.</summary>
    public IReadOnlyList<FileItem> List(DeviceData device, string path)
    {
        var useV2 = _lsV2.GetOrAdd(device.Serial, _ => _client.GetFeatureSet(device).Contains(LsV2Feature));

        // A listing leaves the socket mid-protocol, so each one gets its own service
        using var sync = new SyncService(device);
        IEnumerable<FileItem> items;
        if (useV2)
        {
            items = sync.GetDirectoryListingEx(path)
                .Select(e => Create(path, e.Path, (uint)e.FileMode, (long)e.Size, e.ModifiedTime));
        }
        else
        {
            items = sync.GetDirectoryListing(path)
                .Select(e => Create(path, e.Path, (uint)e.FileMode, e.Size, e.Time));
        }

        return [.. items
            .Where(i => i.Name is not ("." or ".."))
            .OrderByDescending(i => i.IsFolderLike)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static FileItem Create(string folder, string name, uint mode, long size, DateTimeOffset modified)
    {
        var kind = (mode & TypeMask) switch
        {
            DirectoryType => FileKind.Folder,
            SymlinkType => FileKind.Link,
            _ => FileKind.File,
        };

        return new(name, CombinePath(folder, name), kind, size, modified);
    }

    public static string CombinePath(string folder, string name) => folder.EndsWith('/') ? folder + name : $"{folder}/{name}";

    /// <summary>The parent of a device path, or <see langword="null"/> at the root.</summary>
    public static string? Parent(string path)
    {
        var trimmed = path.TrimEnd('/');
        if (trimmed.Length == 0)
            return null;

        var slash = trimmed.LastIndexOf('/');

        return slash <= 0 ? "/" : trimmed[..slash];
    }
}

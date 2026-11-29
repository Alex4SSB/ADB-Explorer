using System.Runtime.InteropServices.ComTypes;
using Vanara.PInvoke;
using static Vanara.PInvoke.Ole32;
using static Vanara.PInvoke.PortableDeviceApi;

namespace ADB_Explorer.Services;

/// <summary>Whether a phone's MTP connection can transfer files right now.</summary>
public enum MtpState
{
    /// <summary>No MTP interface for the phone (e.g. USB mode isn't File transfer, or no USB at all).</summary>
    None,

    /// <summary>The MTP interface is there, but lists no storage - the phone is locked, or hasn't allowed access yet.</summary>
    NoStorage,

    Ready,
}

/// <summary>
/// A phone's MTP connection, through Windows Portable Devices: its shared storage, files pushed and pulled by device path.
/// One transfer at a time, as MTP runs a single session.
/// </summary>
internal sealed class MtpDevice : IDisposable
{
    private const int ChunkSize = 1 << 20;

    // Shared storage paths, all the internal storage MTP shows
    private static readonly string[] SharedRoots = ["/sdcard/", "/storage/emulated/0/", "/storage/self/primary/", "/mnt/sdcard/"];

    private readonly IPortableDevice _device;
    private readonly IPortableDeviceContent _content;
    private readonly IPortableDeviceProperties _properties;
    private readonly Lock _lock = new();

    // Folder object ID -> its children by name, listed once per folder
    private readonly Dictionary<string, Dictionary<string, (string Id, bool IsFolder)>> _children = [];

    public string PnpId { get; }

    private MtpDevice(string pnpId, IPortableDevice device)
    {
        PnpId = pnpId;
        _device = device;
        _content = device.Content();
        _properties = _content.Properties();
    }

    /// <summary>The MTP device interface of the phone with this USB serial, or null.</summary>
    public static string? FindPnpId(string serial)
    {
        try
        {
            var manager = (IPortableDeviceManager)new PortableDeviceManager();

            return manager.GetDevices(true)
                .FirstOrDefault(id => string.Equals(NativeMethods.GetUsbSerialOfInterface(id), serial, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static MtpDevice? Open(string pnpId)
    {
        try
        {
            var client = (IPortableDeviceValues)new PortableDeviceValues();
            client.SetStringValue(WPD_CLIENT_NAME, "ADB Explorer");

            var device = (IPortableDevice)new PortableDeviceFTM();
            device.Open(pnpId, client);

            return new(pnpId, device);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The path under shared storage, e.g. <c>DCIM/a.jpg</c> for <c>/sdcard/DCIM/a.jpg</c>; null if MTP can't reach it.</summary>
    // App folders: not indexed by MediaProvider (no per-file cost, see LanePlanner.SharedStorageFileCap), and hidden from MTP since Android 11
    private static readonly string[] AppFolders = ["Android/data", "Android/obb"];

    /// <summary>The path under shared storage, or <see langword="null"/> when it's elsewhere (app folders under Android/ included).</summary>
    public static string? SharedRelativePath(string devicePath)
    {
        foreach (var root in SharedRoots)
        {
            if (!devicePath.StartsWith(root, StringComparison.Ordinal))
                continue;

            var relative = devicePath[root.Length..].Trim('/');

            return AppFolders.Any(f => IsUnder(relative, f)) ? null : relative;
        }

        return null;
    }

    // Shared storage is case-insensitive
    private static bool IsUnder(string relative, string folder)
        => relative.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            && (relative.Length == folder.Length || relative[folder.Length] == '/');

    public static bool CanReach(string devicePath) => SharedRelativePath(devicePath) is { Length: > 0 };

    /// <summary>Lists the storages now, as phones hide them while locked (on most, not all) - so it's checked live.</summary>
    public MtpState State()
    {
        try
        {
            return InternalStorageId() is null ? MtpState.NoStorage : MtpState.Ready;
        }
        catch (Exception)
        {
            return MtpState.None;
        }
    }

    /// <summary>The fixed storage (internal), or the first one if none says so.</summary>
    private string? InternalStorageId()
    {
        lock (_lock)
        {
            var keys = Keys(WPD_FUNCTIONAL_OBJECT_CATEGORY, WPD_STORAGE_TYPE);
            string? first = null;

            foreach (var id in _content.EnumObjects(0, WPD_DEVICE_OBJECT_ID, null).Enumerate())
            {
                var values = _properties.GetValues(id, keys);
                if (values.GetGuidValue(WPD_FUNCTIONAL_OBJECT_CATEGORY) != WPD_FUNCTIONAL_CATEGORY_STORAGE)
                    continue;

                first ??= id;

                if (values.GetUnsignedIntegerValue(WPD_STORAGE_TYPE) == (uint)WPD_STORAGE_TYPE_VALUES.WPD_STORAGE_TYPE_FIXED_RAM)
                    return id;
            }

            return first;
        }
    }

    /// <summary>Pushes <paramref name="source"/> to <paramref name="devicePath"/>, replacing a file there; <paramref name="progress"/> gets the bytes so far.</summary>
    public void Push(Stream source, string devicePath, long size, Action<long> progress, in bool canceled)
    {
        var (folder, name) = Split(devicePath);
        string parentId;
        lock (_lock)
        {
            parentId = ResolveFolder(folder, create: true)!;

            // MTP doesn't overwrite; the old file goes first. Listed afresh, as adb may have written it since
            _children.Remove(parentId);
            if (List(parentId).Remove(name, out var existing))
                Delete(existing.Id);
        }

        var values = (IPortableDeviceValues)new PortableDeviceValues();
        values.SetStringValue(WPD_OBJECT_PARENT_ID, parentId);
        values.SetStringValue(WPD_OBJECT_NAME, name);
        values.SetStringValue(WPD_OBJECT_ORIGINAL_FILE_NAME, name);
        values.SetUnsignedLargeIntegerValue(WPD_OBJECT_SIZE, (ulong)size);
        values.SetGuidValue(WPD_OBJECT_CONTENT_TYPE, WPD_CONTENT_TYPE_GENERIC_FILE);
        values.SetGuidValue(WPD_OBJECT_FORMAT, WPD_OBJECT_FORMAT_UNSPECIFIED);

        uint optimal = 0;
        _content.CreateObjectWithPropertiesAndData(values, out var stream, ref optimal);

        var buffer = new byte[ChunkSize];
        long done = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (canceled)
            {
                stream.Revert();
                throw new OperationCanceledException();
            }

            stream.Write(buffer, read, IntPtr.Zero);
            done += read;
            progress(done);
        }

        stream.Commit(0);

        // The new object's ID isn't known here, so the folder is listed again when next needed
        lock (_lock)
            _children.Remove(parentId);
    }

    /// <summary>Pulls <paramref name="devicePath"/> into <paramref name="target"/>; <paramref name="progress"/> gets the bytes so far.</summary>
    public void Pull(string devicePath, Stream target, Action<long> progress, in bool canceled)
    {
        var (folder, name) = Split(devicePath);
        string id;
        lock (_lock)
        {
            if (ResolveFolder(folder, create: false) is not { } parentId
                || !TryGetChild(parentId, name, out var file) || file.IsFolder)
            {
                throw new FileNotFoundException(devicePath);
            }

            id = file.Id;
        }

        var stream = _content.Transfer().GetStream(id, WPD_RESOURCE_DEFAULT, STGM.STGM_READ, out _);
        var buffer = new byte[ChunkSize];
        var readPtr = Marshal.AllocHGlobal(sizeof(int));
        long done = 0;

        try
        {
            while (true)
            {
                if (canceled)
                    throw new OperationCanceledException();

                stream.Read(buffer, buffer.Length, readPtr);
                var read = Marshal.ReadInt32(readPtr);
                if (read <= 0)
                    break;

                target.Write(buffer, 0, read);
                done += read;
                progress(done);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(readPtr);
            Marshal.ReleaseComObject(stream);
        }
    }

    private static (string Folder, string Name) Split(string devicePath)
    {
        var relative = SharedRelativePath(devicePath) ?? throw new ArgumentException($"Not on shared storage: {devicePath}");
        var slash = relative.LastIndexOf('/');

        return slash < 0 ? ("", relative) : (relative[..slash], relative[(slash + 1)..]);
    }

    /// <summary>The folder's object ID under internal storage, creating missing folders when asked.</summary>
    private string? ResolveFolder(string relative, bool create)
    {
        var current = InternalStorageId() ?? throw new IOException("MTP storage isn't available");

        foreach (var name in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryGetChild(current, name, out var child) && child.IsFolder)
            {
                current = child.Id;
                continue;
            }

            if (!create)
                return null;

            var children = List(current);

            var values = (IPortableDeviceValues)new PortableDeviceValues();
            values.SetStringValue(WPD_OBJECT_PARENT_ID, current);
            values.SetStringValue(WPD_OBJECT_NAME, name);
            values.SetStringValue(WPD_OBJECT_ORIGINAL_FILE_NAME, name);
            values.SetGuidValue(WPD_OBJECT_CONTENT_TYPE, WPD_CONTENT_TYPE_FOLDER);
            values.SetGuidValue(WPD_OBJECT_FORMAT, WPD_OBJECT_FORMAT_PROPERTIES_ONLY);

            var id = _content.CreateObjectWithPropertiesOnly(values);
            children[name] = (id, true);
            current = id;
        }

        return current;
    }

    /// <summary>
    /// A child by name; on a miss the folder is listed again before giving up, since adb may have created it
    /// after the cached listing (MTP would then fail creating it, or not find it).
    /// </summary>
    private bool TryGetChild(string folderId, string name, out (string Id, bool IsFolder) child)
    {
        if (List(folderId).TryGetValue(name, out child))
            return true;

        _children.Remove(folderId);

        return List(folderId).TryGetValue(name, out child);
    }

    private Dictionary<string, (string Id, bool IsFolder)> List(string folderId)
    {
        if (_children.TryGetValue(folderId, out var cached))
            return cached;

        var keys = Keys(WPD_OBJECT_ORIGINAL_FILE_NAME, WPD_OBJECT_CONTENT_TYPE);
        var children = new Dictionary<string, (string, bool)>(StringComparer.Ordinal);

        foreach (var id in _content.EnumObjects(0, folderId, null).Enumerate())
        {
            var values = _properties.GetValues(id, keys);
            children[values.GetStringValue(WPD_OBJECT_ORIGINAL_FILE_NAME)] = (id, values.GetGuidValue(WPD_OBJECT_CONTENT_TYPE) == WPD_CONTENT_TYPE_FOLDER);
        }

        return _children[folderId] = children;
    }

    private void Delete(string id)
    {
        var ids = (IPortableDevicePropVariantCollection)new PortableDevicePropVariantCollection();
        using var value = new PROPVARIANT(id, VarEnum.VT_LPWSTR);
        ids.Add(value);
        _content.Delete(DELETE_OBJECT_OPTIONS.PORTABLE_DEVICE_DELETE_NO_RECURSION, ids);
    }

    private static IPortableDeviceKeyCollection Keys(params PROPERTYKEY[] keys)
    {
        var collection = (IPortableDeviceKeyCollection)new PortableDeviceKeyCollection();
        foreach (var key in keys)
            collection.Add(key);

        return collection;
    }

    public void Dispose()
    {
        try
        {
            _device.Close();
        }
        catch (Exception)
        {
            // Already gone with the phone
        }
    }
}

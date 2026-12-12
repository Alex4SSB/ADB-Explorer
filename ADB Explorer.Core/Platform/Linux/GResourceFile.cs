using System.Runtime.InteropServices;
using System.Text;

namespace ADB_Explorer.Platform.Linux;

/// <summary>
/// Reads the GResource bundle a GLib program or library carries in its ELF <c>.gresource.*</c> section,
/// as the <c>gresource</c> tool does, through GIO, so compressed entries come out as stored text.
/// </summary>
public static partial class GResourceFile
{
    private const string Gio = "libgio-2.0.so.0";

    private const string GLib = "libglib-2.0.so.0";

    /// <summary>The text of every resource whose path matches <paramref name="filter"/>, by path; empty when the file has none.</summary>
    public static IReadOnlyDictionary<string, string> ReadAll(string elfPath, Func<string, bool> filter)
    {
        Dictionary<string, string> result = [];
        if (ElfSection(elfPath, ".gresource.") is not { } bundle)
            return result;

        var handle = GCHandle.Alloc(bundle, GCHandleType.Pinned);
        var bytes = IntPtr.Zero;
        var resource = IntPtr.Zero;
        try
        {
            bytes = g_bytes_new(handle.AddrOfPinnedObject(), (nuint)bundle.Length);
            resource = g_resource_new_from_data(bytes, out var error);
            if (resource == IntPtr.Zero)
            {
                FreeError(error);
                return result;
            }

            foreach (var path in Paths(resource, "/").Where(filter))
            {
                var data = g_resource_lookup_data(resource, path, 0, out var lookupError);
                if (data == IntPtr.Zero)
                {
                    FreeError(lookupError);
                    continue;
                }

                var pointer = g_bytes_get_data(data, out var size);
                result[path] = pointer == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(pointer, (int)size).TrimEnd('\0');
                g_bytes_unref(data);
            }
        }
        finally
        {
            if (resource != IntPtr.Zero)
                g_resource_unref(resource);

            if (bytes != IntPtr.Zero)
                g_bytes_unref(bytes);

            handle.Free();
        }

        return result;
    }

    private static IEnumerable<string> Paths(IntPtr resource, string folder)
    {
        var children = g_resource_enumerate_children(resource, folder, 0, out var error);
        if (children == IntPtr.Zero)
        {
            FreeError(error);
            yield break;
        }

        List<string> names = [];
        for (var i = 0; Marshal.ReadIntPtr(children, i * IntPtr.Size) is var item && item != IntPtr.Zero; i++)
        {
            names.Add(Marshal.PtrToStringUTF8(item) ?? "");
        }

        g_strfreev(children);

        foreach (var name in names)
        {
            // Folders end with a slash
            if (name.EndsWith('/'))
            {
                foreach (var path in Paths(resource, folder + name))
                {
                    yield return path;
                }
            }
            else
            {
                yield return folder + name;
            }
        }
    }

    private static void FreeError(IntPtr error)
    {
        if (error != IntPtr.Zero)
            g_error_free(error);
    }

    /// <summary>The bytes of the first section whose name starts with <paramref name="prefix"/> in a 64-bit little-endian ELF file.</summary>
    public static byte[]? ElfSection(string path, string prefix)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);

        var ident = reader.ReadBytes(16);
        if (ident.Length < 16 || ident[0] != 0x7F || ident[1] != 'E' || ident[2] != 'L' || ident[3] != 'F' || ident[4] != 2 || ident[5] != 1)
            return null;

        stream.Position = 0x28;
        var sectionTable = reader.ReadInt64();
        stream.Position = 0x3A;
        var entrySize = reader.ReadUInt16();
        var count = reader.ReadUInt16();
        var namesIndex = reader.ReadUInt16();
        if (sectionTable <= 0 || count == 0 || namesIndex >= count)
            return null;

        (uint Name, long Offset, long Size) Section(int index)
        {
            stream.Position = sectionTable + (long)index * entrySize;
            var name = reader.ReadUInt32();
            stream.Position += 4 + 8 + 8;
            var offset = reader.ReadInt64();
            var size = reader.ReadInt64();

            return (name, offset, size);
        }

        var names = Section(namesIndex);
        stream.Position = names.Offset;
        var nameTable = reader.ReadBytes((int)names.Size);

        for (var i = 0; i < count; i++)
        {
            var section = Section(i);
            if (section.Name >= nameTable.Length)
                continue;

            var end = Array.IndexOf(nameTable, (byte)0, (int)section.Name);
            if (end < 0)
                continue;

            var name = Encoding.ASCII.GetString(nameTable, (int)section.Name, end - (int)section.Name);
            if (!name.StartsWith(prefix, StringComparison.Ordinal))
                continue;

            stream.Position = section.Offset;

            return reader.ReadBytes((int)section.Size);
        }

        return null;
    }

    [LibraryImport(GLib)]
    private static partial IntPtr g_bytes_new(IntPtr data, nuint size);

    [LibraryImport(GLib)]
    private static partial IntPtr g_bytes_get_data(IntPtr bytes, out nuint size);

    [LibraryImport(GLib)]
    private static partial void g_bytes_unref(IntPtr bytes);

    [LibraryImport(GLib)]
    private static partial void g_strfreev(IntPtr strings);

    [LibraryImport(GLib)]
    private static partial void g_error_free(IntPtr error);

    [LibraryImport(Gio)]
    private static partial IntPtr g_resource_new_from_data(IntPtr data, out IntPtr error);

    [LibraryImport(Gio)]
    private static partial void g_resource_unref(IntPtr resource);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr g_resource_enumerate_children(IntPtr resource, string path, int flags, out IntPtr error);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr g_resource_lookup_data(IntPtr resource, string path, int flags, out IntPtr error);
}

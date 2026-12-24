namespace ADB_Explorer.Services;

using System.Runtime.InteropServices.ComTypes;
using System.Runtime.InteropServices.Marshalling;
using Vanara.PInvoke;
using static Vanara.PInvoke.Kernel32;
using static Vanara.PInvoke.Ole32;
using static Vanara.PInvoke.Shell32;
using static Vanara.PInvoke.User32;

#pragma warning disable SYSLIB1054 // Use 'LibraryImportAttribute' instead of 'DllImportAttribute' to generate P/Invoke marshalling code at compile time

public static partial class NativeMethods
{
    public interface IByteStruct
    {
        public byte[] Bytes { get; }
    }

    /// <summary>
    /// This app's own drag/clipboard payload: a magic number, then length-prefixed UTF-8 strings and an item count.
    /// Every field is checked on read, so a partial, zero-filled or foreign buffer is rejected instead of throwing.
    /// </summary>
    /// <param name="Items">Paths relative to the parent: names, unless they come from several folders.</param>
    public sealed record AdbDragList(string DeviceId, string ParentFolder, string[] Items) : IByteStruct
    {
        private const int MAGIC = 0x31584241; // "ABX1"

        public static AdbDragList Create(LogicalDeviceViewModel device, IEnumerable<FileClass> files)
        {
            var parentFolder = files.First().ParentPath;
            if (parentFolder == AdbExplorerConst.RECYCLE_PATH)
                return new(device.ID, parentFolder, [.. files.Select(f => f.TrashIndex!.RecycleName)]);

            if (files.All(f => f.ParentPath == parentFolder))
                return new(device.ID, parentFolder, [.. files.Select(f => f.FullName)]);

            return FromPaths(device.ID, [.. files.Select(f => f.FullPath)]);
        }

        /// <summary>Items of several folders, by their paths under the deepest one that holds them all.</summary>
        internal static AdbDragList FromPaths(string deviceId, string[] paths)
        {
            var common = PathHelper.GetLowestCommonParent(paths, deviceId);

            // One of them may be the folder that holds the others
            if (paths.Contains(common))
                common = PathHelper.GetParentPath(common, deviceId);

            var prefix = common.TrimEnd('/').Length + 1;

            return new(deviceId, common, [.. paths.Select(path => path[prefix..])]);
        }

        public byte[] Bytes
        {
            get
            {
                using MemoryStream stream = new();
                using (BinaryWriter writer = new(stream, Encoding.UTF8, leaveOpen: true))
                {
                    writer.Write(MAGIC);
                    writer.Write(DeviceId);
                    writer.Write(ParentFolder);
                    writer.Write(Items.Length);

                    foreach (var item in Items)
                        writer.Write(item);
                }

                return stream.ToArray();
            }
        }

        /// <summary>Returns null when the buffer isn't a complete payload.</summary>
        public static AdbDragList? TryRead(MemoryStream stream)
        {
            try
            {
                stream.Position = 0;
                using BinaryReader reader = new(stream, Encoding.UTF8, leaveOpen: true);

                if (reader.ReadInt32() != MAGIC)
                    return null;

                var deviceId = reader.ReadString();
                var parentFolder = reader.ReadString();
                var count = reader.ReadInt32();

                // Each item takes at least its length byte, so a larger count can't be real
                if (string.IsNullOrEmpty(deviceId) || string.IsNullOrEmpty(parentFolder) || count < 1 || count > stream.Length - stream.Position)
                    return null;

                var items = new string[count];
                for (int i = 0; i < count; i++)
                    items[i] = reader.ReadString();

                return new(deviceId, parentFolder, items);
            }
            catch (Exception e) when (e is EndOfStreamException or IOException or FormatException or DecoderFallbackException)
            {
                return null;
            }
        }
    }

    [DllImport("Shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(HANDLE hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    /// <summary>The paths in a data object's CF_HDROP, read from the source's own COM object.</summary>
    public static string[] GetFileDropPaths(IDataObject dataObject)
    {
        var format = new FORMATETC
        {
            cfFormat = Vanara.PInvoke.CLIPFORMAT.CF_HDROP,
            dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            tymed = TYMED.TYMED_HGLOBAL,
        };

        dataObject.GetData(ref format, out var medium);
        try
        {
            var count = DragQueryFile(medium.unionmember, uint.MaxValue, null, 0);
            var paths = new string[count];
            for (uint i = 0; i < count; i++)
            {
                var path = new StringBuilder((int)DragQueryFile(medium.unionmember, i, null, 0) + 1);
                DragQueryFile(medium.unionmember, i, path, (uint)path.Capacity);
                paths[i] = path.ToString();
            }

            return paths;
        }
        finally
        {
            ReleaseStgMedium(medium);
        }
    }

    /// <summary>
    /// Hands a COM object to another thread: <paramref name="dataObject"/> is marshaled here, and the returned
    /// function unmarshals it on the thread that calls it (once), so its calls don't go through this one.
    /// </summary>
    public static Func<IDataObject> MarshalToThread(IDataObject dataObject)
    {
        var iid = typeof(IDataObject).GUID;
        CoMarshalInterThreadInterfaceInStream(iid, dataObject, out var stream).ThrowIfFailed();

        return () =>
        {
            CoGetInterfaceAndReleaseStream(stream, iid, out var unmarshaled).ThrowIfFailed();

            return (IDataObject)unmarshaled;
        };
    }

    /// <summary>
    /// Presses Esc for the app in the foreground, the source of an external drag, whose drag loop takes it as a cancel.
    /// Never for this app, whose own drags are cancelled by their drop source.
    /// </summary>
    public static void CancelForegroundDrag()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var processId);
        if (processId == Environment.ProcessId)
            return;

        keybd_event(VK.VK_ESCAPE, 0, 0);
        keybd_event(VK.VK_ESCAPE, 0, KEYEVENTF.KEYEVENTF_KEYUP);
    }

    public static unsafe void SaveComStreamToFile(IStream source, string filePath)
    {
        // Read, not IStream.CopyTo, which some sources don't implement (Firefox)
        using var file = new FileStream(filePath, FileMode.Create, System.IO.FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        int read;
        do
        {
            read = 0;
            source.Read(buffer, buffer.Length, (IntPtr)(&read));
            file.Write(buffer, 0, read);
        }
        while (read > 0);
    }
}

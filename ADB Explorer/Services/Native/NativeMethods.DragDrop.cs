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
    [GeneratedComInterface]
    [Guid("00000121-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public partial interface IDropSource
    {
        [PreserveSig]
        int QueryContinueDrag(int fEscapePressed, uint grfKeyState);
        [PreserveSig]
        int GiveFeedback(uint dwEffect);
    }

    // PreserveSig = false throws on failure; a return type would become an extra [out, retval] argument
    [DllImport("Ole32.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void DoDragDrop(IDataObject dataObject, IDropSource dropSource, DragDropEffects allowedEffects, out DragDropEffects finalEffect);

    public static DragDropEffects MDoDragDrop(IDataObject dataObject, IDropSource dropSource, DragDropEffects allowedEffects)
    {
        DoDragDrop(dataObject, dropSource, allowedEffects, out var finalEffect);

        return finalEffect;
    }

    /// <summary>
    /// CFSTR_DROPDESCRIPTION, written to the source data object by a shell drop target.
    /// </summary>
    public record DropDescription(DROPIMAGETYPE Type, string Message, string Insert)
    {
        /// <summary>True when the target describes the drop, rather than clearing its description.</summary>
        public bool IsValid => Type is not DROPIMAGETYPE.DROPIMAGE_INVALID && !string.IsNullOrEmpty(Message);

        public static DropDescription? FromBytes(byte[] bytes)
        {
            // DWORD type, then two WCHAR[MAX_PATH] strings
            if (bytes.Length < sizeof(int) + MAX_PATH * 2 * 2)
                return null;

            static string ReadString(byte[] bytes, int offset)
            {
                var text = Encoding.Unicode.GetString(bytes, offset, MAX_PATH * 2);
                var end = text.IndexOf('\0');
                return end < 0 ? text : text[..end];
            }

            return new((DROPIMAGETYPE)BitConverter.ToInt32(bytes, 0),
                       ReadString(bytes, sizeof(int)),
                       ReadString(bytes, sizeof(int) + MAX_PATH * 2));
        }
    }

    public interface IByteStruct
    {
        public byte[] Bytes { get; }
    }

    /// <summary>
    /// This app's own drag/clipboard payload: a magic number, then length-prefixed UTF-8 strings and an item count.
    /// Every field is checked on read, so a partial, zero-filled or foreign buffer is rejected instead of throwing.
    /// </summary>
    public sealed record AdbDragList(string DeviceId, string ParentFolder, string[] Items) : IByteStruct
    {
        private const int MAGIC = 0x31584241; // "ABX1"

        public static AdbDragList Create(LogicalDeviceViewModel device, IEnumerable<FileClass> files)
        {
            var parentFolder = files.First().ParentPath;
            string[] items = [.. parentFolder == AdbExplorerConst.RECYCLE_PATH
                ? files.Select(f => f.TrashIndex!.RecycleName)
                : files.Select(f => f.FullName)];

            return new(device.ID, parentFolder, items);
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

    [StructLayout(LayoutKind.Sequential)]
    public struct CFHDROP : IByteStruct
    {
        public DROPFILES dropFiles;
        public string[] fileNames;

        public byte[] Bytes
        {
            get
            {
                dropFiles.pFiles = (uint)Marshal.SizeOf<DROPFILES>();
                dropFiles.fWide = true;

                var names = string.Join('\0', fileNames) + "\0\0";
                var bytes = new byte[dropFiles.pFiles + Encoding.Unicode.GetByteCount(names)];
                BytesFromStructure(dropFiles).CopyTo(bytes, 0);
                Encoding.Unicode.GetBytes(names, bytes.AsSpan((int)dropFiles.pFiles));

                return bytes;
            }
        }

        public CFHDROP(IEnumerable<string> fileNames)
        {
            this.fileNames = [.. fileNames];
        }
    }

    /// <summary>
    /// IStream with its buffers as pointers, so a stream we serve doesn't get a managed array
    /// allocated and copied for every Read the shell makes.
    /// </summary>
    [ComImport]
    [Guid("0000000c-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPointerStream
    {
        [PreserveSig] HRESULT Read(IntPtr pv, int cb, IntPtr pcbRead);
        [PreserveSig] HRESULT Write(IntPtr pv, int cb, IntPtr pcbWritten);
        [PreserveSig] HRESULT Seek(long dlibMove, SeekOrigin dwOrigin, IntPtr plibNewPosition);
        [PreserveSig] HRESULT SetSize(long libNewSize);
        [PreserveSig] HRESULT CopyTo(IntPtr pstm, long cb, IntPtr pcbRead, IntPtr pcbWritten);
        [PreserveSig] HRESULT Commit(int grfCommitFlags);
        [PreserveSig] HRESULT Revert();
        [PreserveSig] HRESULT LockRegion(long libOffset, long cb, int dwLockType);
        [PreserveSig] HRESULT UnlockRegion(long libOffset, long cb, int dwLockType);
        [PreserveSig] HRESULT Stat(out STATSTG pstatstg, int grfStatFlag);
        [PreserveSig] HRESULT Clone(out IntPtr ppstm);
    }

    [DllImport("Shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(HANDLE hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    /// <summary>
    /// A stream over a copy of <paramref name="medium"/>'s memory, which is then released.
    /// Copied, as the source may own that memory (pUnkForRelease).
    /// </summary>
    public static IStream TakeHGlobalAsStream(ref STGMEDIUM medium)
    {
        byte[] content;
        try
        {
            var size = (int)GlobalSize(medium.unionmember);
            var data = GlobalLock(medium.unionmember);
            content = new byte[size];

            if (data != 0)
            {
                Marshal.Copy(data, content, 0, size);
                GlobalUnlock(medium.unionmember);
            }
        }
        finally
        {
            ReleaseStgMedium(medium);
        }

        CreateStreamOnHGlobal(IntPtr.Zero, true, out var stream).ThrowIfFailed();
        stream.Write(content, content.Length, 0);
        stream.Seek(0, 0, 0);

        return stream;
    }

    /// <summary>The paths in a data object's CF_HDROP, read from the source's own COM object.</summary>
    public static string[] GetFileDropPaths(IDataObject dataObject)
    {
        var format = new FORMATETC
        {
            cfFormat = AdbDataFormats.FileDrop,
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

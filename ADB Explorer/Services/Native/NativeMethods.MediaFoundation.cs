namespace ADB_Explorer.Services;

public static partial class NativeMethods
{
    public static readonly Guid MFT_CATEGORY_VIDEO_DECODER = new("d6c02d4b-6833-45b4-971a-05a4b04bab91");

    public static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");

    /// <summary>FOURCC 'HEVC'.</summary>
    public static readonly Guid MFVideoFormat_HEVC = new("43564548-0000-0010-8000-00aa00389b71");

    /// <summary>FOURCC 'AV01'.</summary>
    public static readonly Guid MFVideoFormat_AV1 = new("31305641-0000-0010-8000-00aa00389b71");

    // MFT_ENUM_FLAG_SYNCMFT | ASYNCMFT | HARDWARE | SORTANDFILTER
    public const uint MFT_ENUM_FLAG_ALL_USABLE = 0x01 | 0x02 | 0x04 | 0x40;

    [StructLayout(LayoutKind.Sequential)]
    public struct MFT_REGISTER_TYPE_INFO
    {
        public Guid guidMajorType;
        public Guid guidSubtype;
    }

    /// <param name="ppActivate">A CoTaskMem array of IMFActivate pointers, each to be released, then the array freed.</param>
    [DllImport("mfplat.dll")]
    public static extern int MFTEnumEx(Guid guidCategory, uint flags, in MFT_REGISTER_TYPE_INFO inputType,
        IntPtr outputType, out IntPtr ppActivate, out uint count);

    /// <summary>Whether Media Foundation has a decoder for video in <paramref name="subtype"/>.</summary>
    public static bool HasVideoDecoder(Guid subtype)
    {
        var input = new MFT_REGISTER_TYPE_INFO { guidMajorType = MFMediaType_Video, guidSubtype = subtype };
        if (MFTEnumEx(MFT_CATEGORY_VIDEO_DECODER, MFT_ENUM_FLAG_ALL_USABLE, input, IntPtr.Zero, out var activates, out var count) < 0)
            return false;

        for (var i = 0; i < count; i++)
            Marshal.Release(Marshal.ReadIntPtr(activates, i * IntPtr.Size));

        Marshal.FreeCoTaskMem(activates);

        return count > 0;
    }
}

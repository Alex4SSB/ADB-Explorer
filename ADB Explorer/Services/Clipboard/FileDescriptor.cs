using Vanara.Extensions;
using Vanara.Windows.Shell;
using static ADB_Explorer.Services.NativeMethods;
using FD_FLAGS = Vanara.PInvoke.Shell32.FD_FLAGS;
using FILEDESCRIPTOR = Vanara.PInvoke.Shell32.FILEDESCRIPTOR;
using FileFlagsAndAttributes = Vanara.PInvoke.FileFlagsAndAttributes;

namespace ADB_Explorer.Services;

public class FileGroup
{
    public readonly IEnumerable<FileDescriptor> FileDescriptors;

    private readonly byte[] _groupDescriptorBytes;

    public IEnumerable<byte> GroupDescriptorBytes => _groupDescriptorBytes;

    public IEnumerable<FileDescriptor.StreamContents> DataStreams => FileDescriptors.Select(f => f.Stream).OfType<FileDescriptor.StreamContents>();

    public FileGroup(IEnumerable<FileDescriptor> fileDescriptors)
    {
        FileDescriptors = fileDescriptors;

        _groupDescriptorBytes = FileGroupDescriptor.ToBytes([.. FileDescriptors.Select(FileGroupDescriptor.Create)]);
    }
}

/// <summary>
/// Class representing a virtual file for use by drag/drop or the clipboard.
/// </summary>
public class FileDescriptor
{
    public string Name { get; set; } = "";

    public Int64? Length { get; set; }

    public DateTime? ChangeTimeUtc { get; set; }

    public Func<bool>? SaveToFile { get; set; }

    public bool IsDirectory { get; set; }

    // Absent for descriptors built from an inbound drag/clipboard source outside our filesystem.
    public string? SourcePath { get; set; }

    /// <summary>A COM IStream pointer whose reference the caller takes over, or 0 when there's no data to give.</summary>
    public delegate IntPtr StreamContents();

    // Only set for descriptors we offer as drag/clipboard data; unset for inbound descriptors.
    public StreamContents? Stream { get; set; }

    public override string ToString() => Name;

    public FileDescriptor()
    {
    }

    public FileDescriptor(ShellItem shellItem)
    {
        try
        {
            // Remote file
            if (shellItem.ParsingName?.Contains("//uuid:") is true)
            {
                SourcePath = shellItem.ParsingName;

                try
                {
                    shellItem.Properties.TryGetValue<string>(Vanara.PInvoke.Ole32.PROPERTYKEY.System.FileName, out var name);
                    Name = name ?? "";
                }
                catch
                {
                    Name = shellItem.GetDisplayName(ShellItemDisplayString.ParentRelativeParsing) ?? "";
                }
            }
            else
                Name = shellItem.ParsingName ?? "";

            Name ??= "";
            Length = shellItem.IsFolder ? null : shellItem.PIDL?.Size;
            IsDirectory = shellItem.IsFolder;
        }
        catch
        {
            Name ??= shellItem?.ParsingName ?? "";
        }
    }

    public static FileDescriptor[]? GetDescriptors(IDataObject dataObject)
    {
        if (Data.CopyPaste.IsAndroid)
        {
            try
            {
                var self = Data.CopyPaste.SelfTransfer?.FileGroup?.FileDescriptors?.ToArray();
                return self is { Length: > 0 } ? self : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        try
        {
            if (dataObject.GetData(AdbDataFormats.FileDescriptor) is not MemoryStream fdStream)
                return null;

            var descriptors = FileGroupDescriptor.FromStream(fdStream);
            // Placeholder empty descriptor bytes (set before PrepareDescriptors finishes) hold no descriptors
            if (descriptors.Length == 0)
                return null;

            return [.. descriptors.Select(FileGroupDescriptor.GetFile)];
        }
        catch (COMException)
        {
            // Usually HRESULT.DV_E_FORMATETC
            // This happens when GetData in our own VFDO isn't ready yet
        }

        return null;
    }
}

/// <summary>
/// Reads and writes CFSTR_FILEDESCRIPTORW data: a count, then one <see cref="FILEDESCRIPTOR"/> per item.
/// </summary>
static class FileGroupDescriptor
{
    private static readonly int DescriptorSize = Marshal.SizeOf<FILEDESCRIPTOR>();

    public static byte[] ToBytes(IReadOnlyCollection<FILEDESCRIPTOR> descriptors)
    {
        List<byte> bytes = [.. BytesFromStructure((uint)descriptors.Count)];

        foreach (var item in descriptors)
            bytes.AddRange(BytesFromStructure(item));

        return [.. bytes];
    }

    /// <summary>Reads as many descriptors as the data holds, up to its count; a truncated tail is dropped.</summary>
    public static FILEDESCRIPTOR[] FromStream(Stream stream)
    {
        using BinaryReader reader = new(stream);

        uint count;
        try
        {
            count = reader.ReadUInt32();
        }
        catch (EndOfStreamException)
        {
            return [];
        }

        List<FILEDESCRIPTOR> descriptors = [];
        for (int i = 0; i < count; i++)
        {
            var fdBytes = reader.ReadBytes(DescriptorSize);
            if (fdBytes.Length < DescriptorSize)
                break;

            descriptors.Add(StructureFromBytes<FILEDESCRIPTOR>(fdBytes));
        }

        return [.. descriptors];
    }

    public static FILEDESCRIPTOR Create(FileDescriptor file)
    {
        FILEDESCRIPTOR descriptor = new()
        {
            cFileName = file.Name,
            dwFlags = FD_FLAGS.FD_PROGRESSUI | FD_FLAGS.FD_ATTRIBUTES | FD_FLAGS.FD_UNICODE,
            dwFileAttributes = FileFlagsAndAttributes.FILE_ATTRIBUTE_VIRTUAL,
        };

        if (file.IsDirectory)
            descriptor.dwFileAttributes |= FileFlagsAndAttributes.FILE_ATTRIBUTE_DIRECTORY;

        if (file.ChangeTimeUtc is { } changeTime)
        {
            descriptor.dwFlags |= FD_FLAGS.FD_WRITESTIME;
            descriptor.ftLastWriteTime = changeTime.ToFileTimeStruct();
        }

        if (file.Length is { } length)
        {
            descriptor.dwFlags |= FD_FLAGS.FD_FILESIZE;
            descriptor.nFileSize = unchecked((ulong)length);
        }

        return descriptor;
    }

    public static FileDescriptor GetFile(FILEDESCRIPTOR descriptor)
    {
        DateTime? changeTime = null;
        if (descriptor.dwFlags.HasFlag(FD_FLAGS.FD_WRITESTIME))
            changeTime = new FILETIME(descriptor.ftLastWriteTime).SafeDateTimeUTC;

        long? length = null;
        if (descriptor.dwFlags.HasFlag(FD_FLAGS.FD_FILESIZE))
            length = unchecked((long)descriptor.nFileSize);

        return new()
        {
            Name = descriptor.cFileName,
            IsDirectory = descriptor.dwFlags.HasFlag(FD_FLAGS.FD_ATTRIBUTES) && descriptor.dwFileAttributes.HasFlag(FileFlagsAndAttributes.FILE_ATTRIBUTE_DIRECTORY),
            Length = length,
            ChangeTimeUtc = changeTime,
        };
    }
}

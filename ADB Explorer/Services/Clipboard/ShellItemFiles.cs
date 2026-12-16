using Vanara.PInvoke;
using Vanara.Windows.Shell;

namespace ADB_Explorer.Services;

/// <summary>Shell items as the library's virtual files: their descriptors, and their content as a stream.</summary>
public static class ShellItemFiles
{
    /// <summary>A descriptor for a dragged or pasted shell item; one on a phone (MTP) keeps its path as <see cref="FileDescriptor.SourcePath"/>.</summary>
    public static FileDescriptor CreateDescriptor(ShellItem shellItem)
    {
        FileDescriptor descriptor = new();
        try
        {
            // Remote file
            if (shellItem.ParsingName?.Contains("//uuid:") is true)
            {
                descriptor.SourcePath = shellItem.ParsingName;

                try
                {
                    shellItem.Properties.TryGetValue<string>(Ole32.PROPERTYKEY.System.FileName, out var name);
                    descriptor.Name = name ?? "";
                }
                catch
                {
                    descriptor.Name = shellItem.GetDisplayName(ShellItemDisplayString.ParentRelativeParsing) ?? "";
                }
            }
            else
                descriptor.Name = shellItem.ParsingName ?? "";

            descriptor.Length = shellItem.IsFolder ? null : shellItem.PIDL?.Size;
            descriptor.IsDirectory = shellItem.IsFolder;
        }
        catch
        {
            if (string.IsNullOrEmpty(descriptor.Name))
                descriptor.Name = shellItem?.ParsingName ?? "";
        }

        return descriptor;
    }

    /// <summary>
    /// The content of the shell item at <paramref name="parsingName"/>, through its BHID_Stream handler. Opened anew on
    /// this thread, as reading through <paramref name="item"/> would run every call on the UI thread that created it.
    /// </summary>
    public static ShellContentStream OpenContent(ShellItem? item, string parsingName)
    {
        try
        {
            using var opened = ShellItem.Open(parsingName);

            return ShellContentStream.FromComStream(GetStream(opened));
        }
        catch when (item is not null)
        {
            return ShellContentStream.FromComStream(GetStream(item));
        }
    }

    private static System.Runtime.InteropServices.ComTypes.IStream GetStream(ShellItem item)
        => item.GetHandler<System.Runtime.InteropServices.ComTypes.IStream>(Shell32.ShellUtil.CreateBindCtx(STGM.STGM_READ), Shell32.BHID.BHID_Stream);
}

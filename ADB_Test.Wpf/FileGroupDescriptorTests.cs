#nullable enable

using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using Vanara.Extensions;
using static Vanara.PInvoke.Shell32;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace ADB_Test;

[TestClass]
public class FileGroupDescriptorTests
{
    private static readonly DateTime ChangeTime = new(2024, 3, 9, 14, 30, 5, DateTimeKind.Utc);

    private static FileDescriptor[] SampleFiles() =>
    [
        new() { Name = @"folder", IsDirectory = true, ChangeTimeUtc = ChangeTime },
        // Larger than 4 GiB, so both size halves are used
        new() { Name = @"folder\video.mp4", Length = 5_000_000_000, ChangeTimeUtc = ChangeTime },
        new() { Name = "\u05E9\u05DC\u05D5\u05DD \U0001F600.txt", Length = 0 },
    ];

    [TestMethod]
    public void DescriptorHasTheUnicodeLayout()
        => Assert.AreEqual(592, Marshal.SizeOf<FILEDESCRIPTOR>());

    [TestMethod]
    public void GroupBytesRoundTrip()
    {
        var files = SampleFiles();
        FileGroup group = new(files);

        using MemoryStream stream = new([.. group.GroupDescriptorBytes]);
        var read = FileGroupDescriptor.FromStream(stream).Select(FileGroupDescriptor.GetFile).ToArray();

        Assert.AreEqual(files.Length, read.Length);
        for (int i = 0; i < files.Length; i++)
        {
            Assert.AreEqual(files[i].Name, read[i].Name);
            Assert.AreEqual(files[i].IsDirectory, read[i].IsDirectory);
            Assert.AreEqual(files[i].Length, read[i].Length);
            Assert.AreEqual(files[i].ChangeTimeUtc, read[i].ChangeTimeUtc);
        }
    }

    [TestMethod]
    public void TruncatedDataKeepsWholeDescriptorsOnly()
    {
        var bytes = new FileGroup(SampleFiles()).GroupDescriptorBytes.ToArray();

        // Cut halfway through the last descriptor
        using MemoryStream stream = new(bytes[..^300]);

        Assert.AreEqual(2, FileGroupDescriptor.FromStream(stream).Length);
    }

    [TestMethod]
    public void EmptyPlaceholderHasNoDescriptors()
    {
        using MemoryStream stream = new([]);

        Assert.AreEqual(0, FileGroupDescriptor.FromStream(stream).Length);
    }

    // Bytes after a name's terminator must be zero, or leftover memory (earlier names, paths) reaches the target.
    // ToBytes gets a fresh, zeroed array, so this passes either way; if it ever writes into a pooled or reused
    // buffer, that buffer needs an explicit clear, and this test should poison it with 0x5A first.
    [TestMethod]
    public void NameTailsAreZero()
    {
        // A long name before a short one, so reused memory would leave the long name's tail behind
        FileDescriptor[] files = [new() { Name = new string('x', 200) + ".txt" }, new() { Name = "a.txt" }];
        var bytes = new FileGroup(files).GroupDescriptorBytes.ToArray();
        var size = Marshal.SizeOf<FILEDESCRIPTOR>();
        var nameOffset = (int)Marshal.OffsetOf<FILEDESCRIPTOR>(nameof(FILEDESCRIPTOR.cFileName));

        for (int i = 0; i < files.Length; i++)
        {
            var field = bytes.AsSpan(sizeof(uint) + i * size + nameOffset, size - nameOffset);
            var tail = field[((files[i].Name.Length + 1) * sizeof(char))..];

            Assert.IsFalse(tail.ContainsAnyExcept((byte)0), $"Descriptor {i} has data after its name");
        }
    }

    // Read back through the COM interface with Vanara's own parser, as a shell target would
    [TestMethod]
    public void VanaraReadsTheDataObjectDescriptors()
    {
        var files = SampleFiles();
        VirtualFileDataObject vfdo = new(DragDropEffects.Copy, VirtualFileDataObject.DataObjectMethod.Clipboard);
        vfdo.SetFileDescriptors(files, includeContent: false);

        var group = ((ComDataObject)vfdo).GetData<FILEGROUPDESCRIPTOR>(ShellClipboardFormat.CFSTR_FILEDESCRIPTORW);

        Assert.AreEqual((uint)files.Length, group.cItems);
        CollectionAssert.AreEqual(files.Select(f => f.Name).ToArray(), group.Select(fd => fd.cFileName).ToArray());
        Assert.AreEqual(5_000_000_000UL, group.fgd[1].nFileSize);
        Assert.IsTrue(group.fgd[0].dwFileAttributes.HasFlag(Vanara.PInvoke.FileFlagsAndAttributes.FILE_ATTRIBUTE_DIRECTORY));
    }
}

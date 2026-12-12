using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.Models;

public abstract class AbstractFile : ObservableObject
{
    public enum FilePathType
    {
        Android,
        Windows,
    }

    public enum RelationType
    {
        Ancestor,
        Descendant,
        Self,
        Unrelated,
    }

    public enum FileType
    {
        Socket,
        File,
        BlockDevice,
        Folder,
        CharDevice,
        FIFO,
        Unknown,
        BrokenLink,
        Gallery,
        EnterFolder,
    }

    [Flags]
    public enum SpecialFileType
    {
        Regular = 1,
        Folder = 2,
        Apk = 4,
        BrokenLink = 8,
        Unknown = 16,
        LinkOverlay = 32,
        Archive = 64,
        Gallery = 128,
        EnterFolder = 256,
    }

    public static string GetFileTypeName(FileType type) => type switch
    {
        FileType.Socket => Strings.Resources.S_FILE_SOCKET,
        FileType.File => Strings.Resources.S_MENU_FILE,
        FileType.BlockDevice => Strings.Resources.S_FILE_BLOCK,
        FileType.Folder => Strings.Resources.S_MENU_FOLDER,
        FileType.CharDevice => Strings.Resources.S_FILE_CHAR,
        FileType.FIFO => Strings.Resources.S_FILE_FIFO,
        FileType.BrokenLink => Strings.Resources.S_FILE_BROKEN_LINK,
        _ => Strings.Resources.S_FILE_UNKNOWN,
    };

    public record struct FolderTree(string Name, long? Size, double? Date)
    {
        public readonly bool IsFolder => Size is null;
    }
}

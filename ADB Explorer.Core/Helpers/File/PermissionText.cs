namespace ADB_Explorer.Helpers;

/// <summary>A file's permissions as <c>ls</c> writes them, one owner class at a time (<c>rw-</c>).</summary>
public static class PermissionText
{
    public static string User(UnixFileMode mode) => Format(mode, UnixFileMode.UserRead, UnixFileMode.UserWrite, UnixFileMode.UserExecute);

    public static string Group(UnixFileMode mode) => Format(mode, UnixFileMode.GroupRead, UnixFileMode.GroupWrite, UnixFileMode.GroupExecute);

    public static string Other(UnixFileMode mode) => Format(mode, UnixFileMode.OtherRead, UnixFileMode.OtherWrite, UnixFileMode.OtherExecute);

    public static string Format(UnixFileMode mode, UnixFileMode read, UnixFileMode write, UnixFileMode execute)
    {
        var r = mode.HasFlag(read) ? 'r' : '-';
        var w = mode.HasFlag(write) ? 'w' : '-';
        var x = mode.HasFlag(execute) ? 'x' : '-';

        return $"{r}{w}{x}";
    }
}

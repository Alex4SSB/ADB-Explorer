namespace ADB_Explorer.Models;

/// <summary>
/// Constants that depend on WPF types. The rest live in <see cref="AdbExplorerConst"/> (Core).
/// </summary>
public static class AppConst
{
    public static readonly Point DRAG_OFFSET_DEFAULT = new(48, 89);

    public static readonly Key[] NAVIGATION_KEYS = [Key.Enter, Key.Up, Key.Down, Key.Left, Key.Right, Key.Escape, Key.Home, Key.End];
}

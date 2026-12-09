namespace ADB_Explorer.Platform.Linux;

/// <summary>
/// The icon of the application that opens a MIME type by default: its <c>.desktop</c> file's <c>Icon=</c>,
/// an icon theme name or an absolute path. The Windows app marks video thumbnails with this icon.
/// </summary>
public sealed class DefaultAppIcons(IReadOnlyList<string> dataDirs, Func<string, string?> queryDesktopId)
{
    private readonly ConcurrentDictionary<string, string?> _icons = new();

    private static readonly Lazy<DefaultAppIcons> SystemInstance = new(() =>
        new(FileManagerNameLookup.XdgDataDirs(), FileManagerNameLookup.QueryDefaultHandler));

    /// <summary>The shared lookup for this machine, using the XDG folders and <c>xdg-mime</c>.</summary>
    public static DefaultAppIcons Current => SystemInstance.Value;

    /// <summary>The default application's icon for <paramref name="mimeType"/>, or null when none is set or it names no icon.</summary>
    public string? IconFor(string mimeType) => _icons.GetOrAdd(mimeType, Find);

    private string? Find(string mimeType)
    {
        var entry = FileManagerNameLookup.FindEntry(dataDirs, queryDesktopId(mimeType));
        return entry?.Get("Icon") is { Length: > 0 } icon ? icon : null;
    }
}

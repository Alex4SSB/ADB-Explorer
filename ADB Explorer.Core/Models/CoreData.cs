namespace ADB_Explorer.Models;

/// <summary>
/// App-wide state shared code reads, the Core counterpart of the Windows app's <c>Data</c>.
/// The Windows app keeps <see cref="Settings"/> pointing at its own settings object.
/// </summary>
public static class CoreData
{
    public static IAppSettings Settings { get; set; } = new DefaultAppSettings();
}

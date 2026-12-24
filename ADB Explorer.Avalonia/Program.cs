using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Avalonia;
using System.Runtime.InteropServices;

namespace ADB_Explorer.AvaloniaUI;

internal static partial class Program
{
    public static string SettingsPath { get; } = Path.Combine(SettingsStore.DefaultFolder, AdbExplorerConst.APP_SETTINGS_FILE);

    [STAThread]
    public static void Main(string[] args)
    {
        AppCrashHandler.Register();
        ReturnFreedImageMemory();

        // Read first: the "disable hardware acceleration" setting picks the renderer
        CoreData.Settings = SettingsStore.Read<AppSettingsBase>(SettingsPath);

        // The app language picked in Settings, else the system's, before any string is read
        _ = CoreData.Settings.OriginalUICulture;
        Strings.Resources.Culture = CoreData.Settings.ActualUICulture;

        BuildAvaloniaApp(CoreData.Settings.SwRender).StartWithClassicDesktopLifetime(args);
    }

    private const int M_MMAP_THRESHOLD = -3;

    [LibraryImport("libc")]
    private static partial int mallopt(int param, int value);

    /// <summary>
    /// glibc raises this limit as large blocks are freed, and then keeps their memory for itself: after
    /// scrolling a photo folder the app held hundreds of MB. Setting it keeps each image in a mapping of its own.
    /// </summary>
    private static void ReturnFreedImageMemory()
    {
        if (!OperatingSystem.IsLinux())
            return;

        try
        {
            _ = mallopt(M_MMAP_THRESHOLD, 128 * 1024);
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
        {
            // Another C library, without this setting
        }
    }

    // Also used by the XAML previewer
    public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(softwareRendering: false);

    private static AppBuilder BuildAvaloniaApp(bool softwareRendering)
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(EmojiFont.Options())
            .LogToTrace();

        if (!softwareRendering)
            return builder;

        return builder
            .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] })
            .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
            .With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Software] });
    }
}

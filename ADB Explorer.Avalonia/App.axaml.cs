using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.AvaloniaUI.Views;
using ADB_Explorer.Platform;
using ADB_Explorer.Platform.Linux;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        PlatformServices.Dispatcher = new AvaloniaUiDispatcher();

        if (OperatingSystem.IsLinux())
            PlatformServices.Shell = new LinuxPlatformShell();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            var window = new MainWindow { DataContext = new MainViewModel(Argument(args, "--open")) };
            desktop.MainWindow = window;

            if (Argument(args, "--snapshot") is { } snapshot)
                window.Opened += (_, _) => SaveSnapshotThenExit(window, desktop, snapshot);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static string? Argument(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);

        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>Developer aid: renders the window to a PNG once the first listing has had time to load.</summary>
    private static void SaveSnapshotThenExit(MainWindow window, IClassicDesktopStyleApplicationLifetime desktop, string path)
    {
        DispatcherTimer.RunOnce(() =>
        {
            var scale = window.RenderScaling;
            var size = new PixelSize((int)(window.Bounds.Width * scale), (int)(window.Bounds.Height * scale));
            using (var bitmap = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale)))
            {
                bitmap.Render(window);
                bitmap.Save(path, PngBitmapEncoderOptions.Default);
            }

            desktop.Shutdown();
        }, TimeSpan.FromSeconds(5));
    }
}

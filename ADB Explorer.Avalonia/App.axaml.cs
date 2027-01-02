using ADB_Explorer.AvaloniaUI.Controls;
using ADB_Explorer.AvaloniaUI.Services;
using ADB_Explorer.AvaloniaUI.ViewModels;
using ADB_Explorer.AvaloniaUI.Views;
using ADB_Explorer.Helpers;
using ADB_Explorer.Models;
using ADB_Explorer.Platform;
using ADB_Explorer.Services;
using ADB_Explorer.ViewModels;
using ADB_Explorer.Platform.Linux;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        PlatformServices.Dispatcher = new AvaloniaUiDispatcher();
        TrimmedTextToolTip.Register();

        if (OperatingSystem.IsLinux())
        {
            PlatformServices.Shell = new LinuxPlatformShell();
            LinuxLook.Apply(this);

            // A menu is a window of its own, so its shadow needs the same room as the main window's
            if (!X11FrameExtents.IsHonored)
            {
                Resources["AppMenuShadowMargin"] = default(Thickness);
                Resources["AppMenuShadow"] = default(BoxShadows);
                Resources["AppMenuCornerRadius"] = default(CornerRadius);
            }

            // Whether drags out of the app can let the file manager save them (XDS), found on a pool thread
            _ = DirectSaveSupport.Current;
        }

        var settingsPath = Program.SettingsPath;
        ThumbnailStore.Platform = new AvaloniaThumbnailPlatform();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Also runs when a signal ends the app, and after the exit work below, so its commands are in the file too
            AppDomain.CurrentDomain.ProcessExit += (_, _) => CoreData.LogFile.Stop();

            desktop.Exit += (_, _) =>
            {
                LinuxLook.Stop();
                if (ViewModels.SettingsPageViewModel.ResetOnExit)
                    ViewModels.SettingsPageViewModel.DeleteSettingsFile();
                else
                    SettingsStore.Write(settingsPath, CoreData.Settings);

                // Resolutions read while browsing only reach the thumbnail index here, as in the Windows app
                if (CoreData.Settings.PersistThumbs)
                    ThumbnailStore.SaveAllThumbsToCsv();
                else
                    ClearThumbnailCache();

                if (CoreData.Settings.KillAdbOnExit)
                    KillAdb();
            };

            var args = desktop.Args ?? [];
            var actions = new AppDeviceActions();
            CoreData.DeviceActions = actions;

            var devices = new Devices();
            CoreData.Devices = devices;

            var mdns = new MdnsService();
            actions.Mdns = mdns;

            var polling = new DevicePolling(devices) { MdnsService = mdns };
            var viewModel = new MainViewModel(devices, polling, actions, Argument(args, "--open")) { Mdns = mdns };
            ApkIconService.Platform = new AvaloniaApkIconPlatform(() => viewModel.Pane);
            var window = new MainWindow { DataContext = viewModel };

            // Developer aid: start on a page, such as --page Settings
            if (Enum.TryParse<Navigation.SpecialLocation>(Argument(args, "--page"), ignoreCase: true, out var page))
                viewModel.ActivePage = page;

            // Developer aid: open a settings group, such as --settings-group About
            if (Argument(args, "--settings-group") is { } groupName)
            {
                viewModel.SettingsPage.SelectedGroup = viewModel.SettingsPage.Groups.FirstOrDefault(g => g.Name.Equals(groupName, StringComparison.OrdinalIgnoreCase));
                viewModel.ActivePage = Navigation.SpecialLocation.Settings;
            }

            desktop.MainWindow = window;
            AppCrashHandler.Attach(window);

#if DEBUG
            DebugControl.Start(window, viewModel);
#endif

            var shutdown = new CancellationTokenSource();
            desktop.ShutdownRequested += (_, _) => shutdown.Cancel();
            _ = Task.Run(() => StartAdb(viewModel, polling, mdns, shutdown.Token));

            // A path picked in Settings is checked at once, and starts adb if it passes
            CoreData.Settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AppSettingsBase.ActiveAdbPath))
                    _ = Task.Run(() => StartAdb(viewModel, polling, mdns, shutdown.Token));
            };

            if (Argument(args, "--snapshot") is { } snapshot)
                window.Opened += (_, _) => SaveSnapshotThenExit(window, desktop, snapshot);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static int _adbStarted;

    // One adb check and switch at a time, so a later one can't be overtaken by an earlier, slower one
    private static readonly Lock _adbSwitch = new();

    /// <summary>Discovery is checked unless the user turned it off, for adb (ADB_MDNS=0) or in the settings.</summary>
    private static bool UsesMdns => !AdbService.IsMdnsDisabledByUser && CoreData.Settings.EnableMdns;

    /// <summary>Checks adb and starts its server off the UI thread, then begins polling devices.</summary>
    private static void StartAdb(MainViewModel viewModel, DevicePolling polling, MdnsService mdns, CancellationToken cancellationToken)
    {
        lock (_adbSwitch)
            CheckAndStartAdb(viewModel, polling, mdns, cancellationToken);
    }

    private static void CheckAndStartAdb(MainViewModel viewModel, DevicePolling polling, MdnsService mdns, CancellationToken cancellationToken)
    {
        // As the Windows app: the user's own adb path wins over the one found
        var manualPath = CoreData.Settings.ActiveAdbPath;
        AdbService.VerifyAdbVersion(string.IsNullOrEmpty(manualPath) ? AdbLocator.Find() ?? "" : manualPath);
        Dispatcher.UIThread.Post(viewModel.ApplyAdbStatus);

        if (AdbState.Current.Status is not AdbStatus.Valid)
        {
            Console.Error.WriteLine($"adb unavailable: {AdbState.Current.Status}");
            return;
        }

        // Started once; after a path change the old adb's server gives way to the new one's, and mDNS is checked again
        if (Interlocked.Exchange(ref _adbStarted, 1) == 1)
        {
            Dispatcher.UIThread.Post(() => viewModel.IsSwitchingAdb = true);
            try
            {
                AdbService.StopForNewAdb();
                if (!UsesMdns)
                    AdbService.KillAdbServer(restart: true);
                else
                    mdns.Restart().Wait(cancellationToken);
            }
            finally
            {
                Dispatcher.UIThread.Post(() => viewModel.IsSwitchingAdb = false);
            }

            return;
        }

        AdbService.ExecuteAdbCommand("start-server", out _, out _, cancellationToken);

        // As the Windows app: discovery is checked once adb runs, unless the user turned it off for adb
        if (UsesMdns)
            Dispatcher.UIThread.Post(mdns.Enable);

        polling.Start(cancellationToken);
    }

    private static string? Argument(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);

        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>Developer aid: renders the window to a PNG once the first listing has had time to load.</summary>
    /// <summary>Without "keep thumbnails", each device's thumbnail folder goes on exit, as in the Windows app.</summary>
    private static void ClearThumbnailCache()
    {
        try
        {
            foreach (var dir in Directory.GetDirectories(ThumbnailStore.Platform.AppDataPath))
                Directory.Delete(dir, true);
        }
        catch
        { }
    }

    /// <summary>Stops the adb server, as the Windows app does on exit when "kill adb on exit" is on.</summary>
    private static void KillAdb()
    {
        AdbService.CancelAllCommands();
        try
        {
            AdbService.KillAdbServer();
        }
        catch
        {
            // The server may be gone already, or adb not found
        }

        AdbService.WaitForCommands(TimeSpan.FromSeconds(1));
    }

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

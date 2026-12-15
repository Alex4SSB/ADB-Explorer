using System.Runtime.ExceptionServices;
using ADB_Explorer.AvaloniaUI.Views;
using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Services;

/// <summary>
/// Unhandled exceptions, as the Windows app handles them: the crash is saved to a local log, then, when
/// "Show crash report dialog" is on, the crash dialog offers to send a report before the app ends.
/// </summary>
public static class AppCrashHandler
{
    public static AvaloniaCrashReportPlatform Platform { get; } = new();

    private static MainWindow? _window;
    private static bool _crashDialogCompleted;

    /// <summary>Before anything else runs: every crash is saved, even one before the window exists.</summary>
    public static void Register()
    {
        CrashReportService.Platform = Platform;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
                CrashReportService.WriteLocalCrashLog(exception);
        };
    }

    /// <summary>Once the window is up: UI thread crashes can show the dialog in it.</summary>
    public static void Attach(MainWindow window)
    {
        _window = window;
        Platform.ViewModel = window.DataContext as ViewModels.MainViewModel;
        Dispatcher.UIThread.UnhandledException += OnUnhandledException;
    }

    private static void OnUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // The rethrow after the dialog ends the app
        if (_crashDialogCompleted)
            return;

        CrashReportService.WriteLocalCrashLog(e.Exception);

        if (!CoreData.Settings.ShowMessageOnCrash || _window is null)
            return;

        // Handled, so the app lives until the dialog is answered
        e.Handled = true;
        var exception = e.Exception;
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                await _window.ShowCrashDialogAsync(exception);
            }
            catch
            {
                // A dialog that can't be shown still ends with the crash
            }
            finally
            {
                _crashDialogCompleted = true;
                Dispatcher.UIThread.Post(() => ExceptionDispatchInfo.Capture(exception).Throw(), DispatcherPriority.Send);
            }
        });
    }
}

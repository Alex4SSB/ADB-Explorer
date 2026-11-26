namespace ADB_Explorer.Services;

/// <summary>The WPF UI thread, through <see cref="App"/>'s helpers that do nothing once the app is shutting down.</summary>
public sealed class WpfUiDispatcher : IUiDispatcher
{
    /// <summary>Without a dispatcher yet (before startup, in tests) every thread may touch the UI state.</summary>
    public bool CheckAccess() => App.AppDispatcher?.CheckAccess() ?? true;

    public void Post(Action action, UiPriority priority = UiPriority.Normal)
    {
        var wpfPriority = DispatcherPriority.Normal;
        if (priority is UiPriority.Background)
            wpfPriority = DispatcherPriority.Background;
        else if (priority is UiPriority.Idle)
            wpfPriority = DispatcherPriority.ContextIdle;

        App.SafeBeginInvoke(action, wpfPriority);
    }

    /// <summary>Runs directly when there's no dispatcher yet (before startup, in tests).</summary>
    public void Invoke(Action action)
    {
        if (App.AppDispatcher is null)
            action();
        else
            App.SafeInvoke(action);
    }

    public Task InvokeAsync(Action action)
    {
        var dispatcher = App.AppDispatcher;
        if (dispatcher is null || App.IsShuttingDown || dispatcher.HasShutdownStarted)
            return Task.CompletedTask;

        return dispatcher.InvokeAsync(action).Task;
    }
}

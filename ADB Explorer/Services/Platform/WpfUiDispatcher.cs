namespace ADB_Explorer.Services;

/// <summary>The WPF UI thread, through <see cref="App"/>'s helpers that do nothing once the app is shutting down.</summary>
public sealed class WpfUiDispatcher : IUiDispatcher
{
    public bool CheckAccess() => App.AppDispatcher?.CheckAccess() ?? false;

    public void Post(Action action, UiPriority priority = UiPriority.Normal)
    {
        var wpfPriority = DispatcherPriority.Normal;
        if (priority is UiPriority.Background)
            wpfPriority = DispatcherPriority.Background;

        App.SafeBeginInvoke(action, wpfPriority);
    }

    public void Invoke(Action action) => App.SafeInvoke(action);

    public Task InvokeAsync(Action action)
    {
        var dispatcher = App.AppDispatcher;
        if (dispatcher is null || App.IsShuttingDown || dispatcher.HasShutdownStarted)
            return Task.CompletedTask;

        return dispatcher.InvokeAsync(action).Task;
    }
}

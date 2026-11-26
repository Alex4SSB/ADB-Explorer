namespace ADB_Explorer.Platform;

public enum UiPriority
{
    Normal,

    /// <summary>After input and rendering, for work like filling a list in batches.</summary>
    Background,

    /// <summary>Once the UI is idle, after input, rendering and background work.</summary>
    Idle,
}

/// <summary>
/// Marshals work to the UI thread, so Core code doesn't depend on a UI framework's dispatcher.
/// Implementations do nothing once the app is shutting down.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>Whether the calling thread is the UI thread.</summary>
    bool CheckAccess();

    /// <summary>Queues <paramref name="action"/> on the UI thread without waiting for it.</summary>
    void Post(Action action, UiPriority priority = UiPriority.Normal);

    /// <summary>Runs <paramref name="action"/> on the UI thread and waits; runs it directly if already there.</summary>
    void Invoke(Action action);

    /// <summary>Runs <paramref name="action"/> on the UI thread and completes when it has run.</summary>
    Task InvokeAsync(Action action);
}

/// <summary>Runs everything on the calling thread: for tests and code running without a UI.</summary>
public sealed class InlineUiDispatcher : IUiDispatcher
{
    public bool CheckAccess() => true;

    public void Post(Action action, UiPriority priority = UiPriority.Normal) => action();

    public void Invoke(Action action) => action();

    public Task InvokeAsync(Action action)
    {
        action();

        return Task.CompletedTask;
    }
}

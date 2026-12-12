using ADB_Explorer.Platform;
using Avalonia.Threading;

namespace ADB_Explorer.AvaloniaUI.Services;

public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action, UiPriority priority = UiPriority.Normal)
    {
        var avaloniaPriority = DispatcherPriority.Normal;
        if (priority is UiPriority.Background)
            avaloniaPriority = DispatcherPriority.Background;
        else if (priority is UiPriority.Idle)
            avaloniaPriority = DispatcherPriority.ContextIdle;

        Dispatcher.UIThread.Post(action, avaloniaPriority);
    }

    public void Invoke(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Invoke(action);
    }

    public Task InvokeAsync(Action action) => Dispatcher.UIThread.InvokeAsync(action).GetTask();
}

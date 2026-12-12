using System.Collections.ObjectModel;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The operations every pane adds to, shown in the snackbar while they run.</summary>
public sealed partial class MainViewModel
{
    /// <summary>The shared operation queue: pushes and pulls run several at a time, as in the Windows app.</summary>
    public TransferQueue Queue { get; } = new();

    private OperationsSnackbarViewModel? _snackbar;

    /// <summary>The running operations, as the Windows app's snackbar.</summary>
    public OperationsSnackbarViewModel Snackbar => _snackbar ??= new(Queue);

    internal void Enqueue(TransferOperation operation) => Queue.AddOperation(operation);
}

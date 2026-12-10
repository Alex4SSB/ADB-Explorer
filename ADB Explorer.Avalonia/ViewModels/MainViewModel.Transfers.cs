using System.Collections.ObjectModel;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The transfers every pane adds to, shown in the window's status bar.</summary>
public sealed partial class MainViewModel
{
    private const int MaxShownTransfers = 3;

    /// <summary>The shared operation queue: pushes and pulls run several at a time, as in the Windows app.</summary>
    public TransferQueue Queue { get; } = new();

    /// <summary>The running pulls and pushes, and the latest that ended, newest first, for the status bar.</summary>
    public ObservableCollection<TransferOperation> Transfers { get; } = [];

    internal void Enqueue(TransferOperation operation)
    {
        Transfers.Insert(0, operation);

        // The status bar keeps the running ones and the latest few that ended; the queue keeps them all for the Operations page
        while (Transfers.Count > MaxShownTransfers && Transfers.LastOrDefault(t => !t.IsRunning) is { } ended)
        {
            Transfers.Remove(ended);
        }

        Queue.AddOperation(operation);
    }
}

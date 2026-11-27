using ADB_Explorer.Helpers;
using ADB_Explorer.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>One pull or push, as the status bar shows it: what, how far, and a way to stop it.</summary>
public sealed partial class TransferItem : ObservableObject
{
    private readonly CancellationTokenSource _cancel = new();

    public TransferItem(string title) => Title = title;

    public string Title { get; }

    public CancellationToken Token => _cancel.Token;

    [ObservableProperty]
    public partial double Percentage { get; set; }

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; set; } = true;

    [ObservableProperty]
    public partial bool HasFailed { get; set; }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel() => _cancel.Cancel();

    /// <summary>Takes the transfer's counters; call on the UI thread.</summary>
    public void Update(SyncTransfer transfer)
    {
        var total = transfer.TotalBytes;
        Percentage = total > 0 ? Math.Min(100, transfer.BytesTransferred * 100.0 / total) : 0;
        Detail = $"{transfer.FilesCompleted}/{transfer.FilesTotal} · {transfer.BytesTransferred.BytesToSize()} / {total.BytesToSize()}";
    }

    public void Finish(SyncTransferResult result)
    {
        IsRunning = false;
        Percentage = 100;

        if (result.Canceled)
            Detail = Strings.Resources.S_FILEOP_CANCELED;
        else if (result.Failed > 0 || result.FirstError is not null)
        {
            HasFailed = true;
            Detail = $"{Strings.Resources.S_FILEOP_FAILED}: {result.FirstError}";
        }
        else
            Detail = $"{Strings.Resources.S_FILEOP_COMPLETED} · {result.Bytes.BytesToSize()}";

        _cancel.Dispose();
    }
}

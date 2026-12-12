namespace ADB_Explorer.Services;

/// <summary>The Windows app's queue: the mounted drive, polling, refresh and progress view-models around the shared queue.</summary>
public class FileOperationQueue : FileOperationQueue<FileOperation>
{
    /// <summary>The mounted device's folder in File Explorer takes in what the operation changed on it.</summary>
    protected override void OnOperationAdded(FileOperation operation)
        => operation.WhenFinished(_ => DeviceMount.OnOperationFinished(operation));

    protected override void OnStopped(bool hadPush)
    {
        if (hadPush && !App.IsShuttingDown)
            App.SafeBeginInvoke(FileActionLogic.Refresh);
    }

    protected override void OnSyncingChanged()
        => Data.RuntimeSettings.IsPollingStopped = Data.Settings.StopPollingOnSync && IsSyncing;

    protected override bool TryGetProgress(FileOperation operation, PropertyChangedEventArgs e, out double percentage)
    {
        if (e.PropertyName is nameof(FileOperation.StatusInfo)
            && operation.StatusInfo is InProgSyncProgressViewModel { TotalPercentage: double total })
        {
            percentage = total;

            return true;
        }

        percentage = 0;

        return false;
    }
}

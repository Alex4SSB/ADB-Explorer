using Wpf.Ui.Abstractions.Controls;

namespace ADB_Explorer.ViewModels.Pages;

public partial class LogViewModel : ObservableObject, INavigationAware
{
    /// <summary>
    /// The log changed: entries were added, or with <see langword="true"/> the shown text has to be built again.
    /// Raised on any thread, inside the log's lock; handlers must not wait for the UI.
    /// </summary>
    public event Action<bool>? LogChanged;

    public event Action? RefreshControls;

    public LogViewModel()
    {
        Data.Settings.PropertyChanged += Settings_PropertyChanged;
        Data.CommandLog.CollectionChanged += CommandLog_CollectionChanged;

        Data.IsLogPaused.PropertyChanged += (s, e) => RefreshControls?.Invoke();
        Data.ClearLogs += (s, e) =>
        {
            Data.CommandLog.Clear();
            RefreshControls?.Invoke();
        };

        CoreData.LogFile.Changed += () => App.SafeBeginInvoke(UpdateLogFile);
        CoreData.LogFile.Failed += e => App.SafeBeginInvoke(() => FileActionLogic.ShowLogFileError(e));
    }

    public Task OnNavigatedToAsync()
    {
        Data.CurrentPage.Value = typeof(Views.Pages.LogPage);

        return Task.CompletedTask;
    }

    public Task OnNavigatedFromAsync() => Task.CompletedTask;

    private void UpdateLogFile()
    {
        var toggle = AppActions.ToggleActions.Find(a => a.FileAction.Name is FileAction.FileActionType.LogToFile)!;
        toggle.IsChecked.Value = CoreData.LogFile.IsActive;

        if (CoreData.LogFile.FilePath is { } path)
            toggle.Description.Value = string.Format(Strings.Resources.S_LOG_TO_FILE_ON, path);

        RefreshControls?.Invoke();
        LogChanged?.Invoke(true);
    }

    private void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettings.EnableLog) && !Data.Settings.EnableLog)
        {
            CoreData.LogFile.Stop();
            Data.CommandLog.Clear();
        }
    }

    private void CommandLog_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => LogChanged?.Invoke(e.Action is not NotifyCollectionChangedAction.Add);
}

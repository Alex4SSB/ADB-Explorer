using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using ADB_Explorer.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>The Operations page: the queue's operations the filters let through, newest first, as the Windows app's page.</summary>
public sealed partial class OperationsPageViewModel : ObservableObject
{
    public TransferQueue Queue { get; }

    /// <summary>What the list shows.</summary>
    public ObservableCollection<TransferOperation> Shown { get; } = [];

    public List<FileOpFilter> Filters => FileOpFilters.FilterList;

    /// <summary>The list's selection; Remove takes these, or everything when it's empty.</summary>
    public ObservableCollection<TransferOperation> Selected { get; } = [];

    public string RemoveTooltip => Strings.Plurals.RemoveOperations(Selected.Count > 0 ? Selected.Count : Queue.Operations.Count);

    public string ValidateTooltip => Strings.Plurals.ValidateOperations(Selected.Count);

    public string AutoPlayTooltip => Queue.IsAutoPlayStopped ? Strings.Resources.S_ENABLE_AUTO_PLAY : Strings.Resources.S_AUTO_PLAY_DISABLE;

    public bool IsAutoPlayStopped
    {
        get => Queue.IsAutoPlayStopped;
        set
        {
            if (Queue.IsAutoPlayStopped == value)
                return;

            Queue.IsAutoPlayStopped = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AutoPlayTooltip));
        }
    }

    public OperationsPageViewModel(TransferQueue queue)
    {
        Queue = queue;

        foreach (var operation in queue.Operations)
            operation.PropertyChanged += OnOperationChanged;

        queue.Operations.CollectionChanged += OnOperationsChanged;
        FileOpFilters.CheckedFilterCount.PropertyChanged += (_, _) => Refresh();
        Selected.CollectionChanged += (_, _) => UpdateActions();
        InitColumns();

        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove()
    {
        // A running operation is canceled rather than dropped
        List<TransferOperation> targets = Selected.Count > 0 ? [.. Selected] : [.. Queue.Operations];
        foreach (var operation in targets)
            Queue.RemoveOperation(operation);
    }

    private bool CanRemove() => Queue.Operations.Count > 0;

    [RelayCommand(CanExecute = nameof(CanValidate))]
    private void Validate()
    {
        foreach (var operation in Selected)
            _ = operation.Validate();
    }

    private bool CanValidate() => Selected.Count > 0 && Selected.All(operation => operation.ValidationAllowed);

    private void OnOperationsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (TransferOperation operation in e.NewItems)
                operation.PropertyChanged += OnOperationChanged;
        }

        if (e.OldItems is not null)
        {
            foreach (TransferOperation operation in e.OldItems)
                operation.PropertyChanged -= OnOperationChanged;
        }

        Platform.PlatformServices.Dispatcher.Post(Refresh);
    }

    // A state change can move an operation in or out of the filters
    private void OnOperationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TransferOperation.Status) or nameof(TransferOperation.IsPastOp) or nameof(TransferOperation.IsValidated)
            or nameof(TransferOperation.IsValidating))
            Platform.PlatformServices.Dispatcher.Post(Refresh);
    }

    private void Refresh()
    {
        var wanted = Queue.Operations
            // Running operations show in the status bar instead (the Windows app's snackbar), so no filter lets them in
            .Where(op => FileOpFilters.Includes(op.Filter))
            .OrderByDescending(op => op.TimeStamp)
            .ToList();

        for (var i = Shown.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(Shown[i]))
                Shown.RemoveAt(i);
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Shown.IndexOf(wanted[i]);
            if (at < 0)
                Shown.Insert(i, wanted[i]);
            else if (at != i)
                Shown.Move(at, i);
        }

        UpdateActions();
    }

    private void UpdateActions()
    {
        OnPropertyChanged(nameof(RemoveTooltip));
        OnPropertyChanged(nameof(ValidateTooltip));
        RemoveCommand.NotifyCanExecuteChanged();
        ValidateCommand.NotifyCanExecuteChanged();
    }
}

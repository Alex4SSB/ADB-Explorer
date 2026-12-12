using System.Collections.Specialized;
using System.ComponentModel;
using ADB_Explorer.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ADB_Explorer.AvaloniaUI.ViewModels;

/// <summary>One device's operations in the snackbar.</summary>
public sealed record OperationGroup(string DeviceName, IReadOnlyList<TransferOperation> Operations);

/// <summary>
/// The Windows app's operations snackbar (FileOpSnackbarService and FileOpSnackbarContent): the running
/// operations and those that ended moments ago, grouped by device, with the queue's progress.
/// </summary>
public sealed partial class OperationsSnackbarViewModel : ObservableObject
{
    /// <summary>How long an ended operation stays, so short ones don't make the snackbar flash.</summary>
    private static readonly TimeSpan CompletedGracePeriod = TimeSpan.FromSeconds(1.5);

    private const int MaxVisibleDevices = 2;

    private const int MaxVisibleOpsPerDevice = 3;

    private readonly TransferQueue _queue;

    private DispatcherTimer? _timer;

    public string Title { get; } = $"{Strings.Resources.S_FILE_OP_TOOLTIP}: {Strings.Resources.S_FILEOP_RUNNING}";

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<OperationGroup> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsMultiDevice { get; private set; }

    [ObservableProperty]
    public partial int OverflowCount { get; private set; }

    public string OverflowText => string.Format(Strings.Resources.S_FILEOP_HIDDEN_ITEMS, OverflowCount);

    public bool HasOverflow => OverflowCount > 0;

    /// <summary>The queue's progress, 0 to 1, as the snackbar's bar.</summary>
    public double Progress => _queue.Progress;

    public OperationsSnackbarViewModel(TransferQueue queue)
    {
        _queue = queue;

        foreach (var operation in queue.Operations)
            operation.PropertyChanged += OnOperationChanged;

        queue.Operations.CollectionChanged += OnOperationsChanged;
        queue.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FileOperationQueue<TransferOperation>.Progress))
                Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(Progress)));
        };
    }

    partial void OnOverflowCountChanged(int value)
    {
        OnPropertyChanged(nameof(OverflowText));
        OnPropertyChanged(nameof(HasOverflow));
    }

    private void OnOperationsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action is NotifyCollectionChangedAction.Reset)
        {
            foreach (var operation in _queue.Operations)
            {
                operation.PropertyChanged -= OnOperationChanged;
                operation.PropertyChanged += OnOperationChanged;
            }
        }
        else
        {
            foreach (var operation in e.NewItems?.OfType<TransferOperation>() ?? [])
                operation.PropertyChanged += OnOperationChanged;

            foreach (var operation in e.OldItems?.OfType<TransferOperation>() ?? [])
                operation.PropertyChanged -= OnOperationChanged;
        }

        Dispatcher.UIThread.Post(Refresh);
    }

    private void OnOperationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FileOperationBase.Status))
            Dispatcher.UIThread.Post(Refresh);
    }

    private void Refresh()
    {
        var visible = _queue.Operations.Where(op => op.IsSnackbarVisible(CompletedGracePeriod)).ToList();
        if (visible.Count == 0)
        {
            StopTimer();
            IsOpen = false;
            return;
        }

        var byDevice = visible.GroupBy(op => op.DeviceName).ToList();
        IsMultiDevice = byDevice.Count > 1;
        Groups = [.. byDevice.Take(MaxVisibleDevices).Select(g => new OperationGroup(g.Key, [.. g.Take(MaxVisibleOpsPerDevice)]))];
        OverflowCount = byDevice.Take(MaxVisibleDevices).Sum(g => Math.Max(0, g.Count() - MaxVisibleOpsPerDevice))
            + byDevice.Skip(MaxVisibleDevices).Sum(g => g.Count());

        IsOpen = true;
        StartTimer();
    }

    // Nothing changes when the grace period runs out, so the open snackbar looks again on a tick, as the Windows app's
    private void StartTimer()
    {
        if (_timer is not null)
            return;

        _timer = new DispatcherTimer { Interval = CompletedGracePeriod };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
    }

    private void StopTimer()
    {
        _timer?.Stop();
        _timer = null;
    }
}

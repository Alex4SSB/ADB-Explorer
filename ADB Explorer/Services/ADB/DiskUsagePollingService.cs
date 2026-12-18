using Microsoft.Extensions.Hosting;

namespace ADB_Explorer.Services;

public class DiskUsagePollingService(IServiceProvider serviceProvider) : BackgroundService
{
    private MainWindowViewModel? _mainWindowVM;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        AdbService.CommandActiveChanged += OnCommandActiveChanged;
        stoppingToken.Register(() => AdbService.CommandActiveChanged -= OnCommandActiveChanged);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(AdbExplorerConst.DISK_USAGE_UPDATE_INTERVAL, stoppingToken);

                _mainWindowVM ??= serviceProvider.GetRequiredService<MainWindowViewModel>();

                var sample = AdbActivity.Take();

                App.SafeInvoke(() =>
                {
                    _mainWindowVM.ServerUnresponsive = sample.ServerUnresponsive;
                    _mainWindowVM.LastResponse = sample.LastResponse;
                    _mainWindowVM.AdbWriteRate = sample.WriteRate;
                    _mainWindowVM.AdbReadRate = sample.ReadRate;
                    _mainWindowVM.IsAdbWriteActive = sample.IsWriteActive;
                    _mainWindowVM.IsAdbReadActive = sample.IsReadActive;
                });
            }
            catch (OperationCanceledException) { }
        }
    }

    private void OnCommandActiveChanged(bool isActive)
    {
        if (isActive)
            AdbService.LastServerResponse = DateTime.Now;

        if (!isActive || AdbActivity.ServerUnresponsive)
            return;

        _mainWindowVM ??= serviceProvider.GetRequiredService<MainWindowViewModel>();

        App.SafeBeginInvoke(() =>
        {
            _mainWindowVM.IsAdbWriteActive = true;
            _mainWindowVM.IsAdbReadActive  = true;
        }, DispatcherPriority.Background);

        Task.Delay(150).ContinueWith(_ =>
        {
            if (!AdbService.IsCommandActive)
            {
                App.SafeBeginInvoke(() =>
                {
                    _mainWindowVM.IsAdbReadActive = false;
                }, DispatcherPriority.Background);
            }
        });
    }
}

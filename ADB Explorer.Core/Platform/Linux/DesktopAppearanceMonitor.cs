using System.Diagnostics;

namespace ADB_Explorer.Platform.Linux;

/// <summary>
/// Watches the settings portal's <c>SettingChanged</c> signal through <c>gdbus monitor</c> and raises
/// <see cref="Changed"/> with a fresh <see cref="DesktopAppearance"/> once a burst of changes settles.
/// </summary>
public sealed class DesktopAppearanceMonitor : IDisposable
{
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(300);

    private readonly CancellationTokenSource _stop = new();

    private Process? _process;

    private Timer? _settle;

    /// <summary>Raised on a background thread.</summary>
    public event Action<DesktopAppearance>? Changed;

    public void Start()
    {
        try
        {
            ProcessStartInfo info = new("gdbus")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            foreach (var argument in (string[])["monitor", "--session", "--dest", "org.freedesktop.portal.Desktop",
                         "--object-path", "/org/freedesktop/portal/desktop"])
            {
                info.ArgumentList.Add(argument);
            }

            _process = Process.Start(info);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return;
        }

        if (_process is null)
            return;

        _ = _process.StandardError.ReadToEndAsync();
        _ = Task.Run(ReadLoop);
    }

    private async Task ReadLoop()
    {
        if (_process is null)
            return;

        try
        {
            while (await _process.StandardOutput.ReadLineAsync(_stop.Token) is { } line)
            {
                if (IsRelevantChange(line))
                    ScheduleRead();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Whether a <c>gdbus monitor</c> line reports a change to a setting the app follows.</summary>
    public static bool IsRelevantChange(string line)
        => line.Contains("Settings.SettingChanged", StringComparison.Ordinal)
           && (line.Contains("'org.freedesktop.appearance'", StringComparison.Ordinal)
               || line.Contains("'font-name'", StringComparison.Ordinal)
               || line.Contains("'button-layout'", StringComparison.Ordinal)
               || line.Contains("'icon-theme'", StringComparison.Ordinal));

    private void ScheduleRead()
    {
        _settle ??= new Timer(_ => RaiseChanged());
        _settle.Change(SettleDelay, Timeout.InfiniteTimeSpan);
    }

    private void RaiseChanged()
    {
        if (_stop.IsCancellationRequested)
            return;

        Changed?.Invoke(DesktopAppearance.Read());
    }

    public void Dispose()
    {
        _stop.Cancel();
        _settle?.Dispose();

        try
        {
            if (_process is { HasExited: false })
                _process.Kill();
        }
        catch (InvalidOperationException)
        {
            // Already exited
        }

        _process?.Dispose();
    }
}

using QRCoder;

namespace ADB_Explorer.Services;

/// <summary>Whether adb's mDNS discovery runs, and the QR code phones scan to pair with this PC.</summary>
public class MdnsService : ObservableObject
{
    public enum MdnsState
    {
        Disabled,
        InProgress,
        NotRunning,
        Running,

        /// <summary>adb was built without mDNS, as Debian's is.</summary>
        Unsupported,
    }

    private MdnsState _state = MdnsState.Disabled;
    public MdnsState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                if (value is MdnsState.InProgress)
                    _checkStart = DateTime.Now;
                else
                    Progress = 0.0;
            }
        }
    }

    private double _progress;
    public double Progress
    {
        get => _progress;
        private set
        {
            if (SetProperty(ref _progress, value))
                OnPropertyChanged(nameof(TimePassedString));
        }
    }

    private DateTime _checkStart;

    private TimeSpan _timePassed = TimeSpan.MinValue;

    public string TimePassedString => _timePassed == TimeSpan.MinValue ? "" : UnitFormatter.ToTime(_timePassed.TotalSeconds, useMilli: false, digits: 0);

    private void UpdateProgress()
    {
        // The probe task and this progress loop run concurrently. Once the state has
        // transitioned out of InProgress (which resets Progress to 0), a stale update
        // dispatched from the loop must not run - otherwise it would freeze the bar at
        // the last time-based value instead of clearing it.
        if (State is not MdnsState.InProgress)
            return;

        _timePassed = DateTime.Now.Subtract(_checkStart);

        Progress = _timePassed < AdbExplorerConst.MDNS_DOWN_RESPONSE_TIME
            ? _timePassed / AdbExplorerConst.MDNS_DOWN_RESPONSE_TIME * 100
            : 100;
    }

    private readonly MdnsTracker _tracker = new();

    /// <summary>The services adb finds: followed on the server where it can, else listed by an adb command.</summary>
    public IEnumerable<ServiceSnapshot> GetServices(CancellationToken cancellationToken)
    {
        _tracker.Start();

        return _tracker.Services ?? WiFiPairingService.GetServices(cancellationToken);
    }

    public void StopFollowingServices() => _tracker.Stop();

    private string _adbSummary = "";

    /// <summary>adb's version and mDNS backend, as of the last check.</summary>
    public string AdbSummary
    {
        get => _adbSummary;
        private set => SetProperty(ref _adbSummary, value);
    }

    private bool _showTips;

    /// <summary>The card's tips are open. Kept here, as the card is made anew whenever the device list changes.</summary>
    public bool ShowTips
    {
        get => _showTips;
        set => SetProperty(ref _showTips, value);
    }

    private PairingQrClass? _qrClass;
    public PairingQrClass? QrClass
    {
        get => _qrClass;
        private set => SetProperty(ref _qrClass, value);
    }

    public void Enable()
    {
        if (State is not MdnsState.Disabled)
            return;

        State = MdnsState.InProgress;
        QrClass = new();
        Check();
    }

    /// <summary>Stops adb's server off the UI thread (it can take seconds), then checks mDNS again on the new one.</summary>
    public Task Restart() => Task.Run(() =>
    {
        AdbService.KillAdbServer();
        if (AdbState.Current.Status is not AdbStatus.Valid)
            return;

        PlatformServices.Dispatcher.Invoke(() =>
        {
            State = MdnsState.Disabled;
            Enable();
        });
    });

    private void Check()
    {
        Task.Run(() =>
        {
            MdnsState newState = ProbeMdnsState();

            // The server was started without mDNS (e.g. by another tool) or its backend failed.
            // Restart ADB once so the next server gets this app's environment, instead of showing "down".
            if (newState is MdnsState.NotRunning && !AdbService.IsMdnsDisabledByUser)
            {
                try
                {
                    AdbService.KillAdbServer(restart: true);
                    newState = ProbeMdnsState();
                }
                catch
                {
                    newState = MdnsState.NotRunning;
                }
            }

            var summary = WifiDiagnostics.Summary(AdbState.Current.Version, WifiDiagnostics.GetServerStatus());

            PlatformServices.Dispatcher.Invoke(() =>
            {
                AdbSummary = summary;
                State = newState;
            });
        });
        Task.Run(async () =>
        {
            while (State is MdnsState.InProgress)
            {
                PlatformServices.Dispatcher.Invoke(UpdateProgress);
                await Task.Delay(AdbExplorerConst.MDNS_STATUS_UPDATE_INTERVAL);
            }
        });
    }

    private static MdnsState ProbeMdnsState()
    {
        try
        {
            return AdbService.CheckMdnsSupport() switch
            {
                true => MdnsState.Running,
                false => MdnsState.NotRunning,
                null => MdnsState.Unsupported,
            };
        }
        catch
        {
            return MdnsState.NotRunning;
        }
    }

    /// <summary>A pairing service name and password, as the QR code phones scan; each app draws <see cref="Modules"/> itself.</summary>
    public class PairingQrClass
    {
        public string ServiceName { get; } = AdbExplorerConst.PAIRING_SERVICE_PREFIX + RandomString.GetUniqueKey(10);

        public string Password { get; } = RandomString.GetUniqueKey(12);

        public string PairingString => WiFiPairingService.CreatePairingString(ServiceName, Password);

        private bool[,]? _modules;

        /// <summary>The QR code's dark modules, [row, column], including its quiet zone.</summary>
        public bool[,] Modules => _modules ??= CreateModules(PairingString);

        public static QRCodeData CreateData(string text)
        {
            using QRCodeGenerator generator = new();
            return generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.Q);
        }

        private static bool[,] CreateModules(string text)
        {
            var rows = CreateData(text).ModuleMatrix;
            var modules = new bool[rows.Count, rows.Count];

            for (int y = 0; y < rows.Count; y++)
            {
                for (int x = 0; x < rows.Count; x++)
                    modules[y, x] = rows[y][x];
            }

            return modules;
        }
    }
}

using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;

using static ADB_Explorer.Models.AdbRegEx;

namespace ADB_Explorer.Services;

public partial class AdbService
{
    /// <summary>Raised after root or unroot, with the device ID and whether adbd now runs as root.</summary>
    public static event Action<string, bool>? DeviceRootChanged;

    public static IEnumerable<DeviceSnapshot> GetDevices(CancellationToken cancellationToken)
    {
        ExecuteAdbCommand(GET_DEVICES, out string stdout, out string stderr, cancellationToken, "-l");

        return RE_DEVICE_NAME().Matches(stdout).Select(DeviceSnapshot.Parse).Where(s => s);
    }

    /// <summary>
    /// The device's Wi-Fi transmit (to us) and receive link rates in Mbps; each <see langword="null"/> when unknown.
    /// Only those fields leave the device - the rest of the status holds network identifiers.
    /// </summary>
    public static (int? TxMbps, int? RxMbps) GetWifiLinkSpeeds(string deviceId)
    {
        const string cmd = "(cmd wifi status 2>/dev/null || dumpsys wifi | grep -m1 mWifiInfo) | grep -oE ', (Tx |Rx )?Link speed: -?[0-9]+Mbps' | head -n3";

        if (ExecuteDeviceAdbShellCommand(deviceId, cmd, out string stdout, out _, CancellationToken.None) != 0)
            return (null, null);

        int? link = null, tx = null, rx = null;
        foreach (Match match in RE_WIFI_LINK_SPEED().Matches(stdout))
        {
            // Android reports -1 for a rate it doesn't know
            if (!int.TryParse(match.Groups["Mbps"].Value, out var mbps) || mbps <= 0)
                continue;

            switch (match.Groups["Direction"].Value)
            {
                case "Tx ":
                    tx = mbps;
                    break;
                case "Rx ":
                    rx = mbps;
                    break;
                default:
                    link = mbps;
                    break;
            }
        }

        // Before Android 10 there's only the plain link speed - the transmit rate, and our best guess at receive.
        return (tx ?? link, rx ?? link);
    }

    /// <summary>IP transport ID → <c>ro.serialno</c>, read once per connection so it can join its device.</summary>
    private static readonly ConcurrentDictionary<string, string> RemoteSerials = new();

    public static string GetCachedRemoteSerial(string transportId) => RemoteSerials.GetValueOrDefault(transportId, "");

    /// <returns>Whether a serial was newly read. A failed read is retried on the next call.</returns>
    public static bool ResolveRemoteSerials(IReadOnlyCollection<DeviceSnapshot> snapshots, CancellationToken cancellationToken)
    {
        foreach (var stale in RemoteSerials.Keys.Where(id => snapshots.All(s => s.ID != id)))
            RemoteSerials.TryRemove(stale, out _);

        var pending = snapshots.Where(s => s.Type is DeviceType.Remote
                                           && s.Status is DeviceStatus.Ok
                                           && !RemoteSerials.ContainsKey(s.ID));

        var resolved = false;

        // Straight to the transport: routing would send this over the device's preferred connection.
        foreach (var snapshot in pending)
        {
            if (ExecuteAdbCommand("-s", out string stdout, out _, cancellationToken, QuoteDeviceId(snapshot.ID), "shell", GET_PROP, SERIAL_NO) == 0)
            {
                RemoteSerials[snapshot.ID] = stdout.Trim();
                resolved = true;
            }
        }

        return resolved;
    }

    // Crypto type first: only file-based encryption locks user storage, and ce_available is unset without it
    private const string STORAGE_LOCK_CHECK = "getprop ro.crypto.type; getprop sys.user.0.ce_available";

    /// <summary>Transports found with unlocked storage. It stays unlocked until a reboot, which drops the transport.</summary>
    private static readonly ConcurrentDictionary<string, byte> UnlockedTransports = new();

    /// <summary>Marks online transports whose user storage is still locked as <see cref="DeviceStatus.Locked"/>.</summary>
    public static List<DeviceSnapshot> ApplyLockStates(IReadOnlyCollection<DeviceSnapshot> snapshots, CancellationToken cancellationToken)
    {
        foreach (var stale in UnlockedTransports.Keys.Where(id => !snapshots.Any(s => s.ID == id && s.Status is DeviceStatus.Ok)))
            UnlockedTransports.TryRemove(stale, out _);

        return [.. snapshots.Select(s => IsStorageLocked(s, cancellationToken) ? s with { Status = DeviceStatus.Locked } : s)];
    }

    /// <remarks>A failed check counts as unlocked, and is retried on the next call.</remarks>
    private static bool IsStorageLocked(DeviceSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (snapshot.Status is not DeviceStatus.Ok
            || snapshot.Type is DeviceType.Recovery or DeviceType.Sideload
            || UnlockedTransports.ContainsKey(snapshot.ID))
            return false;

        // Straight to the transport, like the serial read
        if (ExecuteAdbCommand("-s", out string stdout, out _, cancellationToken, QuoteDeviceId(snapshot.ID), "shell", STORAGE_LOCK_CHECK) != 0)
            return false;

        var lines = stdout.Split('\n').Select(line => line.Trim()).ToArray();
        var locked = lines[0] == "file" && lines.ElementAtOrDefault(1) != "true";

        if (!locked)
            UnlockedTransports[snapshot.ID] = 0;

        return locked;
    }

    /// <summary>
    /// The address wireless debugging listens on, read over another transport (USB): the Wi-Fi IP and adbd's TLS port.
    /// Null when wireless debugging is off or either is unknown.
    /// </summary>
    public static (string Ip, int Port)? GetWirelessDebuggingAddress(string deviceId)
    {
        var sep = AdbExplorerConst.ADB_UNIT_SEP;
        var cmd = $"settings get global adb_wifi_enabled; echo {sep}; getprop service.adb.tls.port; echo {sep}; ip -f inet addr show wlan0; echo {sep}; cat /proc/net/tcp6 /proc/net/tcp 2>/dev/null";

        if (ExecuteDeviceAdbShellCommand(deviceId, cmd, out string stdout, out _, CancellationToken.None) != 0)
            return null;

        return ParseWirelessDebuggingAddress(stdout);
    }

    /// <summary>
    /// Parses <see cref="GetWirelessDebuggingAddress"/>'s sections. Some phones (e.g. Samsung) leave <c>service.adb.tls.port</c> empty;
    /// then it's the TCP port adbd listens on: one owned by shell (adbd drops to it on user builds) or root.
    /// </summary>
    internal static (string Ip, int Port)? ParseWirelessDebuggingAddress(string output)
    {
        var sections = output.Split(AdbExplorerConst.ADB_UNIT_SEP);
        if (sections.Length < 4 || sections[0].Trim() != "1")
            return null;

        var ip = RE_DEVICE_WLAN_INET().Match(sections[2]);
        if (!ip.Success)
            return null;

        if (!int.TryParse(sections[1].Trim(), out var port) || port <= 0)
            port = AdbdListeningPort(sections[3]);

        return port > 0 ? (ip.Groups["IP"].Value, port) : null;
    }

    /// <summary>A port shell or root listens on, from <c>/proc/net/tcp</c> lines; wireless debugging's own before adb tcpip's 5555. 0 if none.</summary>
    private static int AdbdListeningPort(string procNetTcp)
    {
        List<int> ports = [];
        foreach (var line in procNetTcp.Split('\n'))
        {
            // sl local_address rem_address st tx_queue:rx_queue tr:tm->when retrnsmt uid ...
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 8 || fields[3] != "0A" || fields[7] is not ("2000" or "0"))
                continue;

            var colon = fields[1].LastIndexOf(':');
            if (colon > 0 && int.TryParse(fields[1][(colon + 1)..], NumberStyles.HexNumber, null, out var port))
                ports.Add(port);
        }

        return ports.OrderBy(p => p == 5555).FirstOrDefault();
    }

    public static void ConnectNetworkDevice(string fullAddress, CancellationToken cancellationToken) => NetworkDeviceOperation("connect", fullAddress, cancellationToken);

    public static void DisconnectNetworkDevice(string fullAddress, CancellationToken cancellationToken) => NetworkDeviceOperation("disconnect", fullAddress, cancellationToken);

    public static void PairNetworkDevice(string fullAddress, string pairingCode, CancellationToken cancellationToken) => NetworkDeviceOperation("pair", fullAddress, cancellationToken, pairingCode);

    /// <summary>Sends a ROM to a device in sideload mode, which takes until it's installed.</summary>
    /// <param name="output">What adb said, to show either way.</param>
    public static bool Sideload(string deviceId, string romPath, out string output)
    {
        var exitCode = ExecuteDeviceAdbCommand(deviceId, "sideload", out var stdout, out var stderr, CancellationToken.None, EscapeAdbString(romPath));
        output = string.Join('\n', stdout, stderr).Trim();

        return exitCode == 0;
    }

    public static void KillEmulator(string emulatorName) => ExecuteDeviceAdbCommand(emulatorName, "emu", out _, out _, CancellationToken.None, "kill");

    /// <param name="cmd">connect / disconnect</param>
    /// <exception cref="ConnectionRefusedException"></exception>
    /// <exception cref="ConnectionTimeoutException"></exception>
    private static void NetworkDeviceOperation(string cmd, string fullAddress, CancellationToken cancellationToken, string pairingCode = "")
    {
        var exitCode = ExecuteAdbCommand(cmd, out string stdout, out string stderr, cancellationToken, QuoteDeviceId(fullAddress), pairingCode);
        cancellationToken.ThrowIfCancellationRequested();

        // Disconnecting a device that's already gone has nothing left to do
        if (cmd is "disconnect" && stderr.Contains("no such device", StringComparison.OrdinalIgnoreCase))
            return;

        var lower = stdout.ToLower();
        // "cannot connect" and "cannot resolve host" both exit 0
        var failedInStdout = lower.Contains("cannot ") || lower.Contains("error") || lower.Contains("failed");

        // Transport errors (e.g. "error: protocol fault") exit 1 with only stderr
        if (!failedInStdout && exitCode == 0)
            return;

        if (!string.IsNullOrWhiteSpace(stdout))
            throw new Exception(stdout);

        throw new Exception(StripDaemonStartup(stderr));
    }

    /// <summary>Removes the "* daemon not running; starting now" lines adb prints when it starts the server.</summary>
    private static string StripDaemonStartup(string stderr)
        => string.Join(Environment.NewLine, stderr.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => !l.StartsWith('*') && l.Length > 0));

    const string magiskRootArgs = """
                magiskpolicy --live 'allow adbd adbd process setcurrent'
                magiskpolicy --live 'allow adbd su process dyntransition'
                magiskpolicy --live 'permissive { su }'
                resetprop ro.secure 0
                resetprop ro.adb.secure 0
                resetprop ro.force.debuggable 1
                resetprop ro.debuggable 1
                resetprop service.adb.root 1
                resetprop ctl.restart adbd
                """;

    static string[] RootArgs => ["shell", "su", "-c", EscapeAdbShellString(string.Join(" && ", magiskRootArgs.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)))];

    static string[] UnrootArgs => ["shell", "su", "-c", EscapeAdbShellString("resetprop ro.debuggable 0 && resetprop service.adb.root 0 && setprop ctl.restart adbd")];

    private static readonly ConcurrentDictionary<string, DateTime> RootChangeRequests = new();

    /// <summary>Whether root / unroot was requested for the device within <see cref="AdbExplorerConst.ROOT_CHANGE_GRACE_PERIOD"/>.</summary>
    public static bool IsRootChangeRecent(string deviceId) =>
        RootChangeRequests.TryGetValue(deviceId, out var requested) && DateTime.Now - requested <= AdbExplorerConst.ROOT_CHANGE_GRACE_PERIOD;

    public static bool Root(string deviceId)
    {
        RootChangeRequests[deviceId] = DateTime.Now;

        ExecuteDeviceAdbCommand(deviceId, "", out string stdout, out string stderr, CancellationToken.None, RootArgs);
        if (stdout != "" || stderr != "")
            ExecuteDeviceAdbCommand(deviceId, "", out stdout, out _, CancellationToken.None, "root");

        var success = !stdout.Contains("cannot run as root");
        if (success)
            DeviceRootChanged?.Invoke(deviceId, false);

        return success;
    }

    public static bool Unroot(string deviceId)
    {
        RootChangeRequests[deviceId] = DateTime.Now;

        ExecuteDeviceAdbCommand(deviceId, "", out string stdout, out string stderr, CancellationToken.None, UnrootArgs);
        if (stdout != "" || stderr != "")
            ExecuteDeviceAdbCommand(deviceId, "", out stdout, out _, CancellationToken.None, "unroot");

        var result = stdout.Contains("restarting adbd as non root");
        DeviceRootChanged?.Invoke(deviceId, result);

        return result;
    }

    public static ShellIdentity? GetShellIdentity(string deviceId)
    {
        if (ExecuteDeviceAdbShellCommand(deviceId, "whoami; id", out string stdout, out _, CancellationToken.None) != 0)
            return null;

        return ShellAccessHelper.ParseShellIdentity(stdout);
    }

    /// <summary>
    /// Reads the user-facing device name (as shown in Settings > About phone).
    /// Used when the device sets no brand name prop, as on Samsung devices.
    /// </summary>
    public static string? GetSettingsDeviceName(string deviceId)
    {
        if (ExecuteDeviceAdbShellCommand(deviceId, "settings", out string stdout, out _, CancellationToken.None, "get", "global", "device_name") != 0)
            return null;

        var name = stdout.Trim();

        // settings prints "null" for an undefined key
        return string.IsNullOrEmpty(name) || name == "null" ? null : name;
    }

    /// <summary>The device clock as Unix time, for comparing with times the device records (file and media dates).</summary>
    public static long? GetDeviceUnixTime(string deviceId)
    {
        if (ExecuteDeviceAdbShellCommand(deviceId, "date", out string stdout, out _, CancellationToken.None, "+%s") != 0)
            return null;

        return long.TryParse(stdout.Trim(), out var time) ? time : null;
    }

    public const string GET_PROP = "getprop";

    public const string ANDROID_VERSION = "ro.build.version.release";

    public const string BRAND_NAME = "ro.product.brand_device_name";

    public const string HOST_NAME = "net.hostname";

    public const string TIME_ZONE_PROP = "persist.sys.timezone";

    public const string SERIAL_NO = "ro.serialno";

    public const string QEMU_BOOT_AVD_NAME = "ro.boot.qemu.avd_name";

    public const string QEMU_KERNEL_AVD_NAME = "ro.kernel.qemu.avd_name";

    public const string FEATURE_SEND_RECV_V2 = "sendrecv_v2";

    public const string FEATURE_LS_V2 = "ls_v2";

    public static HashSet<string> GetDeviceFeatures(DeviceData deviceData)
    {
        static IEnumerable<string> SplitTokens(IEnumerable<string> tokens) =>
            tokens.SelectMany(t => t.Split([' ', '\t', '\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries));

        try
        {
            return [.. SplitTokens(new AdbClient().GetFeatureSet(deviceData))];
        }
        catch
        {
            return deviceData.Features?.Length > 0
                ? [.. SplitTokens(deviceData.Features)]
                : [];
        }
    }

    private static readonly Lock TransportCheckLock = new();
    private static readonly TimeSpan TransportCheckInterval = TimeSpan.FromMilliseconds(250);
    private static HashSet<string> _onlineSerials = [];
    private static long _onlineSerialsQueriedAt;

    /// <summary>
    /// Whether the adb server lists this transport as online, as asked after <paramref name="since"/> (a <see cref="Stopwatch"/> timestamp).
    /// One query answers every check made before it started, and queries are spaced out, so a burst of failures doesn't flood the adb server.
    /// </summary>
    public static bool IsTransportOnline(DeviceData deviceData, long since)
    {
        lock (TransportCheckLock)
        {
            if (_onlineSerialsQueriedAt < since)
            {
                var wait = TransportCheckInterval - Stopwatch.GetElapsedTime(_onlineSerialsQueriedAt);
                if (wait > TimeSpan.Zero)
                    Thread.Sleep(wait);

                _onlineSerialsQueriedAt = Stopwatch.GetTimestamp();
                _onlineSerials = QueryOnlineSerials();
            }

            return _onlineSerials.Contains(deviceData.Serial);
        }
    }

    // Asked of the adb server directly, since the app's device list only catches up on its next poll
    private static HashSet<string> QueryOnlineSerials()
    {
        try
        {
            return [.. new AdbClient().GetDevices().Where(d => d.State is DeviceState.Online).Select(d => d.Serial)];
        }
        catch
        {
            return [];
        }
    }

    private static readonly string[] INET_ARGS = ["-f", "inet", "addr", "show", "wlan0"];

    public static void Reboot(string deviceId, string arg)
    {
        if (ExecuteDeviceAdbCommand(deviceId, "reboot", out string stdout, out string stderr, CancellationToken.None, arg) != 0)
            throw new Exception(string.IsNullOrEmpty(stderr) ? stdout : stderr);
    }

    /// <summary>The device's Wi-Fi IP address, or <see langword="null"/> if it has none.</summary>
    public static string? GetDeviceIp(string deviceId)
    {
        if (ExecuteDeviceAdbShellCommand(deviceId, "ip", out string stdout, out _, CancellationToken.None, INET_ARGS) != 0)
            return null;

        var match = RE_DEVICE_WLAN_INET().Match(stdout);

        return match.Success ? match.Groups["IP"].Value : null;
    }

    public static bool ForceMediaScan(string deviceId)
    {
        var res = ExecuteDeviceAdbShellCommand(deviceId,
            "content",
            out _,
            out _,
            CancellationToken.None,
            "call --method scan_volume",
            "--uri content://media",
            "--arg external_primary");

        return res == 0;
    }
}

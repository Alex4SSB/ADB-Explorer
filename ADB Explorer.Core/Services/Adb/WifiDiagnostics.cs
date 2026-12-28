using System.Reflection;
using System.Runtime.InteropServices;

namespace ADB_Explorer.Services;

/// <summary>What the mDNS card tells about Wi-Fi debugging: adb's backend, tips, and a report to paste in an issue.</summary>
public static class WifiDiagnostics
{
    // Paths, names and addresses in adb's status stay out of the report
    private static readonly string[] ReportedStatus =
        ["version", "build", "os", "mdns_backend", "mdns_backend_forced", "mdns_enabled", "usb_backend", "usb_backend_forced"];

    private static readonly string[] ReportedVariables = ["ADB_MDNS", "ADB_MDNS_OPENSCREEN", "ADB_MDNS_AUTO_CONNECT"];

    /// <summary>The setup guide's tips, and those that matter once a QR code shows but phones don't.</summary>
    public static string Tips => $"{Strings.Resources.S_SETUP_WIFI_TROUBLE}\n{Strings.Resources.S_MDNS_TROUBLE_FIREWALL}";

    /// <summary>The fields of <c>adb server-status</c>; empty for an adb that doesn't have it (before 35).</summary>
    public static Dictionary<string, string> GetServerStatus()
        => AdbService.ExecuteAdbCommand("server-status", out var stdout, out _, CancellationToken.None) == 0 ? ParseServerStatus(stdout) : [];

    internal static Dictionary<string, string> ParseServerStatus(string output)
    {
        Dictionary<string, string> fields = [];
        foreach (var line in output.Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon > 0)
                fields[line[..colon].Trim()] = line[(colon + 1)..].Trim().Trim('"');
        }

        return fields;
    }

    /// <summary>adb's version and mDNS backend, e.g. "adb 37.0.1 (libadbmdns)".</summary>
    internal static string Summary(Version? version, Dictionary<string, string> serverStatus)
    {
        var backend = serverStatus.GetValueOrDefault("mdns_backend", "").ToLowerInvariant();

        return backend == "" ? $"adb {version}" : $"adb {version} ({backend})";
    }

    /// <summary>The report for the clipboard: versions, backends and counts, without names, serials or addresses. Runs adb.</summary>
    public static string GetReport(MdnsService mdns, int savedDevices)
    {
        var services = mdns.State is MdnsService.MdnsState.Running ? mdns.GetServices(CancellationToken.None).ToList() : [];
        var connections = AdbService.GetDevices(CancellationToken.None).ToList();

        return FormatReport(mdns.State, GetServerStatus(), services, connections, savedDevices);
    }

    internal static string FormatReport(MdnsService.MdnsState state,
                                        Dictionary<string, string> serverStatus,
                                        IReadOnlyCollection<ServiceSnapshot> services,
                                        IReadOnlyCollection<DeviceSnapshot> connections,
                                        int savedDevices)
    {
        var app = Assembly.GetEntryAssembly()?.GetName();
        List<string> lines =
        [
            $"{app?.Name} {app?.Version?.ToString(3)}",
            $"System: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})",
            $"adb: {AdbState.Current.Version}",
            $"mDNS: {state}",
        ];

        lines.AddRange(ReportedStatus.Where(serverStatus.ContainsKey).Select(field => $"server {field}: {serverStatus[field]}"));
        lines.AddRange(ReportedVariables
            .Where(name => Environment.GetEnvironmentVariable(name) is not null)
            .Select(name => $"{name}={Environment.GetEnvironmentVariable(name)}"));

        var pairing = services.Where(s => s.ConnectionKind is ServiceConnectionKind.Pairing).ToList();
        lines.Add($"Services: {pairing.Count(s => s.MdnsType is ServiceDevice.PairingMode.PairingCode)} pairing by code, "
                  + $"{pairing.Count(s => s.MdnsType is ServiceDevice.PairingMode.QrCode)} by QR code, {services.Count - pairing.Count} to connect");
        lines.Add($"Services without IPv4: {services.Count(s => !s.IpAddress.Contains('.'))}, "
                  + $"with a conflict number: {services.Count(s => DeviceParsing.SplitMdnsConflict(s.ID).Number > 1)}");

        var kinds = connections.GroupBy(c => (c.Type, c.Status)).Select(g => $"{g.Count()} {g.Key.Type} ({g.Key.Status})");
        lines.Add($"Connections: {(connections.Count == 0 ? "none" : string.Join(", ", kinds))}");
        lines.Add($"Saved devices: {savedDevices}");

        return string.Join(Environment.NewLine, lines);
    }
}

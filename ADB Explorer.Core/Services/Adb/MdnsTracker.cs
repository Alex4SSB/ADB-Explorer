using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Exceptions;

namespace ADB_Explorer.Services;

/// <summary>
/// Follows the adb server's mDNS services over one socket, in place of an adb process per poll. The server sends the whole
/// list at each change, with the IPv6 addresses <c>adb mdns services</c> leaves out. adb 35 doesn't have it, 36.0.2 does.
/// </summary>
public sealed class MdnsTracker
{
    private const string TrackRequest = "host:track-mdns-services";

    private readonly Lock _lock = new();

    private CancellationTokenSource? _running;

    private Version? _refusedBy;

    private volatile IReadOnlyList<ServiceSnapshot>? _services;

    /// <summary>The services as last sent, or null while the server isn't followed.</summary>
    public IReadOnlyList<ServiceSnapshot>? Services => _services;

    /// <summary>Starts following in the background, also again after the server was gone; does nothing if it's followed or can't be.</summary>
    public void Start()
    {
        lock (_lock)
        {
            var version = AdbState.Current.Version;
            if (_running is not null || version is null || version == _refusedBy)
                return;

            var run = _running = new();
            _ = Task.Run(() => FollowAsync(run, version));
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _running?.Cancel();
            _running = null;
            _services = null;
        }
    }

    private async Task FollowAsync(CancellationTokenSource run, Version version)
    {
        var refused = false;

        try
        {
            using var socket = new AdbSocket(AdbClient.AdbServerEndPoint);
            await socket.SendAdbRequestAsync(TrackRequest, run.Token);

            try
            {
                await socket.ReadAdbResponseAsync(run.Token);
            }
            catch (AdbException e) when (!string.IsNullOrEmpty(e.AdbError))
            {
                refused = true;
                return;
            }

            var length = new byte[4];
            while (await ReadExactlyAsync(socket, length, run.Token))
            {
                var message = new byte[int.Parse(Encoding.ASCII.GetString(length), NumberStyles.HexNumber)];
                if (!await ReadExactlyAsync(socket, message, run.Token))
                    return;

                var services = Parse(message);
                lock (_lock)
                {
                    if (_running == run)
                        _services = services;
                }
            }
        }
        catch (Exception)
        {
            // Stopped, or the server is gone; the next Start tries again
        }
        finally
        {
            lock (_lock)
            {
                if (refused)
                    _refusedBy = version;

                if (_running == run)
                {
                    _running = null;
                    _services = null;
                }
            }

            run.Dispose();
        }
    }

    /// <returns>False when the server closed the connection.</returns>
    private static async Task<bool> ReadExactlyAsync(AdbSocket socket, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await socket.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0)
                return false;

            total += read;
        }

        return true;
    }

    // adb's MdnsServices message: fields 2 and 3 are TLS connect and pairing entries, each holding its service as field 1
    private const int TlsServices = 2, PairingServices = 3, EntryService = 1;

    // adb's MdnsService message
    private const int Instance = 1, Ipv4 = 4, Ipv6 = 5, Port = 6;

    internal static List<ServiceSnapshot> Parse(ReadOnlySpan<byte> message)
    {
        List<ServiceSnapshot> services = [];

        while (ReadField(ref message, out var field, out _, out var entry))
        {
            if (field is not (TlsServices or PairingServices))
                continue;

            var kind = field == PairingServices ? ServiceConnectionKind.Pairing : ServiceConnectionKind.Connect;
            while (ReadField(ref entry, out var entryField, out _, out var service))
            {
                if (entryField == EntryService && ParseService(service, kind) is var snapshot && snapshot)
                    services.Add(snapshot);
            }
        }

        return [.. services.Distinct()];
    }

    private static ServiceSnapshot ParseService(ReadOnlySpan<byte> service, ServiceConnectionKind kind)
    {
        string id = "", ipv4 = "", ipv6 = "";
        ulong port = 0;

        while (ReadField(ref service, out var field, out var number, out var bytes))
        {
            switch (field)
            {
                case Instance:
                    id = Encoding.UTF8.GetString(bytes);
                    break;
                case Ipv4:
                    ipv4 = Encoding.UTF8.GetString(bytes);
                    break;
                // A phone can have several
                case Ipv6 when ipv6 == "":
                    ipv6 = Encoding.UTF8.GetString(bytes);
                    break;
                case Port:
                    port = number;
                    break;
            }
        }

        return ServiceSnapshot.Create(id, ipv4 == "" ? ipv6 : ipv4, $"{port}", kind);
    }

    /// <summary>Reads the next protobuf field off <paramref name="data"/>: a number, or the bytes of a string or message.</summary>
    /// <returns>False at the end, or at a field type adb doesn't use here.</returns>
    private static bool ReadField(ref ReadOnlySpan<byte> data, out int field, out ulong number, out ReadOnlySpan<byte> bytes)
    {
        field = 0;
        number = 0;
        bytes = default;

        if (!ReadVarint(ref data, out var tag))
            return false;

        field = (int)(tag >> 3);
        var wireType = tag & 7;
        if (wireType is not (0 or 2) || !ReadVarint(ref data, out number))
            return false;

        if (wireType == 0)
            return true;

        if (number > (ulong)data.Length)
            return false;

        bytes = data[..(int)number];
        data = data[(int)number..];

        return true;
    }

    private static bool ReadVarint(ref ReadOnlySpan<byte> data, out ulong value)
    {
        value = 0;
        for (var i = 0; i < data.Length && i < 10; i++)
        {
            value |= (ulong)(data[i] & 0x7F) << (7 * i);
            if ((data[i] & 0x80) != 0)
                continue;

            data = data[(i + 1)..];
            return true;
        }

        return false;
    }
}

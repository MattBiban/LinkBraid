using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace LinkBraid.Core.Combining;

/// <summary>The request cannot be carried out. The message is shown to the program that asked.</summary>
public sealed class ProxyException(string message) : Exception(message);

/// <param name="Assignment">Null when Windows chose the way: a home network address, no healthy line, or a game while the main line is not ticked.</param>
internal sealed record Connection(Socket Socket, Assignment? Assignment);

/// <summary>Opens the outgoing side of a proxy connection through the line the chooser picks.</summary>
public sealed class Connector(AdapterChooser chooser)
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private const int Attempts = 2;

    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _lines = new();

    public Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; init; } =
        (host, cancel) => Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, cancel);

    /// <summary>Addresses that must be reached directly, such as the router page or a printer.</summary>
    public Func<IPAddress, bool> IsLocal { get; init; } = IsHomeAddress;

    /// <summary>Whether a port carries browsing and downloads.</summary>
    public Func<int, bool> IsWeb { get; init; } = IsWebPort;

    /// <summary>The proxy's own port, so it never connects to itself in a circle.</summary>
    internal int OwnPort { get; set; }

    internal static TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>Cancelled when the line drops.</summary>
    internal CancellationToken LineLost(Guid line) => _lines.GetOrAdd(line, _ => new CancellationTokenSource()).Token;

    internal void EndLine(Guid line)
    {
        if (_lines.TryRemove(line, out var source)) source.Cancel();
    }

    /// <param name="isGame">Keeps it on the main line, whatever the port.</param>
    internal async Task<Connection> ConnectAsync(string host, int port, bool isGame, CancellationToken cancel)
    {
        var addresses = await ResolveAsync(host, cancel);
        if (addresses.Any(IPAddress.IsLoopback) && port == OwnPort) throw new ProxyException("The proxy cannot connect to itself.");
        if (addresses.Any(IsLocal)) return await ConnectDirectlyAsync(addresses, port, cancel);

        // Some games use the Windows proxy. They belong on the main line, not where the downloads go.
        var onMain = isGame || !IsWeb(port);
        if (onMain && chooser.Main is { } main && !chooser.Lines.Any(l => l.Id == main)) return await ConnectDirectlyAsync(addresses, port, cancel);

        Guid? failed = null;
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var assignment = chooser.Choose(host, Now, failed, onMain);
            // With no other line to try, another address of the same site may still work.
            if (assignment is null && failed is not null && addresses.Length > 1) assignment = chooser.Choose(host, Now, null, onMain);
            if (assignment is null) break;

            if (await TryConnectAsync(assignment, addresses[attempt % addresses.Length], port, cancel) is { } socket) return new(socket, assignment);
            chooser.Closed(assignment, Now);
            failed = assignment.Line.Id;
        }

        if (failed is not null) throw new ProxyException($"{host} did not answer.");
        return await ConnectDirectlyAsync(addresses, port, cancel);
    }

    /// <summary>Browsing and downloads. Everything else, such as a game, a launcher's login or a call, needs a steady ping more than speed.</summary>
    public static bool IsWebPort(int port) => port is 80 or 443 or 8080 or 8443;

    /// <summary>Addresses that only exist on the home network or on this PC.</summary>
    public static bool IsHomeAddress(IPAddress address) => address.GetAddressBytes() switch
    {
        [127 or 10 or 0, ..] => true,
        [172, >= 16 and < 32, ..] => true,
        [192, 168, ..] => true,
        [169, 254, ..] => true,
        [100, >= 64 and < 128, ..] => true, // shared range, used by providers and by VPNs such as Tailscale
        [>= 224, ..] => true,
        _ => false,
    };

    private async Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancel)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var literal))
            return literal.AddressFamily == AddressFamily.InterNetwork ? [literal] : throw new ProxyException("IPv6 addresses are not supported yet.");
        try
        {
            var addresses = await Resolve(host, cancel);
            return addresses.Length > 0 ? addresses : throw new ProxyException($"{host} has no IPv4 address.");
        }
        catch (SocketException)
        {
            throw new ProxyException($"{host} could not be found.");
        }
    }

    private async Task<Socket?> TryConnectAsync(Assignment assignment, IPAddress address, int port, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel, LineLost(assignment.Line.Id));
        limit.CancelAfter(ConnectTimeout);
        Socket? socket = null;
        try
        {
            socket = LineSocket.Create(assignment.Line.Address, assignment.Line.InterfaceIndex);
            await socket.ConnectAsync(address, port, limit.Token);
            return socket;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            socket?.Dispose();
            if (!cancel.IsCancellationRequested) return null;
            chooser.Closed(assignment, Now);
            throw new OperationCanceledException(cancel);
        }
    }

    private static async Task<Connection> ConnectDirectlyAsync(IPAddress[] addresses, int port, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(ConnectTimeout);
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, port, limit.Token);
            return new(socket, null);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            socket.Dispose();
            throw new ProxyException($"{addresses[0]} did not answer.");
        }
    }
}

using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using LinkBraid.Core.MainConnection;

namespace LinkBraid.Core.Combining;

/// <summary>The local proxy. Accepts HTTP, HTTPS (CONNECT) and SOCKS5 on 127.0.0.1 only and carries each connection over one line.</summary>
public sealed class ProxyServer(AdapterChooser chooser, Connector connector) : IAsyncDisposable
{
    private const int BufferSize = 65536;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan HalfClosedIdle = TimeSpan.FromMinutes(2);

    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<Task, byte> _running = new();
    private readonly ConcurrentDictionary<IPEndPoint, int> _carried = new();
    private Socket? _listener;
    private Task _accepting = Task.CompletedTask;

    /// <summary>Tells which program a connection comes from, so games stay on the main line. Null treats every program the same.</summary>
    public IOpenPrograms? Programs { get; init; }

    /// <summary>The outgoing side of every open connection, and the port of the program on this PC that it belongs to.</summary>
    public IReadOnlyDictionary<IPEndPoint, int> Carried => _carried;

    public int Port => ((IPEndPoint)_listener!.LocalEndPoint!).Port;
    public IPAddress Address => ((IPEndPoint)_listener!.LocalEndPoint!).Address;

    /// <summary>Starts listening. Takes any free port when the preferred one is in use.</summary>
    public void Start(int preferredPort)
    {
        _listener = Listen(preferredPort) ?? Listen(0) ?? throw new InvalidOperationException("No free port for the proxy.");
        connector.OwnPort = Port;
        // Combine is turned on from the window. Without Task.Run all browsing would run on the window's thread and wait whenever it is busy.
        _accepting = Task.Run(() => AcceptAsync(_listener));
    }

    /// <summary>Closes every connection on a line that dropped, so programs reconnect on another one. Leaves all others alone.</summary>
    public void CloseConnectionsOn(Guid line) => connector.EndLine(line);

    public async ValueTask DisposeAsync()
    {
        if (_stopping.IsCancellationRequested) return;
        await _stopping.CancelAsync();
        _listener?.Dispose();
        await _accepting;
        await Task.WhenAll(_running.Keys);
    }

    private static Socket? Listen(int port)
    {
        var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        try
        {
            listener.Bind(new IPEndPoint(IPAddress.Loopback, port));
            listener.Listen(512);
            return listener;
        }
        catch (SocketException)
        {
            listener.Dispose();
            return null;
        }
    }

    private async Task AcceptAsync(Socket listener)
    {
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptAsync(_stopping.Token);
                var task = ServeAsync(client);
                _running.TryAdd(task, 0);
                _ = task.ContinueWith(done => _running.TryRemove(done, out _), TaskScheduler.Default);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                // One program gave up while connecting. The next one is not affected.
            }
        }
    }

    private async Task ServeAsync(Socket client)
    {
        using (client)
        {
            client.NoDelay = true;
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
                limit.CancelAfter(RequestTimeout);
                if (await new ProxyRequestReader(client, limit.Token).ReadAsync() is { } request) await CarryAsync(client, request);
            }
            catch (BadRequestException bad)
            {
                await AnswerAsync(client, bad.Answer);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // Either side closed the connection, or the app is stopping.
            }
        }
    }

    private async Task CarryAsync(Socket client, ProxyRequest request)
    {
        Connection connection;
        try
        {
            connection = await connector.ConnectAsync(request.Host, request.Port, IsGame(client), _stopping.Token);
        }
        catch (ProxyException refused)
        {
            await AnswerAsync(client, request.Refused(refused.Message));
            return;
        }

        using var server = connection.Socket;
        IPEndPoint? outgoing = null;
        var lineLost = connection.Assignment is { } a ? connector.LineLost(a.Line.Id) : CancellationToken.None;
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token, lineLost);
            outgoing = (IPEndPoint)server.LocalEndPoint!;
            _carried[outgoing] = ((IPEndPoint)client.RemoteEndPoint!).Port;
            await SendAllAsync(client, request.Accepted, stop.Token);
            await SendAllAsync(server, request.Forward, stop.Token);
            await RelayAsync(client, server, stop.Token);
        }
        catch (OperationCanceledException)
        {
            client.LingerState = new LingerOption(true, 0); // a hard close, so the program notices and reconnects at once
            server.LingerState = new LingerOption(true, 0);
        }
        finally
        {
            if (outgoing is not null) _carried.TryRemove(outgoing, out _);
            if (connection.Assignment is { } assignment) chooser.Closed(assignment, Connector.Now);
        }
    }

    private bool IsGame(Socket client)
    {
        if (Programs is null || client.RemoteEndPoint is not IPEndPoint { Port: var port }) return false;
        return Programs.Read().FirstOrDefault(c => c.From.Port == port && IPAddress.IsLoopback(c.From.Address)) is { } own && Programs.IsGame(own.ProgramId);
    }

    private static async Task RelayAsync(Socket client, Socket server, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var lastUse = Environment.TickCount64;
        var up = CopyAsync(client, server);
        var down = CopyAsync(server, client);
        try
        {
            await await Task.WhenAny(up, down);

            // One side has finished sending. The other may still be busy, but not silent for ever.
            var other = Task.WhenAll(up, down);
            while (await Task.WhenAny(other, Task.Delay(HalfClosedIdle, stop.Token)) != other)
            {
                stop.Token.ThrowIfCancellationRequested();
                if (Environment.TickCount64 - Interlocked.Read(ref lastUse) > HalfClosedIdle.TotalMilliseconds) return;
            }

            await other;
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAll(up, down).ContinueWith(_ => { }, TaskScheduler.Default); // both must let go before the sockets close
        }

        async Task CopyAsync(Socket from, Socket to)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                int read;
                while ((read = await from.ReceiveAsync(buffer, stop.Token)) > 0)
                {
                    await SendAllAsync(to, buffer.AsMemory(0, read), stop.Token);
                    Interlocked.Exchange(ref lastUse, Environment.TickCount64);
                }

                to.Shutdown(SocketShutdown.Send);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    private static async Task SendAllAsync(Socket socket, ReadOnlyMemory<byte> bytes, CancellationToken cancel)
    {
        while (bytes.Length > 0) bytes = bytes[await socket.SendAsync(bytes, cancel)..];
    }

    private static async Task AnswerAsync(Socket client, byte[] answer)
    {
        try
        {
            await client.SendAsync(answer);
            client.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The program is already gone.
        }
    }
}

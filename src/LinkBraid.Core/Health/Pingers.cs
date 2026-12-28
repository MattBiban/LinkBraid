using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using LinkBraid.Core.Adapters;

namespace LinkBraid.Core.Health;

/// <summary>A normal ping that leaves through one chosen adapter, which .NET's own Ping class cannot do.</summary>
public sealed class IcmpPinger : IPinger
{
    private const int ReplySize = 256;

    public Task<double?> PingAsync(Adapter from, IPAddress target, TimeSpan timeout, CancellationToken cancel)
    {
        if (from.Address is not { } source) return Task.FromResult<double?>(null);
        return Task.Run(() => Ping(source, target, timeout), cancel);
    }

    private static double? Ping(IPAddress source, IPAddress target, TimeSpan timeout)
    {
        var handle = IcmpCreateFile();
        if (handle == -1) return null;
        try
        {
            var data = new byte[32];
            var reply = new byte[ReplySize];
            var count = IcmpSendEcho2Ex(handle, 0, 0, 0, ToUInt(source), ToUInt(target), data, (ushort)data.Length, 0, reply, ReplySize, (uint)timeout.TotalMilliseconds);
            // ICMP_ECHO_REPLY starts with address, status and round trip time, four bytes each.
            return count > 0 && BitConverter.ToUInt32(reply, 4) == 0 ? BitConverter.ToUInt32(reply, 8) : null;
        }
        finally
        {
            IcmpCloseHandle(handle);
        }
    }

    private static uint ToUInt(IPAddress address) => BitConverter.ToUInt32(address.GetAddressBytes());

    [DllImport("iphlpapi.dll")] private static extern nint IcmpCreateFile();
    [DllImport("iphlpapi.dll")] private static extern bool IcmpCloseHandle(nint handle);

    [DllImport("iphlpapi.dll")]
    private static extern uint IcmpSendEcho2Ex(nint handle, nint wakeEvent, nint routine, nint context, uint source, uint target,
        byte[] data, ushort dataSize, nint options, byte[] reply, uint replySize, uint timeout);
}

/// <summary>For networks that block ping: how long opening a connection takes.</summary>
public sealed class TcpPinger : IPinger
{
    private const int HttpsPort = 443;

    public async Task<double?> PingAsync(Adapter from, IPAddress target, TimeSpan timeout, CancellationToken cancel)
    {
        if (from.Address is not { } source) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        try
        {
            using var socket = LineSocket.Create(source, from.Index);
            var clock = Stopwatch.StartNew();
            await socket.ConnectAsync(target, HttpsPort, limit.Token);
            return clock.Elapsed.TotalMilliseconds;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }
}

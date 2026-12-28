using System.Net;
using System.Net.Sockets;

namespace LinkBraid.Core;

public static class LineSocket
{
    private const SocketOptionName UnicastInterface = (SocketOptionName)31; // IP_UNICAST_IF

    /// <summary>Makes a TCP socket that can only leave through one adapter.</summary>
    /// <param name="address">The adapter's own IPv4 address.</param>
    /// <param name="interfaceIndex">
    /// Pins the adapter itself, which matters when two routers use the same address range. Zero leaves it out.
    /// </param>
    public static Socket Create(IPAddress address, uint interfaceIndex)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            if (interfaceIndex != 0)
                socket.SetSocketOption(SocketOptionLevel.IP, UnicastInterface, IPAddress.HostToNetworkOrder((int)interfaceIndex));
            socket.Bind(new IPEndPoint(address, 0));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

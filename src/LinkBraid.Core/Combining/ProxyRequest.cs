using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LinkBraid.Core.Combining;

/// <summary>What a program asked the proxy for, in any of the three supported ways.</summary>
/// <param name="Accepted">Sent back once the connection is open.</param>
/// <param name="Forward">The first bytes for the website.</param>
/// <param name="Refused">Makes the answer for when it cannot be done.</param>
internal sealed record ProxyRequest(string Host, int Port, byte[] Accepted, byte[] Forward, Func<string, byte[]> Refused);

/// <summary>The request makes no sense. Holds the answer to send back.</summary>
internal sealed class BadRequestException(byte[] answer) : Exception
{
    public byte[] Answer => answer;
}

internal sealed class ProxyRequestReader(Socket client, CancellationToken cancel)
{
    private const int MaxHeader = 65536;
    private const byte Socks5 = 5;

    private static readonly string[] HeadersForTheProxy = ["Proxy-Connection", "Proxy-Authorization", "Keep-Alive"];

    private byte[] _buffer = new byte[4096];
    private int _start, _end;

    public async Task<ProxyRequest?> ReadAsync()
    {
        if (!await FillAsync(1)) return null;
        return _buffer[_start] == Socks5 ? await ReadSocksAsync() : await ReadHttpAsync();
    }

    private async Task<ProxyRequest?> ReadHttpAsync()
    {
        int length;
        while ((length = _buffer.AsSpan(_start, _end - _start).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (_end - _start >= MaxHeader) throw new BadRequestException(HttpAnswer("431 Request Header Fields Too Large", "The request is too long."));
            if (!await FillAsync(_end - _start + 1)) return null;
        }

        var lines = Encoding.Latin1.GetString(Take(length + 4)).Split("\r\n");
        if (lines[0].Split(' ') is not [var method, var target, var version] || !version.StartsWith("HTTP/1.")) throw Bad();
        return method == "CONNECT" ? Tunnel(target) : Page(method, target, version, lines[1..^2]);
    }

    private ProxyRequest Tunnel(string target)
    {
        if (!TrySplit(target, null, out var host, out var port)) throw Bad();
        return new(host, port, "HTTP/1.1 200 Connection established\r\n\r\n"u8.ToArray(), Rest(), Refuse);
    }

    /// <summary>
    /// A page without encryption. It is passed on as a normal request that closes afterwards, because the next request
    /// on the same connection may be for another website, which may belong on another line.
    /// </summary>
    private ProxyRequest Page(string method, string target, string version, string[] headers)
    {
        const string scheme = "http://";
        if (!target.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) throw Bad();
        var address = target[scheme.Length..];
        var pathAt = address.AsSpan().IndexOfAny('/', '?');
        var path = pathAt < 0 ? "/" : address[pathAt] == '?' ? "/" + address[pathAt..] : address[pathAt..];
        var place = pathAt < 0 ? address : address[..pathAt];
        if (!TrySplit(place[(place.LastIndexOf('@') + 1)..], 80, out var host, out var port)) throw Bad();

        var isUpgrade = headers.Any(h => Is(h, "Upgrade"));
        var kept = headers.Where(h => !HeadersForTheProxy.Any(name => Is(h, name)) && (isUpgrade || !Is(h, "Connection"))).ToList();
        if (!isUpgrade) kept.Add("Connection: close");
        var request = $"{method} {path} {version}\r\n{string.Join("\r\n", kept)}\r\n\r\n";
        return new(host, port, [], [.. Encoding.Latin1.GetBytes(request), .. Rest()], Refuse);

        static bool Is(string header, string name) => header.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<ProxyRequest?> ReadSocksAsync()
    {
        const byte noPassword = 0, connect = 1, byIPv4 = 1, byName = 3;
        if (!await FillAsync(2) || !await FillAsync(2 + _buffer[_start + 1])) return null;
        var methods = Take(2 + _buffer[_start + 1])[2..];
        if (!methods.Contains(noPassword)) throw new BadRequestException([Socks5, 0xFF]);
        await client.SendAsync(new byte[] { Socks5, noPassword }, cancel);

        if (!await FillAsync(5)) return null;
        var (command, kind) = (_buffer[_start + 1], _buffer[_start + 3]);
        if (command != connect) throw new BadRequestException(SocksAnswer(7));
        if (kind is not (byIPv4 or byName)) throw new BadRequestException(SocksAnswer(8));

        var length = kind == byIPv4 ? 4 : 1 + _buffer[_start + 4];
        if (!await FillAsync(4 + length + 2)) return null;
        var request = Take(4 + length + 2);
        var host = kind == byIPv4 ? new IPAddress(request.AsSpan(4, 4)).ToString() : Encoding.Latin1.GetString(request, 5, length - 1);
        return new(host, BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(^2)), SocksAnswer(0), Rest(), _ => SocksAnswer(4));
    }

    private static byte[] SocksAnswer(byte code) => [Socks5, code, 0, 1, 0, 0, 0, 0, 0, 0];

    private static byte[] Refuse(string reason) => HttpAnswer("502 Bad Gateway", reason);

    private static BadRequestException Bad() => new(HttpAnswer("400 Bad Request", "LinkBraid is a proxy and could not read this request."));

    private static byte[] HttpAnswer(string status, string reason) => Encoding.UTF8.GetBytes(
        $"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(reason)}\r\nConnection: close\r\n\r\n{reason}");

    private static bool TrySplit(string place, int? defaultPort, out string host, out int port)
    {
        var colon = place.LastIndexOf(':');
        if (colon < place.IndexOf(']')) colon = -1; // the colons inside [::1] are not a port
        host = colon < 0 ? place : place[..colon];
        port = defaultPort ?? 0;
        var hasPort = colon >= 0 && int.TryParse(place.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port);
        return host.Length > 0 && (hasPort || colon < 0 && defaultPort is not null) && port is > 0 and <= ushort.MaxValue;
    }

    private byte[] Rest() => Take(_end - _start);

    private byte[] Take(int count)
    {
        var taken = _buffer.AsSpan(_start, count).ToArray();
        _start += count;
        return taken;
    }

    /// <summary>Reads until this many bytes are waiting. False when the program closed the connection first.</summary>
    private async Task<bool> FillAsync(int count)
    {
        if (_start + count > _buffer.Length) Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _start + count));
        while (_end - _start < count)
        {
            var read = await client.ReceiveAsync(_buffer.AsMemory(_end), cancel);
            if (read == 0) return false;
            _end += read;
        }

        return true;
    }
}

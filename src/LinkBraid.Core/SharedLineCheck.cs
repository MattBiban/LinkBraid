using System.Net;
using System.Runtime.InteropServices;
using LinkBraid.Core.Adapters;

namespace LinkBraid.Core;

/// <summary>Finds lines that lead to the same internet line, such as a USB phone that is itself on the home WiFi.</summary>
/// <param name="lookUp">Replaces the real look-up in tests.</param>
public sealed class SharedLineCheck(Func<Adapter, Task<SharedLineCheck.Identity>>? lookUp = null)
{
    /// <summary>What a line looks like from outside. Null means unknown.</summary>
    public sealed record Identity(Guid Line, string? Router, string? PublicAddress);

    // Answers with a few lines of text, one of them "ip=" and the address it saw.
    private const string PublicAddressPage = "https://1.1.1.1/cdn-cgi/trace";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly Dictionary<(Guid, IPAddress), Identity> _known = [];
    private readonly SemaphoreSlim _oneAtATime = new(1);

    /// <summary>Looks up lines it has not seen yet. Call it with the lines that are online.</summary>
    public async Task<IReadOnlyList<(Guid First, Guid Second)>> CheckAsync(IReadOnlyList<Adapter> online)
    {
        var lines = online.Where(a => a.Address is not null && !a.RunsOverAnotherLine).ToList();
        await _oneAtATime.WaitAsync();
        try
        {
            foreach (var adapter in lines.Where(a => _known.GetValueOrDefault((a.Id, a.Address!))?.PublicAddress is null))
                _known[(adapter.Id, adapter.Address!)] = await (lookUp ?? LookUpAsync)(adapter);
            return Match([.. lines.Select(a => _known[(a.Id, a.Address!)])]);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    private static async Task<Identity> LookUpAsync(Adapter adapter) =>
        new(adapter.Id, await Task.Run(() => RouterOf(adapter)), await PublicAddressAsync(adapter));

    public static IReadOnlyList<(Guid First, Guid Second)> Match(IReadOnlyList<Identity> lines) =>
    [
        .. from i in Enumerable.Range(0, lines.Count)
           from j in Enumerable.Range(i + 1, lines.Count - i - 1)
           let a = lines[i]
           let b = lines[j]
           where a.Router is not null && a.Router == b.Router || a.PublicAddress is not null && a.PublicAddress == b.PublicAddress
           select (a.Line, b.Line),
    ];

    private static string? RouterOf(Adapter adapter)
    {
        if (adapter.Gateway is null) return null;
        var mac = new byte[8];
        var length = mac.Length;
        var error = SendARP(BitConverter.ToUInt32(adapter.Gateway.GetAddressBytes()), BitConverter.ToUInt32(adapter.Address!.GetAddressBytes()), mac, ref length);
        return error == 0 && length > 0 ? Convert.ToHexString(mac, 0, length) : null;
    }

    private static async Task<string?> PublicAddressAsync(Adapter adapter)
    {
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = async (context, cancel) =>
            {
                var socket = LineSocket.Create(adapter.Address!, adapter.Index);
                try
                {
                    await socket.ConnectAsync(IPAddress.Parse(context.DnsEndPoint.Host), context.DnsEndPoint.Port, cancel);
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        using var client = new HttpClient(handler) { Timeout = Timeout };
        try
        {
            var page = await client.GetStringAsync(PublicAddressPage);
            return page.Split('\n').FirstOrDefault(l => l.StartsWith("ip="))?[3..].Trim();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return null;
        }
    }

    [DllImport("iphlpapi.dll")]
    private static extern int SendARP(uint target, uint source, byte[] mac, ref int length);
}

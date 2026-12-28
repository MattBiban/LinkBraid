using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;
using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Restoring;
using LinkBraid.Core.SpeedTesting;

namespace LinkBraid.App;

/// <summary>Made-up lines for checking the window with any number of cards: LinkBraid.exe --sample 5</summary>
internal sealed class SampleLines(int count) : IAdapterSource, ILineProber
{
    /// <summary>The pretend Windows default, so "Set as main" can be tried.</summary>
    public uint MainIndex { get; set; } = 1;

    private static readonly (AdapterKind Kind, string Name, string Network, double Ping, double Down, double Up)[] Samples =
    [
        (AdapterKind.Ethernet, "Ethernet", "Home cable", 4, 24, 3),
        (AdapterKind.WiFi, "Wi-Fi", "A WiFi network with a rather long name", 9, 39, 6),
        (AdapterKind.Phone, "Ethernet 3", "Phone hotspot", 41, 18, 2),
        (AdapterKind.Modem, "Cellular", "Mobile provider", 63, 11, 1.5),
        (AdapterKind.Vpn, "Work VPN", "Office", 55, 1, 0.4),
    ];

    private readonly ulong[] _received = new ulong[Samples.Length];
    private readonly ulong[] _sent = new ulong[Samples.Length];

    public IReadOnlyList<Adapter> Read() =>
    [
        .. Enumerable.Range(0, Math.Clamp(count, 0, Samples.Length)).Select(Connected),
        Other(20, AdapterKind.Bluetooth, "Bluetooth Network Connection", AdapterState.Disconnected),
        Other(21, AdapterKind.WiFi, "Wi-Fi 2", AdapterState.NotPresent),
        Other(22, AdapterKind.Ethernet, "Ethernet 2", AdapterState.TurnedOff),
    ];

    public async Task<ProbeResult> ProbeAsync(Adapter adapter, CancellationToken cancel)
    {
        var ping = Samples[(int)adapter.Index - 1].Ping;
        await Task.Delay(TimeSpan.FromMilliseconds(ping), cancel);
        return new(true, Random.Shared.Next(50) == 0 ? null : ping + Random.Shared.NextDouble() * 3);
    }

    public void Forget(Guid adapter)
    {
    }

    private Adapter Connected(int i)
    {
        var sample = Samples[i];
        _received[i] += (ulong)(sample.Down * 125_000 * (0.6 + 0.4 * Random.Shared.NextDouble()));
        _sent[i] += (ulong)(sample.Up * 125_000 * (0.6 + 0.4 * Random.Shared.NextDouble()));
        return Other((uint)i + 1, sample.Kind, sample.Name, AdapterState.Connected) with
        {
            Address = IPAddress.Parse($"192.0.2.{i + 1}"),
            HasDefaultRoute = true,
            InterfaceMetric = i + 1 == MainIndex ? 5 : (uint)i + 25,
            NetworkName = sample.Network,
            BytesReceived = _received[i],
            BytesSent = _sent[i],
        };
    }

    private static Adapter Other(uint index, AdapterKind kind, string name, AdapterState state) => new()
    {
        Id = new Guid((int)index, 0, 0, new byte[8]),
        Index = index,
        WindowsName = name,
        Description = "Sample adapter",
        Kind = kind,
        IsUsb = kind is AdapterKind.Phone or AdapterKind.Modem,
        State = state,
    };
}

/// <summary>Stands in for Ookla's program while showing sample data, with made-up speeds. Nothing is downloaded or measured.</summary>
internal sealed class PretendSpeedProgram : ISpeedProgram
{
    private const int Steps = 12;

    public bool IsReady => true;
    public Task<bool> GetAsync(CancellationToken cancel) => Task.FromResult(true);

    public async IAsyncEnumerable<string> RunAsync(IReadOnlyList<string> arguments, [EnumeratorCancellation] CancellationToken cancel)
    {
        await Task.Delay(400, cancel);
        if (arguments.Contains("--servers"))
        {
            yield return """{"type":"serverList","servers":[{"id":1,"name":"Sample Net","location":"Harbour"},{"id":2,"name":"Example Telecom","location":"Old Town"}]}""";
            yield break;
        }

        var line = int.Parse(arguments.First(a => a.StartsWith("--ip=", StringComparison.Ordinal)).Split('.')[^1], CultureInfo.InvariantCulture);
        var (down, up) = (12_000_000 / line, 2_500_000 / line);
        yield return arguments.Contains("--server-id=2")
            ? """{"type":"testStart","server":{"id":2,"name":"Example Telecom","location":"Old Town"}}"""
            : """{"type":"testStart","server":{"id":1,"name":"Sample Net","location":"Harbour"}}""";
        yield return $$$"""{"type":"ping","ping":{"latency":{{{line * 4}}}}}""";
        foreach (var (step, speed) in new[] { ("download", down), ("upload", up) })
        {
            for (var i = 1; i <= Steps; i++)
            {
                await Task.Delay(200, cancel);
                yield return $$$"""{"type":"{{{step}}}","{{{step}}}":{"bandwidth":{{{speed * (Steps + i) / (2 * Steps)}}},"elapsed":{{{i * 600}}},"progress":{{{((double)i / Steps).ToString(CultureInfo.InvariantCulture)}}}}}""";
            }
        }

        yield return $$$"""{"type":"result","download":{"bandwidth":{{{down}}}},"upload":{"bandwidth":{{{up}}}}}""";
    }
}

/// <summary>Stands in for the Windows proxy setting while showing sample data.</summary>
internal sealed class PretendProxy : ISystemProxy
{
    private ProxyState _state = new(1, null, null, null);
    public ProxyState Read() => _state;
    public void Write(ProxyState state) => _state = state;
}

/// <summary>Stands in for the administrator helper while showing sample data.</summary>
internal sealed class PretendMainSwitch(SampleLines sample) : IMainSwitch
{
    public bool IsRunning => true;
    public Task<bool> StartAsync() => Task.FromResult(true);

    public Task<bool> SetMainAsync(Guid line)
    {
        sample.MainIndex = sample.Read().First(a => a.Id == line).Index;
        return Task.FromResult(true);
    }

    public Task RestoreAsync() => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

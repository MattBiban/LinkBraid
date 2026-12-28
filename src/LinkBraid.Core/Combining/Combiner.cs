using System.Collections.ObjectModel;
using System.Net;
using LinkBraid.Core.MainConnection;

namespace LinkBraid.Core.Combining;

/// <summary>Keeps the proxy and the chooser in step with the lines. Makes no change in Windows.</summary>
public sealed class Combiner
{
    private readonly Dictionary<Guid, bool> _wasUsable = [];
    private readonly Connector _connector;
    private ProxyServer? _proxy;

    public Combiner() => _connector = new Connector(Chooser);

    /// <summary>A line dropped, so its proxy connections were closed.</summary>
    public event Action<Guid>? LineClosed;

    public AdapterChooser Chooser { get; } = new();

    /// <inheritdoc cref="ProxyServer.Programs"/>
    public IOpenPrograms? Programs { get; set; }

    public bool IsRunning => _proxy is not null;
    public int Port => _proxy?.Port ?? 0;

    /// <inheritdoc cref="ProxyServer.Carried"/>
    public IReadOnlyDictionary<IPEndPoint, int> Carried => _proxy?.Carried ?? ReadOnlyDictionary<IPEndPoint, int>.Empty;

    public int Start(int preferredPort)
    {
        if (_proxy is not null) return _proxy.Port;
        var proxy = new ProxyServer(Chooser, _connector) { Programs = Programs };
        proxy.Start(preferredPort);
        _proxy = proxy;
        return proxy.Port;
    }

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _proxy, null) is { } proxy) await proxy.DisposeAsync();
    }

    /// <param name="keepClear">The main line while Gaming mode is on.</param>
    /// <param name="main">The line that Windows sends games and calls to.</param>
    public void Update(IReadOnlyList<Line> lines, AppSettings settings, Guid? keepClear, Guid? main = null)
    {
        Chooser.KeepClear = keepClear;
        Chooser.Main = main;
        Chooser.KeepSitesTogether = settings.KeepSitesTogether;
        Chooser.KeepOnOneLine = settings.KeepOnOneLine;
        Chooser.Lines = [.. lines.Where(l => l.IsTicked && l.Adapter.Address is not null).OrderBy(l => l.Adapter.Index)
            .Select(l => new MergeLine(l.Id, l.Adapter.Address!, l.Adapter.Index, l.IsUsable, l.DownBps + l.UpBps, l.CapacityBps))];

        // The list above is already updated, so programs that reconnect at once are sent to a working line.
        foreach (var dropped in _wasUsable.Where(w => w.Value && !lines.Any(l => l.Id == w.Key && l.IsUsable)).Select(w => w.Key).ToList())
        {
            _wasUsable[dropped] = false;
            _connector.EndLine(dropped);
            LineClosed?.Invoke(dropped);
        }

        foreach (var line in lines) _wasUsable[line.Id] = line.IsUsable;
    }
}

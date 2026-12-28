namespace LinkBraid.Core.Restoring;

public interface ISystemProxy
{
    ProxyState Read();
    void Write(ProxyState state);
}

/// <summary>Points Windows at the local proxy and puts the old setting back.</summary>
public sealed class SystemProxySwitch(ISystemProxy windows, RestoreFile file)
{
    private const int Direct = 1, UseProxy = 2;

    // Home network addresses go straight to the router, printer or NAS.
    private static readonly string Bypass = string.Join(';',
        ["<local>", "localhost", "127.*", "10.*", "192.168.*", "169.254.*", .. Enumerable.Range(16, 16).Select(n => $"172.{n}.*")]);

    /// <summary>Windows still points at the address this app set.</summary>
    public bool IsOn => file.Read() is { Proxy: not null, OurProxy: { } ours } && windows.Read() is { Server: { } server } now && server == ours && (now.Flags & UseProxy) != 0;

    public void TurnOn(int port)
    {
        var current = windows.Read();
        var ours = $"127.0.0.1:{port}";
        file.Update(saved => saved with
        {
            Proxy = saved.Proxy is not null && current.Server == saved.OurProxy ? saved.Proxy : current,
            OurProxy = ours,
            Owner = Environment.ProcessId,
        });
        windows.Write(new ProxyState(Direct | UseProxy, ours, Bypass, null));
    }

    /// <summary>Safe to call at any time. Does nothing when there is nothing to put back.</summary>
    public void TurnOff()
    {
        var saved = file.Read();
        if (saved.Proxy is null) return;
        // When another program has changed the proxy since, its setting is the newer wish.
        if (windows.Read().Server == saved.OurProxy) windows.Write(saved.Proxy);
        file.Update(d => d with { Proxy = null, OurProxy = null });
    }
}
